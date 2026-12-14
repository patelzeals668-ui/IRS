using System.Security.Cryptography;
using PlantReport.Server.Audit;
using PlantReport.Server.Data;

namespace PlantReport.Server.Reports;

public sealed record ReportExport(byte[] Bytes, string FileName, string ContentType, string Sha256);

public sealed class ReportExportService(AuditTrail audit, SettingsStore settings)
{
    public ReportExport Generate(ExportContext context, string format, string sourceId, string action, string user, string? clientIp, string role)
    {
        var result = context.Result;
        var bytes = format == "pdf" ? PdfExporter.Render(context, PdfLayout.Load(settings), role) : ExcelExporter.Render(context);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var fileName = $"{Safe(result.Database)}_{Safe(result.Table)}_{context.GeneratedAt:yyyyMMdd_HHmmss}.{format}";
        audit.Write(user, action,
            $"{result.Title} exported as {format.ToUpperInvariant()}: source={sourceId}, db={result.Database}, table={result.Table}, period={context.PeriodText}, filters={context.FiltersText}, columns={string.Join(", ", result.Columns.Select(c => c.Name))}, rows={result.Rows.Count}, file={fileName}, sha256={hash}.",
            clientIp);
        return new(bytes, fileName,
            format == "pdf" ? "application/pdf" : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", hash);
    }

    private static string Safe(string value) =>
        string.Concat(value.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_'));
}
