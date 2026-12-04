using System.Globalization;
using System.Text.RegularExpressions;
using MyFinances.Entities;

namespace MyFinances.Services.Importing
{
    /// <summary>One entry read from pasted text.</summary>
    public record ParsedLine(
        int Line,
        string Raw,
        DateOnly? Date,
        decimal? Amount,
        TransactionType Type,
        string Description,
        Currency? Currency,
        string? Payer,
        decimal? Balance);

    /// <summary>
    /// Reads pasted bank and mobile-money text: a date, an amount and a
    /// description on each line or message, in whatever order. Tolerant
    /// by design: what it cannot read is left empty for the person to fill
    /// in during review, never guessed into the ledger.
    /// </summary>
    public static class StatementParser
    {
        private static readonly string[] Months =
            ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

        private static readonly Regex DateNumeric = new(
            @"\b(?:(?<y>\d{4})[-/.](?<m>\d{1,2})[-/.](?<d>\d{1,2})|(?<d>\d{1,2})[-/.](?<m>\d{1,2})[-/.](?<y>\d{4}|\d{2}))\b",
            RegexOptions.Compiled);

        private static readonly Regex DateWords = new(
            @"\b(?<d>\d{1,2})(?:st|nd|rd|th)?[\s\-/]*(?<mon>jan|feb|mar|apr|may|jun|jul|aug|sep|sept|oct|nov|dec)[a-z]*\.?[\s\-/,]*(?<y>\d{4}|\d{2})?\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex Time = new(@"\b\d{1,2}:\d{2}(?::\d{2})?\s*(?:am|pm)?\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // A money figure, with an optional currency before it and CR or DR after.
        private static readonly Regex Amount = new(
            @"(?<neg>-|\()?\s*(?<![A-Za-z0-9.])(?<cur>USD|ZWG|ZWL|ZiG|ZAR|GBP|EUR|US\$|\$|R|£|€)?\s?(?<neg2>-)?(?<num>\d{1,3}(?:,\d{3})+(?:\.\d{1,2})?|\d+\.\d{1,2}|\d+)(?!\d|\.\d|[A-Za-z])(?<close>\))?(?:\s?(?<crdr>CR|DR|Cr|Dr)\b)?",
            RegexOptions.Compiled);

        private static readonly Regex Phone = new(@"\b(?:\+?263|0)7\d{8}\b|\b\d{9,}\b", RegexOptions.Compiled);

        private static readonly Regex Reference = new(
            @"\b(?:txn|trans(?:action)?|ref(?:erence)?|approval|auth)\s*(?:id|no|number|code)?\s*[:.#]?\s*[A-Z0-9.\-]+",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex BalanceTail = new(
            @"\b(?:new\s+)?(?:wallet\s+|available\s+|account\s+)?(?:balance|bal)\b\s*(?:is|:)?\s*",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // "paid USD 5 to X on ...", "received USD 5 from X."
        private static readonly Regex Party = new(
            @"\b(?:to|from|at)\s+(?<name>[A-Za-z][A-Za-z0-9&'.\- ]{1,60}?)(?=\s*(?:\(|\bon\b|\bat\b|\bref\b|\btxn\b|\bwith\b|\bnew\b|\bacc|\bfor\b|\d{2}[/.-]|\.\s|\.$|,|;|$))",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly string[] InWords =
            ["received", "receive", "credited", "credit", "deposit", "deposited", "salary", "refund", "cash in", "incoming", "paid in", "you got"];

        private static readonly string[] OutWords =
            ["paid", "payment", "sent", "send", "purchase", "bought", "debited", "debit", "withdraw", "withdrawal", "cash out", "charge", "fee", "pos ", "airtime", "transfer to", "bill"];

        /// <summary>Reads the text: one entry a line, or a message over several lines.</summary>
        public static List<ParsedLine> Parse(string text, DateOnly today)
        {
            var list = new List<ParsedLine>();
            var blocks = Blocks(text);
            var n = 0;

            foreach (var block in blocks)
            {
                n++;

                if (Read(n, block, today) is { } line)
                    list.Add(line);

                if (list.Count >= Contracts.Capture.MaxRows)
                    break;
            }

            return list;
        }

        /// <summary>
        /// Lines, with a line that has no amount joined to the one before
        /// (a message wrapped over several lines), and a blank line ending one.
        /// </summary>
        private static List<string> Blocks(string text)
        {
            var blocks = new List<string>();
            var current = "";

            foreach (var rawLine in (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                var line = rawLine.Trim();

                if (line.Length == 0)
                {
                    if (current.Length > 0)
                        blocks.Add(current);

                    current = "";
                    continue;
                }

                var hasMoney = Amounts(line).Any();
                var startsEntry = hasMoney && (FindDate(line, DateOnly.MinValue).Date != null || current.Length == 0 || Amounts(current).Any());

                if (current.Length == 0)
                    current = line;
                else if (startsEntry && Amounts(current).Any())
                {
                    blocks.Add(current);
                    current = line;
                }
                else
                    current += " " + line;
            }

            if (current.Length > 0)
                blocks.Add(current);

            return blocks;
        }

        private static ParsedLine? Read(int n, string raw, DateOnly today)
        {
            var text = raw;
            var (date, dateSpan) = FindDate(text, today);

            // Take out what is not money: the date, times, phone numbers, references.
            var work = dateSpan is { } span ? text.Remove(span.Start, span.Length).Insert(span.Start, " ") : text;
            work = Time.Replace(work, " ");
            work = Reference.Replace(work, " ");
            work = Phone.Replace(work, " ");

            // A balance after the entry: "New balance: USD 120.50".
            decimal? balance = null;
            var balanceAt = BalanceTail.Match(work);
            var beforeBalance = work;

            if (balanceAt.Success)
            {
                var after = work[(balanceAt.Index + balanceAt.Length)..];

                if (Amounts(after).FirstOrDefault() is { } b)
                    balance = b.Value;

                beforeBalance = work[..balanceAt.Index];
            }

            var amounts = Amounts(beforeBalance).ToList();

            if (amounts.Count == 0)
                return null;

            // With two figures and no word "balance", a bank line's last one is the running balance.
            var main = amounts.FirstOrDefault(a => a.Currency != null) ?? amounts[0];

            if (balance == null && amounts.Count >= 2 && main == amounts[0] && amounts[^1] != main && amounts[^1].Decimal)
                balance = amounts[^1].Value;

            var lower = " " + text.ToLowerInvariant() + " ";
            TransactionType type;

            if (main.Negative || main.CrDr == "DR")
                type = TransactionType.Expense;
            else if (main.CrDr == "CR")
                type = TransactionType.Income;
            else if (InWords.Any(w => lower.Contains(w)) && !OutWords.Take(4).Any(w => lower.Contains(" you have " + w) || lower.Contains(" you " + w)))
                type = TransactionType.Income;
            else
                type = TransactionType.Expense;

            // Who: "to X" for money out, "from X" for money in.
            string? payer = null;

            foreach (Match m in Party.Matches(beforeBalance))
            {
                var word = m.Value.TrimStart().Split(' ')[0].ToLowerInvariant();
                var name = Tidy(m.Groups["name"].Value);

                if (name.Length < 2 || Amount.Match(name) is { Success: true } am && am.Length == name.Length)
                    continue;

                if ((type == TransactionType.Income && word == "from") || (type != TransactionType.Income && word is "to" or "at"))
                {
                    payer = name;
                    break;
                }

                payer ??= name;
            }

            // What it was: the line without its figures and filler.
            var description = beforeBalance;

            foreach (var a in amounts.OrderByDescending(a => a.Index))
                description = description.Remove(a.Index, a.Length).Insert(a.Index, " ");

            description = Tidy(Regex.Replace(description, @"\b(confirmed|you have|on|new|wallet|cr|dr)\b\.?", " ", RegexOptions.IgnoreCase));

            if (payer != null && (description.Length < 3 || description.Length > 80))
                description = payer;

            if (description.Length == 0)
                description = payer ?? "Imported entry";

            if (description.Length > 200)
                description = description[..200];

            return new ParsedLine(n, raw.Length > 1000 ? raw[..1000] : raw, date, main.Value, type, description, main.Currency, payer, balance);
        }

        private static string Tidy(string s) =>
            Regex.Replace(Regex.Replace(s, @"\s+", " "), @"^[\s,.;:\-]+|[\s,.;:\-]+$", "").Trim();

        public record Figure(int Index, int Length, decimal Value, bool Negative, string? CrDr, Currency? Currency, bool Decimal);

        public static IEnumerable<Figure> Amounts(string text)
        {
            foreach (Match m in Amount.Matches(text))
            {
                var num = m.Groups["num"].Value;
                var cur = m.Groups["cur"].Value;
                var isDecimal = num.Contains('.') || num.Contains(',');

                // A bare whole number with no currency is a count or a code, not money.
                if (!isDecimal && cur.Length == 0)
                    continue;

                if (!decimal.TryParse(num.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) || value == 0)
                    continue;

                var negative = m.Groups["neg"].Value == "-" || m.Groups["neg2"].Success ||
                               (m.Groups["neg"].Value == "(" && m.Groups["close"].Success);
                var crdr = m.Groups["crdr"].Success ? m.Groups["crdr"].Value.ToUpperInvariant() : null;

                yield return new Figure(m.Index, m.Length, value, negative, crdr, CurrencyOf(cur), isDecimal);
            }
        }

        public static Currency? CurrencyOf(string? code) => code?.Trim().ToUpperInvariant() switch
        {
            "USD" or "US$" or "$" => Currency.USD,
            "ZWG" or "ZIG" or "ZWL" => Currency.ZWG,
            "ZAR" or "R" => Currency.ZAR,
            "GBP" or "£" => Currency.GBP,
            "EUR" or "€" => Currency.EUR,
            _ => null
        };

        /// <summary>The first date in the text, and where it was. A two-digit year is this century.</summary>
        public static (DateOnly? Date, (int Start, int Length)? Span) FindDate(string text, DateOnly today, bool dayFirst = true)
        {
            var words = DateWords.Match(text);
            var numeric = DateNumeric.Match(text);

            Match? first = null;

            if (words.Success && (!numeric.Success || words.Index < numeric.Index))
                first = words;
            else if (numeric.Success)
                first = numeric;

            if (first == null)
                return (null, null);

            int day, month, year;

            if (first == words)
            {
                day = int.Parse(words.Groups["d"].Value);
                month = Array.IndexOf(Months, words.Groups["mon"].Value[..3].ToLowerInvariant()) + 1;
                year = words.Groups["y"].Success ? int.Parse(words.Groups["y"].Value) : today.Year;
            }
            else
            {
                var a = int.Parse(numeric.Groups["d"].Value);
                var b = int.Parse(numeric.Groups["m"].Value);
                year = int.Parse(numeric.Groups["y"].Value);
                var isoOrder = numeric.Value.Length >= 4 && char.IsDigit(numeric.Value[0]) && numeric.Value.IndexOfAny(['-', '/', '.']) == 4;

                (day, month) = isoOrder || dayFirst ? (a, b) : (b, a);

                // 12/31/2026 cannot be day-first: swap.
                if (month > 12 && day <= 12)
                    (day, month) = (month, day);
            }

            if (year < 100)
                year += 2000;

            if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(Math.Clamp(year, 1, 9999), month))
                return (null, null);

            return (new DateOnly(year, month, day), (first.Index, first.Length));
        }
    }
}
