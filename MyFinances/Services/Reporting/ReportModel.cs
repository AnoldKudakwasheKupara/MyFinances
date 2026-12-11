using MyFinances.Entities;

namespace MyFinances.Services.Reporting
{
    /// <summary>
    /// One cell: the text people see and, for numbers, the value behind
    /// it. The screen and the PDF print the text; the CSV writes the
    /// value. Both come from this one object, so an export can never
    /// disagree with the page.
    /// </summary>
    public record ReportCell(string Text, decimal? Value = null)
    {
        public static ReportCell Of(string? text) => new(text ?? "");

        public static ReportCell Money(decimal value, Currency currency) =>
            new(Services.Money.Format(value, currency), value);

        public static ReportCell Number(decimal value, string format = "0.#") =>
            new(value.ToString(format), value);

        public static ReportCell Percent(decimal? value) =>
            value == null ? new("—") : new($"{value:0.#}%", value);

        public static implicit operator ReportCell(string text) => new(text);
    }

    public record ReportColumn(string Header, bool Numeric = false);

    public record ReportChart(string Kind, object Data);

    /// <summary>One amount against one target, such as a budget or a goal. Percent may pass 100.</summary>
    public record ReportMeter(string Name, string Figures, decimal Percent, bool IsOver);

    public record ReportDefinition(string Key, string Title, string Icon, string Description, bool UsesRange = true);

    /// <summary>
    /// How a row prints: an ordinary line, a heading that groups the lines
    /// under it (only its first cell), or a subtotal of the lines above it.
    /// </summary>
    public enum ReportRowStyle { Line, Heading, Subtotal }

    public class Report
    {
        public ReportDefinition Definition { get; init; } = default!;

        public DateRange Range { get; init; } = default!;

        public Currency Currency { get; init; }

        public List<ReportColumn> Columns { get; init; } = new();

        public List<List<ReportCell>> Rows { get; } = new();

        public List<ReportCell>? Totals { get; set; }

        public List<string> Notes { get; } = new();

        public ReportChart? Chart { get; set; }

        /// <summary>Progress bars the web page draws above the table; empty for most reports.</summary>
        public List<ReportMeter> Meters { get; } = new();

        public string Period => Definition.UsesRange
            ? $"{Range.Start:d MMM yyyy} – {Range.End:d MMM yyyy}"
            : $"As of {Range.End:d MMM yyyy}";

        public void Add(params ReportCell[] cells) => Rows.Add(cells.ToList());

        private readonly Dictionary<int, ReportRowStyle> _styles = new();

        /// <summary>A heading over the lines that follow, such as "Current assets".</summary>
        public void AddHeading(string text)
        {
            _styles[Rows.Count] = ReportRowStyle.Heading;
            Rows.Add([text]);
        }

        /// <summary>A subtotal of the lines above it, such as "Total current assets".</summary>
        public void AddSubtotal(params ReportCell[] cells)
        {
            _styles[Rows.Count] = ReportRowStyle.Subtotal;
            Rows.Add(cells.ToList());
        }

        public ReportRowStyle StyleOf(int row) => _styles.GetValueOrDefault(row);

        /// <summary>True when any row is a heading or subtotal; most reports have none.</summary>
        public bool HasRowStyles => _styles.Count > 0;
    }
}
