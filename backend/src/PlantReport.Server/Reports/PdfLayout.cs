using System.Buffers.Binary;
using System.Text.Json;
using PlantReport.Server.Data;

namespace PlantReport.Server.Reports;

public sealed record PdfLayout(
    string CompanyTitle = "", string HeaderText = "", string FooterText = "",
    string HeaderAlignment = "left", string FooterAlignment = "left",
    string LogoAlignment = "left", string? LogoPng = null,
    // Per-section field selection (new format)
    bool HeaderShowCompanyTitle = true, bool HeaderShowReportTitle = true,
    bool HeaderShowPrintedAt = true, bool HeaderShowPrintedBy = true,
    bool HeaderShowRole = false, bool HeaderShowReportType = false,
    bool HeaderShowPageNumbers = true,
    bool HeaderShowWindowsDesktopOperator = false,
    bool HeaderShowWindowsServiceAccount = false,
    bool FooterShowCompanyTitle = false, bool FooterShowReportTitle = false,
    bool FooterShowPrintedAt = false, bool FooterShowPrintedBy = false,
    bool FooterShowRole = false, bool FooterShowReportType = false,
    bool FooterShowPageNumbers = false,
    bool FooterShowWindowsDesktopOperator = false,
    bool FooterShowWindowsServiceAccount = false,
    // Legacy compatibility: deserialized from old saved layouts, ignored when saving new ones
    bool ShowCompanyTitle = true, bool ShowReportTitle = true,
    bool ShowPrintedAt = true, bool ShowPrintedBy = true, bool ShowRole = false,
    bool ShowReportType = false, bool ShowPageNumbers = true,
    string? PrintDetailsPlacement = null)
{
    public const int MaxLogoBytes = 160_000;
    private static bool Aligned(string s) => s is "left" or "center" or "right";
    private static bool Line(string? value, int max) =>
        value is not null && value.Length <= max && !value.Any(char.IsControl);

    public bool TryValidate(out string error)
    {
        error = "";
        if (!Line(CompanyTitle, 80) || !Line(HeaderText, 120) || !Line(FooterText, 120))
            error = "Use one line per text field, up to 80 characters for company name and 120 for the header and footer.";
        else if (!Aligned(HeaderAlignment) || !Aligned(FooterAlignment) || !Aligned(LogoAlignment))
            error = "Choose a supported alignment.";
        else if (LogoPng is not null && ReadLogo() is null)
            error = "Choose a valid PNG logo, up to 160 KB and 1200 × 600 pixels.";
        return error.Length == 0;
    }

    internal byte[]? ReadLogo()
    {
        if (string.IsNullOrWhiteSpace(LogoPng) || LogoPng.Length > (MaxLogoBytes + 2) / 3 * 4) return null;
        byte[] png;
        try { png = Convert.FromBase64String(LogoPng); }
        catch (FormatException) { return null; }
        if (png.Length < 33 || png.Length > MaxLogoBytes ||
            !png.AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}) ||
            !png.AsSpan(12, 4).SequenceEqual("IHDR"u8)) return null;
        var w = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4));
        var h = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4));
        if (w is 0 or > 1200 || h is 0 or > 600 || w * h > 720_000) return null;
        try { using var image = QuestPDF.Infrastructure.Image.FromBinaryData(png); }
        catch (Exception) { return null; }
        return png;
    }

    private const string Key = "report.pdf-layout";
    private static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

    public static PdfLayout Load(SettingsStore store)
    {
        try
        {
            var text = store.Get(Key);
            if (text is null) return new();
            var saved = JsonSerializer.Deserialize<PdfLayout>(text, _jsonOpts);
            if (saved is null) return new();
            // Legacy layouts carry PrintDetailsPlacement; remap them to per-section fields.
            if (saved.PrintDetailsPlacement is not null)
            {
                var legacy = JsonSerializer.Deserialize<LegacyPdfLayout>(text, _jsonOpts);
                if (legacy is null) return saved;
                bool toFooter = string.Equals(legacy.PrintDetailsPlacement, "footer", StringComparison.OrdinalIgnoreCase);
                return saved with
                {
                    HeaderShowCompanyTitle = toFooter ? false : legacy.ShowCompanyTitle,
                    HeaderShowReportTitle = toFooter ? false : legacy.ShowReportTitle,
                    HeaderShowPrintedAt = toFooter ? false : legacy.ShowPrintedAt,
                    HeaderShowPrintedBy = toFooter ? false : legacy.ShowPrintedBy,
                    HeaderShowRole = toFooter ? false : legacy.ShowRole,
                    HeaderShowReportType = toFooter ? false : legacy.ShowReportType,
                    HeaderShowPageNumbers = toFooter ? false : legacy.ShowPageNumbers,
                    HeaderShowWindowsDesktopOperator = false,
                    HeaderShowWindowsServiceAccount = false,
                    FooterShowCompanyTitle = toFooter ? legacy.ShowCompanyTitle : false,
                    FooterShowReportTitle = toFooter ? legacy.ShowReportTitle : false,
                    FooterShowPrintedAt = toFooter ? legacy.ShowPrintedAt : false,
                    FooterShowPrintedBy = toFooter ? legacy.ShowPrintedBy : false,
                    FooterShowRole = toFooter ? legacy.ShowRole : false,
                    FooterShowReportType = toFooter ? legacy.ShowReportType : false,
                    FooterShowPageNumbers = toFooter ? legacy.ShowPageNumbers : false,
                    FooterShowWindowsDesktopOperator = false,
                    FooterShowWindowsServiceAccount = false,
                    PrintDetailsPlacement = null,
                };
            }
            return saved;
        }
        catch (JsonException) { return new(); }
    }

    private sealed class LegacyPdfLayout
    {
        public string CompanyTitle { get; set; } = "";
        public string HeaderText { get; set; } = "";
        public string FooterText { get; set; } = "";
        public string HeaderAlignment { get; set; } = "left";
        public string FooterAlignment { get; set; } = "left";
        public string LogoAlignment { get; set; } = "left";
        public string? LogoPng { get; set; }
        public bool ShowCompanyTitle { get; set; } = true;
        public bool ShowReportTitle { get; set; } = true;
        public bool ShowPrintedAt { get; set; } = true;
        public bool ShowPrintedBy { get; set; } = true;
        public bool ShowRole { get; set; } = false;
        public bool ShowReportType { get; set; } = false;
        public bool ShowPageNumbers { get; set; } = true;
        public string? PrintDetailsPlacement { get; set; }
    }

    public void Save(SettingsStore store) => store.Set(Key, JsonSerializer.Serialize(this));
}
