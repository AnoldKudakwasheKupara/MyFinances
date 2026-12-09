using MyFinances.Entities;

namespace MyFinances.Contracts
{
    /// <summary>One of the reports, as the website's reports page lists it.</summary>
    public record ReportInfo(string Key, string Title, string Description, bool UsesRange);

    public record ReportColumnResponse(string Header, bool Numeric);

    /// <summary>The text people see and, for numbers, the value behind it.</summary>
    public record ReportCellResponse(string Text, decimal? Value);

    /// <summary>A headline figure: a numeric column's total, such as "Income" and its sum.</summary>
    public record ReportFigure(string Label, string Text, decimal? Value);

    public record ReportSeries(string Name, IReadOnlyList<decimal> Values);

    /// <summary>
    /// The report's chart: "share" (one series, parts of a whole),
    /// "flows" (income and expenses side by side) or "line" (one series
    /// over time). Labels run along the bottom, one per value.
    /// </summary>
    public record ReportChartResponse(string Kind, IReadOnlyList<string> Labels, IReadOnlyList<ReportSeries> Series, Currency Currency);

    /// <summary>A quick choice of dates, such as "Last month".</summary>
    public record ReportPreset(string Label, DateOnly From, DateOnly To);

    /// <summary>
    /// A report worked out for some dates, from the same table the
    /// website's page, CSV and PDF print.
    /// </summary>
    public record ReportResponse(
        ReportInfo Report,
        DateOnly From,
        DateOnly To,
        string Period,
        Currency Currency,
        IReadOnlyList<ReportFigure> Figures,
        IReadOnlyList<ReportColumnResponse> Columns,
        IReadOnlyList<IReadOnlyList<ReportCellResponse>> Rows,
        IReadOnlyList<ReportCellResponse>? Totals,
        IReadOnlyList<string> Notes,
        ReportChartResponse? Chart,
        IReadOnlyList<ReportPreset> Presets,
        // One per row, when the report has any: "Line", "Heading" (a group
        // header; only its first cell) or "Subtotal". Empty: every row is a line.
        IReadOnlyList<string>? RowStyles = null);
}
