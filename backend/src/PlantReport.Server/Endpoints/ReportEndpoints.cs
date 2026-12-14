using System.Security.Claims;
using PlantReport.Server.Data;
using PlantReport.Server.Explorer;
using PlantReport.Server.Licensing;
using PlantReport.Server.Reports;
using PlantReport.Server.Source;

namespace PlantReport.Server.Endpoints;

public static class ReportEndpoints
{
    public sealed record ExportRequest(ReportRequest Report, string Format);

    public static void MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/databases", async (string? connectionId, ExplorerConnectionStore sources, ClaimsPrincipal me, SourceCatalog catalog, CancellationToken ct) =>
            Results.Ok(await catalog.ListDatabasesAsync(sources.Get(me.UserName(), connectionId), ct))).RequireAuthorization();

        app.MapGet("/api/databases/{database}/tables", async (string database, string? connectionId, ExplorerConnectionStore sources, ClaimsPrincipal me, SourceCatalog catalog, CancellationToken ct) =>
            Results.Ok(await catalog.ListTablesAsync(sources.Get(me.UserName(), connectionId), database, ct))).RequireAuthorization();

        app.MapGet("/api/reports/options", async (string database, string connectionId, ExplorerConnectionStore sources,
            ClaimsPrincipal me, ReportService reports, CancellationToken ct) =>
            Results.Ok(await reports.DiscoverAsync(sources.Get(me.UserName(), connectionId), database, ct))).RequireAuthorization();

        app.MapPost("/api/reports/query", async (ReportRequest req, ExplorerConnectionStore sources, ClaimsPrincipal me, ReportService reports, CancellationToken ct) =>
            Results.Ok(await reports.RunAsync(sources.Get(me.UserName(), req.ConnectionId), req, ct))).RequireAuthorization();

        app.MapPost("/api/reports/export", async (ExportRequest req, ReportService reports, ExplorerConnectionStore sources, LicenseService license, SettingsStore settings,
            ReportExportService exports, IConfiguration config, ClaimsPrincipal me, HttpContext ctx, CancellationToken ct) =>
        {
            var format = req.Format?.ToLowerInvariant();
            if (format is not ("pdf" or "xlsx"))
                return EndpointHelpers.Problem(400, "Format must be 'pdf' or 'xlsx'.");

            var maxRows = config.GetValue("PlantReport:MaxExportRows", format == "pdf" ? 20_000 : 200_000);
            var source = sources.Get(me.UserName(), req.Report.ConnectionId);
            var result = await reports.RunAsync(source, req.Report, ct, maxRows);
            var status = license.GetStatus();
            var context = new ExportContext(req.Report, result,
                settings.Get(SettingsKeys.SiteName) ?? SettingsKeys.DefaultSiteName,
                me.FindFirstValue("display_name") ?? me.UserName(), DateTime.Now,
                status.Mode == LicenseMode.Trial, Program.AppVersion,
                WindowsDesktopOperator: null,
                WindowsServiceAccount: $"NT SERVICE\\{Program.ServiceName}");

            ct.ThrowIfCancellationRequested();
            var export = exports.Generate(context, format, source.Id, "Report.Exported", me.UserName(), ctx.ClientIp(), me.IsInRole("Admin") ? "Admin" : "Viewer");
            ctx.Response.Headers["X-Content-SHA256"] = export.Sha256;
            return Results.File(export.Bytes, export.ContentType, export.FileName);
        }).RequireAuthorization().RequireWritable();
    }
}
