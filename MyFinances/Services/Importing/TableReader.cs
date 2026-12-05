using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace MyFinances.Services.Importing
{
    /// <summary>A sheet as rows of text cells, with the name it had in the file.</summary>
    public record Table(string Name, List<string[]> Rows);

    /// <summary>
    /// Reads a CSV file (comma, semicolon or tab, quotes allowed) or an
    /// .xlsx workbook (every sheet with something in it, through ClosedXML)
    /// into rows of text. Dates in a workbook come out as yyyy-MM-dd and
    /// numbers in invariant form, so the rest of the import reads both alike.
    /// </summary>
    public static class TableReader
    {
        public static bool IsWorkbook(string fileName) =>
            fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".xlsm", StringComparison.OrdinalIgnoreCase);

        public static List<Table> Read(Stream stream, string fileName)
        {
            if (IsWorkbook(fileName))
                return Workbook(stream);

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return [new Table(Path.GetFileNameWithoutExtension(fileName), Csv(reader.ReadToEnd()))];
        }

        public static List<Table> Workbook(Stream stream)
        {
            var tables = new List<Table>();

            using var book = new XLWorkbook(stream);

            foreach (var sheet in book.Worksheets)
            {
                var used = sheet.RangeUsed();

                if (used == null)
                    continue;

                var rows = new List<string[]>();
                var lastColumn = used.LastColumn().ColumnNumber();

                foreach (var row in used.Rows())
                {
                    var cells = new string[lastColumn];

                    for (var c = 1; c <= lastColumn; c++)
                        cells[c - 1] = Text(sheet.Cell(row.RowNumber(), c));

                    if (cells.Any(x => x.Length > 0))
                        rows.Add(cells);

                    if (rows.Count > Contracts.Capture.MaxRows)
                        break;
                }

                if (rows.Count > 0)
                    tables.Add(new Table(sheet.Name, rows));
            }

            return tables;
        }

        private static string Text(IXLCell cell)
        {
            var value = cell.Value;

            if (value.IsDateTime)
                return DateOnly.FromDateTime(value.GetDateTime()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            if (value.IsNumber)
                return value.GetNumber().ToString("0.##########", CultureInfo.InvariantCulture);

            if (value.IsBoolean)
                return value.GetBoolean() ? "true" : "false";

            return value.IsBlank ? "" : cell.GetFormattedString().Trim();
        }

        /// <summary>Splits CSV text, finding the separator from the first lines.</summary>
        public static List<string[]> Csv(string text)
        {
            var sample = string.Join("\n", text.Split('\n').Take(5));
            var separator = new[] { ',', ';', '\t' }.OrderByDescending(c => sample.Count(x => x == c)).First();

            var rows = new List<string[]>();
            var cells = new List<string>();
            var cell = new StringBuilder();
            var quoted = false;

            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];

                if (quoted)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            cell.Append('"');
                            i++;
                        }
                        else
                            quoted = false;
                    }
                    else
                        cell.Append(ch);

                    continue;
                }

                if (ch == '"' && cell.ToString().Trim().Length == 0)
                {
                    cell.Clear();
                    quoted = true;
                }
                else if (ch == separator)
                {
                    cells.Add(Clean(cell.ToString()));
                    cell.Clear();
                }
                else if (ch == '\n' || ch == '\r')
                {
                    if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                        i++;

                    cells.Add(Clean(cell.ToString()));
                    cell.Clear();

                    if (cells.Any(c => c.Length > 0))
                        rows.Add(cells.ToArray());

                    cells.Clear();

                    if (rows.Count > Contracts.Capture.MaxRows)
                        return rows;
                }
                else
                    cell.Append(ch);
            }

            cells.Add(Clean(cell.ToString()));

            if (cells.Any(c => c.Length > 0))
                rows.Add(cells.ToArray());

            return rows;
        }

        // A cell the export guarded against formulas starts with an apostrophe: take it off.
        private static string Clean(string s)
        {
            s = s.Trim();
            return s.Length > 1 && s[0] == '\'' && "=+-@".Contains(s[1]) ? s[1..] : s;
        }
    }
}
