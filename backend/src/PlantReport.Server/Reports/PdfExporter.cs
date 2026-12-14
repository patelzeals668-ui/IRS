using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PlantReport.Server.Reports;

public static class PdfExporter
{
    public static byte[] Render(ExportContext ctx, PdfLayout? layout = null, string role = "")
    {
        layout ??= new();
        var result = ctx.Result;
        var logo = layout.ReadLogo();
        var headerDetails = new List<string>();
        var footerDetails = new List<string>();
        if (layout.HeaderShowPrintedAt) headerDetails.Add($"Printed: {ctx.GeneratedAt:yyyy-MM-dd HH:mm:ss}");
        if (layout.HeaderShowPrintedBy) headerDetails.Add($"Printed by: {ctx.GeneratedBy}");
        if (layout.HeaderShowRole && role.Length > 0) headerDetails.Add($"Role: {role}");
        if (layout.HeaderShowReportType) headerDetails.Add($"Report type: {ctx.Request.Kind}");
        if (layout.HeaderShowWindowsDesktopOperator && ctx.WindowsDesktopOperator is { } wdo)
            headerDetails.Add($"Windows desktop operator: {wdo}");
        if (layout.HeaderShowWindowsServiceAccount)
            headerDetails.Add($"Windows service account: {ctx.WindowsServiceAccount}");

        if (layout.FooterShowPrintedAt) footerDetails.Add($"Printed: {ctx.GeneratedAt:yyyy-MM-dd HH:mm:ss}");
        if (layout.FooterShowPrintedBy) footerDetails.Add($"Printed by: {ctx.GeneratedBy}");
        if (layout.FooterShowRole && role.Length > 0) footerDetails.Add($"Role: {role}");
        if (layout.FooterShowReportType) footerDetails.Add($"Report type: {ctx.Request.Kind}");
        if (layout.FooterShowWindowsDesktopOperator && ctx.WindowsDesktopOperator is { } wdo2)
            footerDetails.Add($"Windows desktop operator: {wdo2}");
        if (layout.FooterShowWindowsServiceAccount)
            footerDetails.Add($"Windows service account: {ctx.WindowsServiceAccount}");
        var colCount = result.Columns.Count;
        var fontSize = colCount <= 6 ? 9f : colCount <= 10 ? 8f : colCount <= 16 ? 6.5f : 5.5f;

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(colCount > 5 ? PageSizes.A4.Landscape() : PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontSize(fontSize));

                if (ctx.Trial)
                {
                    page.Foreground().AlignCenter().AlignMiddle().Rotate(-30)
                        .Text("TRIAL VERSION").FontSize(72).Bold().FontColor(Colors.Red.Lighten4);
                }

                page.Header().Column(col =>
                {
                    if (logo is not null)
                        Aligned(col.Item().PaddingBottom(4), layout.LogoAlignment).Width(88).Height(34).Image(logo).FitArea();
                    col.Item().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            if (layout.ShowCompanyTitle)
                                Aligned(c.Item(), layout.HeaderAlignment).Text(string.IsNullOrWhiteSpace(layout.CompanyTitle) ? ctx.SiteName : layout.CompanyTitle)
                                    .FontSize(10).SemiBold().FontColor(Colors.Grey.Darken2);
                            if (layout.ShowReportTitle)
                                Aligned(c.Item(), layout.HeaderAlignment).Text(result.Title).FontSize(16).Bold().FontColor(Colors.Blue.Darken3);
                            if (!string.IsNullOrWhiteSpace(layout.HeaderText))
                                Aligned(c.Item(), layout.HeaderAlignment).Text(layout.HeaderText).FontSize(8);
                        });
                        if (headerDetails.Count > 0)
                            row.ConstantItem(170).Column(c =>
                            {
                                foreach (var line in headerDetails) c.Item().AlignRight().Text(line).FontSize(8);
                            });
                    });
                    col.Item().PaddingTop(4).LineHorizontal(1).LineColor(Colors.Blue.Darken3);
                });

                page.Content().PaddingTop(8).Column(col =>
                {
                    col.Spacing(8);
                    col.Item().Table(meta =>
                    {
                        meta.ColumnsDefinition(c => { c.ConstantColumn(80); c.RelativeColumn(); c.ConstantColumn(80); c.RelativeColumn(); });
                        void Cell(string label, string value)
                        {
                            meta.Cell().Text(label).FontSize(8).SemiBold().FontColor(Colors.Grey.Darken2);
                            meta.Cell().Text(value).FontSize(8);
                        }
                        Cell("Database", result.Database);
                        Cell("Source table", result.Table);
                        Cell("Period", ctx.PeriodText);
                        Cell("Filters", ctx.FiltersText);
                        Cell("Records", ctx.Truncated ? $"{result.Rows.Count:N0} of {result.Total:N0} (export limit reached)" : $"{result.Total:N0}");
                        Cell("Sort", $"{result.TimeColumn ?? result.Columns[0].Name} {(ctx.Request.Ascending ? "ascending" : "descending")}");
                    });

                    if (result.Summary is { Rows.Count: > 0 } summary)
                    {
                        col.Item().Text(summary.Title).FontSize(10).SemiBold();
                        col.Item().Width(Math.Min(520, 130 * summary.Columns.Count)).Table(t =>
                        {
                            t.ColumnsDefinition(c => { foreach (var _ in summary.Columns) c.RelativeColumn(); });
                            t.Header(h => { foreach (var name in summary.Columns) HeaderCell(h.Cell(), name); });
                            for (var i = 0; i < summary.Rows.Count; i++)
                                foreach (var v in summary.Rows[i])
                                    BodyCell(t.Cell(), v, i);
                        });
                    }

                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c =>
                        {
                            foreach (var column in result.Columns)
                            {
                                if (column.Type == "datetime") c.ConstantColumn(fontSize * 10.5f);
                                else if (column.Type == "number") c.RelativeColumn(0.7f);
                                else c.RelativeColumn(1.4f);
                            }
                        });
                        t.Header(h => { foreach (var column in result.Columns) HeaderCell(h.Cell(), column.Title); });
                        for (var i = 0; i < result.Rows.Count; i++)
                            foreach (var v in result.Rows[i])
                                BodyCell(t.Cell(), ReportService.Format(v), i);
                    });

                    if (result.Rows.Count == 0)
                        col.Item().AlignCenter().PaddingTop(20).Text("No records match the selected period and filters.").Italic();
                });

                page.Footer().Column(col =>
                {
                    col.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten1);
                    if (!string.IsNullOrWhiteSpace(layout.FooterText))
                        Aligned(col.Item().PaddingTop(2), layout.FooterAlignment).Text(layout.FooterText).FontSize(8);
                    if (footerDetails.Count > 0)
                        Aligned(col.Item().PaddingTop(2), layout.FooterAlignment).Text(string.Join("  |  ", footerDetails)).FontSize(7);
                    col.Item().PaddingTop(2).Row(row =>
                    {
                        row.RelativeItem().Text(t =>
                        {
                            t.DefaultTextStyle(x => x.FontSize(7).FontColor(Colors.Grey.Darken1));
                            t.Span($"PlantReport {ctx.AppVersion}");
                            if (ctx.Trial)
                                t.Span("  -  TRIAL VERSION, NOT FOR PRODUCTION USE").FontColor(Colors.Red.Medium).SemiBold();
                        });
                        if (layout.ShowPageNumbers) row.RelativeItem().AlignRight().Text(t =>
                        {
                            t.DefaultTextStyle(x => x.FontSize(7).FontColor(Colors.Grey.Darken1));
                            t.Span("Page ");
                            t.CurrentPageNumber();
                            t.Span(" of ");
                            t.TotalPages();
                        });
                    });
                });
            });
        }).GeneratePdf();
    }

    private static IContainer Aligned(IContainer container, string alignment) => alignment switch
    {
        "center" => container.AlignCenter(),
        "right" => container.AlignRight(),
        _ => container.AlignLeft()
    };

    private static void HeaderCell(IContainer cell, string text) =>
        cell.Background(Colors.Blue.Darken3).PaddingVertical(3).PaddingHorizontal(4)
            .Text(text).FontColor(Colors.White).SemiBold();

    private static void BodyCell(IContainer cell, string text, int rowIndex) =>
        cell.Background(rowIndex % 2 == 0 ? Colors.White : Colors.Grey.Lighten4)
            .BorderBottom(0.25f).BorderColor(Colors.Grey.Lighten2)
            .PaddingVertical(2).PaddingHorizontal(4).Text(text);
}
