using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using PlantReport.Server.Auth;
using PlantReport.Server.Explorer;
using PlantReport.Server.Licensing;

namespace PlantReport.Server.History;

public record CollectorState(string? Id, string Message, long DurationMs, bool Failed);
public record LiveSnapshot(string ReadUtc, string? Payload);

// One serialized worker per approved source. A slow or disconnected source cannot
// block another source's polling loop. Archive transactions serialize SQLite writes.
public sealed class Collector(Archive archive, HistoryReader reader, ExplorerConnectionStore store, UserStore users,
    LicenseService license, ILogger<Collector> logger) : BackgroundService
{
    private sealed record Worker(CancellationTokenSource Stop, Task Task);
    private readonly ConcurrentDictionary<string, CollectorState> statuses = new();
    private readonly ConcurrentDictionary<string, LiveSnapshot> snapshots = new();
    public CollectorState? StatusFor(string id) => statuses.GetValueOrDefault(id);
    public LiveSnapshot? SnapshotFor(string id) => snapshots.GetValueOrDefault(id);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var workers = new Dictionary<string, Worker>();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            do
            {
                try
                {
                    var active = archive.List(true).ToDictionary(p => p.Id);
                    foreach (var (id, worker) in workers.ToArray())
                    {
                        if (!active.ContainsKey(id)) worker.Stop.Cancel();
                        if (!worker.Task.IsCompleted) continue;
                        await worker.Task;
                        worker.Stop.Dispose();
                        workers.Remove(id);
                        statuses.TryRemove(id, out _);
                        snapshots.TryRemove(id, out _);
                    }
                    foreach (var p in active.Values)
                    {
                        if (workers.ContainsKey(p.Id) || workers.Count >= Archive.MaxActive) continue;
                        var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        statuses[p.Id] = new(p.Id, "Starting", 0, false);
                        workers.Add(p.Id, new(stop, CollectAsync(p, stop.Token)));
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogWarning("History supervisor could not read configuration ({Type}). Retrying.", ex.GetType().Name);
                }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            foreach (var worker in workers.Values) worker.Stop.Cancel();
            await Task.WhenAll(workers.Values.Select(w => w.Task));
            foreach (var worker in workers.Values) worker.Stop.Dispose();
        }
    }

    private async Task CollectAsync(Profile p, CancellationToken ct)
    {
        var failures = 0;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            do
            {
                var started = Stopwatch.StartNew();
                try
                {
                    if (users.Find(p.Owner) is not { IsDisabled:false, Role:Roles.Admin } || license.GetStatus().ReadOnly)
                        throw new ExplorerException(403,"Collection paused. Check administrator access and licensing.");
                    var source = store.Get(p.Owner,p.Source.Connection);
                    if (source.DataSource != p.Host) throw new ExplorerException(409,"Source changed. Reconfigure the archive.");
                    var state = archive.State(p.Id);
                    // Read the current source independently from archive backfill.
                    var payload = await reader.ReadLatest(source,p,ct);
                    ct.ThrowIfCancellationRequested();
                    CaptureIntegrity.VerifyCheckpoint(p,state.LastId,payload);
                    snapshots[p.Id] = new(DateTimeOffset.UtcNow.ToString("O"),payload);
                    var batch = await reader.Read(source,p,state.LastId,ct);
                    ct.ThrowIfCancellationRequested();
                    var message = CaptureIntegrity.PollMessage(p,state,batch.Rows);
                    archive.Commit(p,state,batch.Rows,batch.Last,DateTimeOffset.UtcNow);
                    failures = 0;
                    statuses[p.Id] = new(p.Id, message,started.ElapsedMilliseconds,false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    var error = ex is SqlException sql ? SqlErrorTranslator.Translate(sql,false) : ex as ExplorerException;
                    var delay = error is {Status:<500} ? 60 : Math.Min(60,1 << Math.Min(++failures,6));
                    statuses[p.Id] = new(p.Id,(error?.Message ?? "Storage or source unavailable. Check free disk space and service logs.") +
                        $" Retrying in {delay}s.",started.ElapsedMilliseconds,true);
                    logger.LogWarning("History source {Profile} failed ({Type}). Retrying in {Seconds}s.",p.Id,ex.GetType().Name,delay);
                    await Task.Delay(TimeSpan.FromSeconds(delay), ct);
                }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}
