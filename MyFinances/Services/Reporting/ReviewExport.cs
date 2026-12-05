using MyFinances.Contracts;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MyFinances.Services.Reporting
{
    /// <summary>
    /// The year-end review as a PDF. Each section is printed from the very
    /// cells the page and the phone show (through the reports' own table
    /// code and the app's Montserrat), so the PDF cannot show other figures.
    /// It carries the personal-data warning (4.16) at the top and in the footer.
    /// </summary>
    public static class ReviewExport
    {
        public static string FileName(YearReviewResponse review) =>
            $"year-review-{review.From:yyyy-MM-dd}-to-{review.To:yyyy-MM-dd}.pdf";

        /// <summary>The sections as reports, cell for cell: what the PDF prints.</summary>
        public static List<Report> Sections(YearReviewResponse review) =>
            review.Sections.Select(section =>
            {
                var report = new Report
                {
                    Definition = new ReportDefinition(section.Key, section.Title, "journal-text", section.Title),
                    Range = new DateRange(review.From, review.To),
                    Currency = review.Currency,
                    Columns = section.Columns.Select(c => new ReportColumn(c.Header, c.Numeric)).ToList()
                };

                foreach (var row in section.Rows)
                    report.Add(row.Select(c => new ReportCell(c.Text, c.Value)).ToArray());

                report.Totals = section.Totals?.Select(c => new ReportCell(c.Text, c.Value)).ToList();
                report.Notes.AddRange(section.Notes);

                return report;
            }).ToList();

        public static byte[] YearPdf(YearReviewResponse review, string ownerName)
        {
            const string navy = "#0f1f3d";
            const string teal = "#0f766e";
            const string muted = "#64748b";

            var sections = Sections(review);

            return Document.Create(document =>
            {
                document.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.Margin(36);
                    page.DefaultTextStyle(t => t.FontSize(9).FontFamily(DocumentFonts.Family).FontColor(navy));

                    page.Header().PaddingBottom(14).Column(column =>
                    {
                        column.Item().Text("MyFinances").FontSize(10).SemiBold().FontColor(teal);
                        column.Item().Text("Year-end review").FontSize(18).Bold();
                        column.Item().Text($"{review.From:d MMM yyyy} – {review.To:d MMM yyyy} · {ownerName} · amounts in {review.Currency} unless shown").FontColor(muted);
                    });

                    page.Content().Column(column =>
                    {
                        column.Item().PaddingBottom(10).Text(review.Warning).FontSize(8).SemiBold().FontColor(muted);

                        foreach (var section in sections)
                        {
                            column.Item().PaddingTop(14).PaddingBottom(4).Text(section.Definition.Title).FontSize(12).Bold();
                            ReportExport.Body(column, section);
                        }

                        foreach (var note in review.Notes)
                            column.Item().PaddingTop(6).Text(note).FontSize(8).FontColor(muted);
                    });

                    page.Footer().Row(row =>
                    {
                        row.RelativeItem(3).Text($"Produced {Clock.Now:d MMM yyyy, HH:mm}. Contains personal details; keep it private.").FontSize(7).FontColor(muted);
                        row.RelativeItem().AlignRight().Text(t =>
                        {
                            t.DefaultTextStyle(s => s.FontSize(7).FontColor(muted));
                            t.Span("Page ");
                            t.CurrentPageNumber();
                            t.Span(" of ");
                            t.TotalPages();
                        });
                    });
                });
            }).GeneratePdf();
        }
    }
}
