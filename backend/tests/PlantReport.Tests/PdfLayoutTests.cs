using PlantReport.Server.Reports;

namespace PlantReport.Tests;

public class PdfLayoutTests
{
    private const string SampleLogo = "iVBORw0KGgoAAAANSUhEUgAAADAAAAAQCAIAAADfzGvmAAAAKUlEQVR4nGNQzD9AEhLQ8acpYhh10KiDRh006qBRB406aNRBow6ir4MAsS5mHxF5dPIAAAAASUVORK5CYII=";

    [Fact]
    public void LayoutDefaultsAndCustomSettingsRoundTrip()
    {
        using var app = new TempAppData();
        Assert.True(PdfLayout.Load(app.Settings).HeaderShowPageNumbers);
        var layout = new PdfLayout(
            HeaderText: "Production header",
            FooterAlignment: "center",
            HeaderShowPageNumbers: false,
            FooterShowPrintedBy: true);
        layout.Save(app.Settings);
        Assert.Equal(layout, PdfLayout.Load(app.Settings));
    }

    [Theory]
    [InlineData("up", null)]
    [InlineData("left", "not a PNG")]
    [InlineData("left", "aGVsbG8=")]
    public void InvalidLayoutIsRejected(string alignment, string? logo)
    {
        Assert.False(new PdfLayout(HeaderAlignment: alignment, LogoPng: logo).TryValidate(out var reason));
        Assert.NotEmpty(reason);
    }

