using System.Security.Claims;
using System.Text.Json;
using PlantReport.Server.Audit;
using PlantReport.Server.Auth;
using PlantReport.Server.Explorer;
using PlantReport.Server.History;

namespace PlantReport.Server.Endpoints;

public static class HistoryEndpoints
{
    public static void MapHistory(this WebApplication app)
    {
        var group = app.MapGroup("/api/history").RequireAuthorization();
        group.MapPost("/start", async (SourceSelection req, ClaimsPrincipal me, ExplorerConnectionStore store,
            Archive archive, HistoryReader reader, AuditTrail audit, CancellationToken ct) =>
        {
            if (new[]{req.Connection,req.Database,req.Schema,req.Table,req.Timestamp}.Any(string.IsNullOrWhiteSpace))
                throw new ExplorerException(400,"Select the source, table and timestamp.");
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

        group.MapGet("/", (Archive archive, ExplorerConnectionStore store, ClaimsPrincipal me, Collector collector) =>
        {
            var visible = store.List(me.UserName()).Select(c => c.Id).ToHashSet();
            var plans = archive.List().Where(p => me.IsInRole(Roles.Admin) || visible.Contains(p.Source.Connection)).ToArray();
            var allowed = plans.Select(p => p.Id).ToHashSet();
            var activeIds = archive.List(true).Where(p => allowed.Contains(p.Id)).Select(p => p.Id).ToArray();
            var statuses = activeIds.ToDictionary(id => id, id => collector.StatusFor(id));
            // Keep the old singular fields for existing clients.
            var active = activeIds.FirstOrDefault();
            return Results.Ok(new { plans, activeIds, statuses, capacity = Archive.MaxActive,
                active, status = active is null ? null : collector.StatusFor(active) });
        });
        group.MapGet("/{id}", (string id, long? before, Archive archive, ClaimsPrincipal me, ExplorerConnectionStore store) =>
        {
            var p = archive.List().Find(x=>x.Id==id);
            if (p==null || (!me.IsInRole(Roles.Admin) && !store.List(me.UserName()).Any(c=>c.Id==p.Source.Connection)))
                return Results.NotFound();
            var state = archive.State(id);
            var rows = archive.Page(id,before).Select(r=>new { r.Id, r.Observed, values=JsonSerializer.Deserialize<JsonElement>(r.Payload) });
            return Results.Ok(new { state.LastPoll, state.LastChange, rows });
        });
    }
}
