using System.Diagnostics;
using Microsoft.Data.SqlClient;
using PlantReport.Server.Auth;
using PlantReport.Server.Explorer;
using PlantReport.Server.Licensing;

namespace PlantReport.Server.History;

public record CollectorState(string? Id, string Message, long DurationMs, bool Failed);

public sealed class Collector(Archive archive, HistoryReader reader, ExplorerConnectionStore store, UserStore users,
    LicenseService license, ILogger<Collector> logger) : BackgroundService
{
    public volatile CollectorState Status = new(null,"Starting",0,false);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        var failures = 0;
        string? lastPlan = null;
        var retry = DateTimeOffset.MinValue;
        while (await timer.WaitForNextTickAsync(ct))
        {
            var started = Stopwatch.StartNew();
            try
            {
                var p = archive.List(true).SingleOrDefault();
                if (p == null)
                {
                    Status = new(null,"Stopped",0,false);
                    lastPlan = null;
                    continue;
                }
                if (lastPlan != p.Id) { failures=0; retry=DateTimeOffset.MinValue; lastPlan=p.Id; }
                if (DateTimeOffset.UtcNow < retry) continue;
                if (users.Find(p.Owner) is not { IsDisabled:false, Role:Roles.Admin } || license.GetStatus().ReadOnly)
                    throw new ExplorerException(403,"Collection paused. Check administrator access and licensing.");
                var source = store.Get(p.Owner,p.Source.Connection);
                if (source.DataSource != p.Host) throw new ExplorerException(409,"Source changed. Reconfigure the archive.");
                var state = archive.State(p.Id);
                var batch = await reader.Read(source,p,state.LastId,ct);
                archive.Commit(p,state,batch.Rows,batch.Last,DateTimeOffset.UtcNow);
                failures=0;
                Status = new(p.Id, batch.Rows.Count == 500 ? "Catching up" : "Connected",started.ElapsedMilliseconds,false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                var error = ex is SqlException sql ? SqlErrorTranslator.Translate(sql,false) : ex as ExplorerException;
                var delay = error is {Status:<500} ? 60 : Math.Min(60,1 << Math.Min(++failures,6));
                retry = DateTimeOffset.UtcNow.AddSeconds(delay);
                Status = new(lastPlan,(error?.Message ?? "Storage or source unavailable. Check free disk space and service logs.") +
                    $" Retrying in {delay}s.",started.ElapsedMilliseconds,true);
                logger.LogWarning("History collection failed ({Type}). Retrying in {Seconds}s.",ex.GetType().Name,delay);
            }
        }
    }
}