    [Fact]
    public void CustomLayoutProducesAPdf()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var layout = new PdfLayout(
            CompanyTitle: "Cloud Fixture Company",
            HeaderText: "Header marker",
            FooterText: "Footer marker",
            LogoPng: SampleLogo,
            LogoAlignment: "right",
            HeaderAlignment: "center",
            FooterAlignment: "center",
            HeaderShowReportType: true,
            HeaderShowRole: true,
            HeaderShowPageNumbers: false,
            FooterShowPrintedBy: true);
        Assert.True(layout.TryValidate(out var error), error);
        var report = new ReportResult("Example data report", "Fixture", "Samples", null, null,
            [new("Value", "Value", "text")], [new object?[] { "record" }], 1, 1, 1, null);
        var context = new ExportContext(new ReportRequest { Database = report.Database, Kind = ReportKind.DataLog },
            report, "Fixture", "Test Operator", new DateTime(2026,12,14), false, "1.0");
        var pdf = PdfExporter.Render(context, layout, "Admin");
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf.AsSpan(0,5)));
        if (Environment.GetEnvironmentVariable("PLANTREPORT_PDF_LAYOUT_TEST_OUTPUT") is { Length: > 0 } output)
            File.WriteAllBytes(output, pdf);
    }

    [Fact]
    public void ActiveTrialCanRenderMultiPagePdf()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var rows = Enumerable.Range(1, 140).Select(x => new object?[] { $"Sample reading {x}" }).ToArray();
        var report = new ReportResult("Trial PDF verification", "Fixture", "Samples", null, null,
            [new("Value", "Value", "text")], rows, rows.Length, rows.Length, rows.Length, null);
        var context = new ExportContext(new ReportRequest { Database = report.Database, Kind = ReportKind.DataLog },
            report, "Fixture", "Test Operator", new DateTime(2026, 12, 15), true, "1.0");
        var pdf = PdfExporter.Render(context, new PdfLayout(HeaderShowPageNumbers: true));
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf.AsSpan(0, 5)));
        if (Environment.GetEnvironmentVariable("PLANTREPORT_TRIAL_PDF_TEST_OUTPUT") is { Length: > 0 } output)
            File.WriteAllBytes(output, pdf);
    }

    [Fact]
    public void IndependentHeaderAndFooterFields()
    {
        var layout = new PdfLayout(
            HeaderShowPrintedBy: true,
            HeaderShowReportType: true,
            FooterShowPrintedAt: true,
            FooterShowWindowsServiceAccount: true);
        Assert.True(layout.HeaderShowPrintedBy);
        Assert.True(layout.HeaderShowReportType);
        Assert.True(layout.HeaderShowPrintedAt);
        Assert.False(layout.FooterShowPrintedBy);
        Assert.True(layout.FooterShowPrintedAt);
        Assert.True(layout.FooterShowWindowsServiceAccount);
    }

    [Fact]
    public void SameFieldSelectableInBothHeaderAndFooter()
    {
        var layout = new PdfLayout(
            HeaderShowPrintedBy: true,
            FooterShowPrintedBy: true,
            HeaderShowPageNumbers: true,
            FooterShowPageNumbers: true);
        Assert.True(layout.HeaderShowPrintedBy);
        Assert.True(layout.FooterShowPrintedBy);
        Assert.True(layout.HeaderShowPageNumbers);
        Assert.True(layout.FooterShowPageNumbers);
    }

    [Fact]
    public void LegacyLayoutWithHeaderPlacementMapsToHeaderSection()
    {
        using var app = new TempAppData();
        var legacyJson = @"{
            ""companyTitle"": ""Acme"",
            ""headerText"": ""Header text"",
            ""footerText"": ""Footer text"",
            ""headerAlignment"": ""left"",
            ""footerAlignment"": ""left"",
            ""logoAlignment"": ""left"",
            ""logoPng"": null,
            ""showCompanyTitle"": true,
            ""showReportTitle"": true,
            ""showPrintedAt"": true,
            ""showPrintedBy"": true,
            ""showRole"": false,
            ""showReportType"": false,
            ""showPageNumbers"": true,
            ""printDetailsPlacement"": ""header""
        }";
        app.Settings.Set("report.pdf-layout", legacyJson);
        var layout = PdfLayout.Load(app.Settings);
        Assert.True(layout.HeaderShowCompanyTitle);
        Assert.True(layout.HeaderShowReportTitle);
        Assert.True(layout.HeaderShowPrintedAt);
        Assert.True(layout.HeaderShowPrintedBy);
        Assert.True(layout.HeaderShowPageNumbers);
        Assert.False(layout.FooterShowCompanyTitle);
        Assert.False(layout.FooterShowPrintedBy);
        Assert.False(layout.FooterShowPageNumbers);
    }

    [Fact]
    public void LegacyLayoutWithFooterPlacementMapsToFooterSection()
    {
        using var app = new TempAppData();
        var legacyJson = @"{
            ""companyTitle"": ""Acme"",
            ""headerText"": ""Header text"",
            ""footerText"": ""Footer text"",
            ""headerAlignment"": ""left"",
            ""footerAlignment"": ""left"",
            ""logoAlignment"": ""left"",
            ""logoPng"": null,
            ""showCompanyTitle"": true,
            ""showReportTitle"": true,
            ""showPrintedAt"": true,
            ""showPrintedBy"": true,
            ""showRole"": false,
            ""showReportType"": false,
            ""showPageNumbers"": true,
            ""printDetailsPlacement"": ""footer""
        }";
        app.Settings.Set("report.pdf-layout", legacyJson);
        var layout = PdfLayout.Load(app.Settings);
        Assert.False(layout.HeaderShowCompanyTitle);
        Assert.False(layout.HeaderShowPrintedBy);
        Assert.False(layout.HeaderShowPageNumbers);
        Assert.True(layout.FooterShowCompanyTitle);
        Assert.True(layout.FooterShowPrintedAt);
        Assert.True(layout.FooterShowPrintedBy);
        Assert.True(layout.FooterShowPageNumbers);
    }

    [Fact]
    public void NewLayoutWithoutPlacementUsesPerSectionDefaults()
    {
        using var app = new TempAppData();
        var layout = new PdfLayout(HeaderText: "New header");
        layout.Save(app.Settings);
        var loaded = PdfLayout.Load(app.Settings);
        Assert.Equal("New header", loaded.HeaderText);
        Assert.True(loaded.HeaderShowPrintedBy);
        Assert.False(loaded.FooterShowPrintedBy);
        Assert.Null(loaded.PrintDetailsPlacement);
    }

    [Fact]
    public void BrowserIdentityFallbackUsesAuthenticatedPlantReportUser()
    {
        var report = new ReportResult("Example data report", "Fixture", "Samples", null, null,
            [new("Value", "Value", "text")], [new object?[] { "record" }], 1, 1, 1, null);
        var context = new ExportContext(
            new ReportRequest { Database = report.Database, Kind = ReportKind.DataLog },
            report, "Fixture", "jsmith", new DateTime(2026,12,14), false, "1.0",
            WindowsDesktopOperator: null,
            WindowsServiceAccount: "NT SERVICE\\PlantReport");

        Assert.Equal("jsmith", context.GeneratedBy);
        Assert.Null(context.WindowsDesktopOperator);
        Assert.Equal("NT SERVICE\\PlantReport", context.WindowsServiceAccount);

        var layout = new PdfLayout(HeaderShowPrintedBy: true, FooterShowWindowsServiceAccount: true);
        var pdf = PdfExporter.Render(context, layout, "Viewer");
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf.AsSpan(0,5)));
    }
}
