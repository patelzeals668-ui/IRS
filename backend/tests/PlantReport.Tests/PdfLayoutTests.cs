using PlantReport.Server.Reports;

namespace PlantReport.Tests;

public class PdfLayoutTests
{
    private const string SampleLogo = "iVBORw0KGgoAAAANSUhEUgAAADAAAAAQCAIAAADfzGvmAAAAKUlEQVR4nGNQzD9AEhLQ8acpYhh10KiDRh006qBRB406aNRBow6ir4MAsS5mHxF5dPIAAAAASUVORK5CYII=";

    [Fact]
    public void LayoutDefaultsAndCustomSettingsRoundTrip()
    {
        using var app = new TempAppData();
        Assert.True(PdfLayout.Load(app.Settings).ShowPageNumbers);
        var layout = new PdfLayout(HeaderText: "Production header", FooterAlignment: "center", ShowPageNumbers: false);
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
        var layout = new PdfLayout(CompanyTitle: "Cloud Fixture Company", HeaderText: "Header marker", FooterText: "Footer marker",
            LogoPng: SampleLogo, LogoAlignment: "right", HeaderAlignment: "center", FooterAlignment: "center", ShowReportType: true,
            ShowRole: true, ShowPageNumbers: false, PrintDetailsPlacement: "footer");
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
}
