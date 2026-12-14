using System.Security.Claims;
using System.Text.Json;
using PlantReport.Server.Audit;
using PlantReport.Server.Auth;
using PlantReport.Server.Explorer;
using PlantReport.Server.History;
using PlantReport.Server.Data;
using PlantReport.Server.Licensing;
using PlantReport.Server.Reports;
using PlantReport.Server.Source;

namespace PlantReport.Server.Endpoints;

public static class HistoryEndpoints
{
    public static void MapHistory(this WebApplication app)
    {
        var group = app.MapGroup("/api/history").RequireAuthorization();
        group.MapPost("/start", async (SourceSelection req, ClaimsPrincipal me, ExplorerConnectionStore store,
            Archive archive, HistoryReader reader, AuditTrail audit, CancellationToken ct) =>
        {
            if (new[]{req.Connection,req.Database,req.Schema,req.Table}.Any(string.IsNullOrWhiteSpace))
                throw new ExplorerException(400,"Select the source and table in Data Explorer.");
            var source = store.Get(me.UserName(),req.Connection);
            var plan = await reader.Describe(source,req,me.UserName(),ct);
            await reader.Read(source,plan,null,ct);
            audit.Write(me.UserName(),"History.StartRequested",plan.Id);
            archive.SetActive(plan);
            return Results.Ok(plan);
        }).RequireAdmin().RequireWritable();

        group.MapPost("/stop", (Archive archive, ClaimsPrincipal me, AuditTrail audit) =>
        {
            audit.Write(me.UserName(),"History.StopRequested","Stop service collection and retain samples.");
            archive.SetActive(null);
            return Results.NoContent();
        }).RequireAdmin();

        group.MapPost("/{id}/pause", (string id, Archive archive, ClaimsPrincipal me, AuditTrail audit) =>
        {
            if (!archive.List().Any(p => p.Id == id)) return Results.NotFound();
            audit.Write(me.UserName(),"History.PauseRequested",id);
            archive.Pause(id);
            return Results.NoContent();
        }).RequireAdmin();

        group.MapGet("/", (Archive archive, ExplorerConnectionStore store, ClaimsPrincipal me, Collector collector, ReportingScope scope) =>
        {
            var visible = store.List(me.UserName()).Select(c => c.Id).ToHashSet();
            var plans = archive.List().Where(p => scope.AllowsObject(p.Host,p.Source.Database,p.Source.Schema,p.Source.Table)
                && (me.IsInRole(Roles.Admin) || visible.Contains(p.Source.Connection))).ToArray();
            var allowed = plans.Select(p => p.Id).ToHashSet();
            var activeIds = archive.List(true).Where(p => allowed.Contains(p.Id)).Select(p => p.Id).ToArray();
            var statuses = activeIds.ToDictionary(id => id, id => collector.StatusFor(id));
            // Keep the old singular fields for existing clients.
            var active = activeIds.FirstOrDefault();
            return Results.Ok(new { plans, activeIds, statuses, capacity = Archive.MaxActive,
                active, status = active is null ? null : collector.StatusFor(active) });
        });
        group.MapPost("/{id}/preview", (string id, ArchiveExportRequest req, Archive archive,
            ExplorerConnectionStore store, ClaimsPrincipal me, ReportingScope scope, CancellationToken ct) =>
        {
            var p = archive.List().Find(x=>x.Id==id);
            if (p==null || !scope.AllowsObject(p.Host,p.Source.Database,p.Source.Schema,p.Source.Table) || (!me.IsInRole(Roles.Admin) && !store.List(me.UserName()).Any(c=>c.Id==p.Source.Connection)))
                return Results.NotFound();
            return Results.Ok(ArchiveReport.Build(archive,p,req with { Format = "xlsx" },preview:true,cancellationToken:ct));
        });
        group.MapPost("/{id}/export", (string id, ArchiveExportRequest req, Archive archive, ExplorerConnectionStore store,
            ClaimsPrincipal me, SettingsStore settings, LicenseService license, ReportExportService exports, HttpContext ctx, ReportingScope scope, CancellationToken ct) =>
        {
            var p = archive.List().Find(x=>x.Id==id);
            if (p==null || !scope.AllowsObject(p.Host,p.Source.Database,p.Source.Schema,p.Source.Table) || (!me.IsInRole(Roles.Admin) && !store.List(me.UserName()).Any(c=>c.Id==p.Source.Connection)))
                return Results.NotFound();
            var range = ArchiveReport.Range(req);
            var result = ArchiveReport.Build(archive,p,req,cancellationToken:ct);
            var context = new ExportContext(new ReportRequest {Database=p.Source.Database,Table=p.Source.Table,Kind=ReportKind.DataLog,
                From=range.From,To=range.To,Ascending=true},result,
                settings.Get(SettingsKeys.SiteName) ?? SettingsKeys.DefaultSiteName,
                me.FindFirstValue("display_name") ?? me.UserName(), DateTime.Now,
                license.GetStatus().Mode==LicenseMode.Trial,Program.AppVersion)
            {
                FilterDescription=range.Machine
                    ? $"Machine time ({p.Source.Timestamp}), source wall clock with no timezone conversion; {range.From:O} to {range.To:O}, end exclusive. " +
                      $"Rows with invalid or missing timestamp in this archive: {result.InvalidMachineTimestampsInArchive} (not eligible). Source {p.Host}; profile {p.Id}."
                    : $"Archived time UTC {range.From:O} to {range.To:O} (end exclusive); machine time remains as stored. Source {p.Host}; profile {p.Id}."
            };
            ct.ThrowIfCancellationRequested();
            var export = exports.Generate(context,req.Format,p.Id,"History.Exported",me.UserName(),ctx.ClientIp(), me.IsInRole("Admin") ? "Admin" : "Viewer");
            ctx.Response.Headers["X-Content-SHA256"]=export.Sha256;
            return Results.File(export.Bytes,export.ContentType,export.FileName);
        }).RequireWritable();
        group.MapGet("/{id}", (string id, long? before, Archive archive, ClaimsPrincipal me, ExplorerConnectionStore store, Collector collector, ReportingScope scope) =>
        {
            var p = archive.List().Find(x=>x.Id==id);
            if (p==null || !scope.AllowsObject(p.Host,p.Source.Database,p.Source.Schema,p.Source.Table) || (!me.IsInRole(Roles.Admin) && !store.List(me.UserName()).Any(c=>c.Id==p.Source.Connection)))
                return Results.NotFound();
            var state = archive.State(id);
            var rows = archive.Page(id,before).Select(r=>new { r.Id, r.Observed, values=JsonSerializer.Deserialize<JsonElement>(r.Payload) });
            var snapshot = before is null && archive.List(true).Any(x=>x.Id==id) ? collector.SnapshotFor(id) : null;
            var live = snapshot is null ? null : new { snapshot.ReadUtc,
                values = snapshot.Payload is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(snapshot.Payload) };
            return Results.Ok(new { state.LastPoll, state.LastChange, rows, live });
        });
    }
}
