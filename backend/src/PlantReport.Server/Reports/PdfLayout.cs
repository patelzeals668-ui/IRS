using System.Buffers.Binary;
using System.Text.Json;
using PlantReport.Server.Data;

namespace PlantReport.Server.Reports;

public sealed record PdfLayout(
    string CompanyTitle = "", string HeaderText = "", string FooterText = "",
    string HeaderAlignment = "left", string FooterAlignment = "left",
    string LogoAlignment = "left", string? LogoPng = null,
    bool ShowCompanyTitle = true, bool ShowReportTitle = true,
    bool ShowPrintedAt = true, bool ShowPrintedBy = true, bool ShowRole = false,
    bool ShowReportType = false, bool ShowPageNumbers = true,
    string PrintDetailsPlacement = "header")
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
        else if (!Aligned(HeaderAlignment) || !Aligned(FooterAlignment) || !Aligned(LogoAlignment) ||
                 PrintDetailsPlacement is not ("header" or "footer"))
            error = "Choose a supported placement.";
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
    public static PdfLayout Load(SettingsStore store)
    {
        try { return store.Get(Key) is { } text && JsonSerializer.Deserialize<PdfLayout>(text) is { } saved ? saved : new(); }
        catch (JsonException) { return new(); }
    }
    public void Save(SettingsStore store) => store.Set(Key, JsonSerializer.Serialize(this));
}
