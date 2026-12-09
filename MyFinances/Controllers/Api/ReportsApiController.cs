using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Services;
using MyFinances.Services.Reporting;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// The reports, built by the same <see cref="ReportService"/> as
    /// the website's reports pages, and downloaded as the same CSV and
    /// PDF files.
    /// </summary>
    [Route(ApiRoutes.Root + "/reports")]
    public class ReportsApiController : ApiControllerBase
    {
        private readonly ReportService _reports;
        private readonly UserManager<ApplicationUser> _users;

        public ReportsApiController(ReportService reports, UserManager<ApplicationUser> users)
        {
            _reports = reports;
            _users = users;
        }

        /// <summary>Every report, in the order the website lists them.</summary>
        [HttpGet]
        public List<ReportInfo> List() => ReportService.All.Select(Info).ToList();

        /// <summary>One report for some dates (the financial year to date when left out).</summary>
        [HttpGet("{key}")]
        public async Task<ActionResult<ReportResponse>> Get(string key, [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null)
        {
            var report = await BuildAsync(key, from, to);

            return report == null ? NotFound() : Map(report);
        }

        [HttpGet("{key}/csv")]
        public async Task<IActionResult> Csv(string key, [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null)
        {
            var report = await BuildAsync(key, from, to);

            return report == null
                ? NotFound()
                : File(ReportExport.Csv(report), "text/csv", ReportService.ExportName(report) + ".csv");
        }

        [HttpGet("{key}/pdf")]
        public async Task<IActionResult> Pdf(string key, [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null)
        {
            var report = await BuildAsync(key, from, to);

            if (report == null)
                return NotFound();

            var owner = (await _users.GetUserAsync(User))?.FullName ?? User.Identity?.Name ?? "";

            return File(ReportExport.Pdf(report, owner), "application/pdf", ReportService.ExportName(report) + ".pdf");
        }

        private async Task<Report?> BuildAsync(string key, DateOnly? from, DateOnly? to)
        {
            var definition = ReportService.Find(key);

            return definition == null ? null : await _reports.BuildAsync(definition, await _reports.RangeAsync(from, to));
        }

        private static ReportInfo Info(ReportDefinition d) => new(d.Key, d.Title, d.Description, d.UsesRange);

        private static ReportCellResponse Cell(ReportCell c) => new(c.Text, c.Value);

        private static ReportResponse Map(Report report)
        {
            // The headline figures are the totals row's amounts, as the
            // foot of the website's table shows them.
            var figures = new List<ReportFigure>();

            if (report.Totals != null)
            {
                for (var i = 0; i < report.Columns.Count && i < report.Totals.Count; i++)
                {
                    var total = report.Totals[i];

                    if (report.Columns[i].Numeric && total.Value != null && total.Text != "100%")
                        figures.Add(new ReportFigure(report.Columns[i].Header, total.Text, total.Value));
                }
            }

            return new ReportResponse(
                Info(report.Definition),
                report.Range.Start,
                report.Range.End,
                report.Period,
                report.Currency,
                figures,
                report.Columns.Select(c => new ReportColumnResponse(c.Header, c.Numeric)).ToList(),
                report.Rows.Select(r => (IReadOnlyList<ReportCellResponse>)r.Select(Cell).ToList()).ToList(),
                report.Totals?.Select(Cell).ToList(),
                report.Notes.ToList(),
                report.Rows.Any() ? Chart(report) : null,
                ReportService.Presets(UserPreferences.Today)
                    .Select(p => new ReportPreset(p.Label, p.Range.Start, p.Range.End))
                    .ToList(),
                report.HasRowStyles
                    ? Enumerable.Range(0, report.Rows.Count).Select(i => report.StyleOf(i).ToString()).ToList()
                    : null);
        }

        /// <summary>
        /// The website hands its chart a loose object for Chart.js; the app
        /// gets the same numbers as labels and named series.
        /// </summary>
        private static ReportChartResponse? Chart(Report report)
        {
            if (report.Chart == null)
                return null;

            var data = JsonSerializer.SerializeToElement(report.Chart.Data, new JsonSerializerOptions(JsonSerializerDefaults.Web));

            List<string> Labels() => data.TryGetProperty("labels", out var l)
                ? l.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
                : [];

            List<decimal> Values(string name) => data.TryGetProperty(name, out var v)
                ? v.EnumerateArray().Select(x => x.GetDecimal()).ToList()
                : [];

            var series = report.Chart.Kind switch
            {
                "flows" => new List<ReportSeries> { new("Income", Values("income")), new("Expenses", Values("expenses")) },
                "line" => [new(data.TryGetProperty("label", out var label) ? label.GetString() ?? report.Definition.Title : report.Definition.Title, Values("values"))],
                _ => [new(report.Definition.Title, Values("values"))]
            };

            return new ReportChartResponse(report.Chart.Kind, Labels(), series, report.Currency);
        }
    }
}
