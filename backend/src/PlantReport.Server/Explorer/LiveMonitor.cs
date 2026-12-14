using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using PlantReport.Server.Reports;
using PlantReport.Server.Source;

namespace PlantReport.Server.Explorer;

public sealed record LiveRequest(string Database, string Schema, string Table, string Timestamp,
    string[] Values, int Seconds, Guid? After);
public sealed record LiveFrame(Guid Version, PreviewResult Snapshot, bool HasKey);
public sealed record LivePlan(string Sql, PreviewColumn[] Columns, bool HasKey)
{
    public static LivePlan Create(LiveRequest request, IReadOnlyList<ColumnEntry> catalog)
    {
        var time = catalog.FirstOrDefault(c => c.Name == request.Timestamp &&
            c.DataType is "datetime" or "datetime2" or "smalldatetime" or "datetimeoffset")
            ?? throw new ExplorerException(400, "Select a date and time column.");
        var fields = new List<ColumnEntry> { time };
        foreach (var name in request.Values.Distinct(StringComparer.Ordinal))
            fields.Add(catalog.FirstOrDefault(c => c.Name == name && c.Kind == "number")
                ?? throw new ExplorerException(400, "Select numeric readings from this table."));
        var keys = catalog.Where(c => c.IsPrimaryKey).ToList();
        var order = keys.Prepend(time).Distinct().Select(c => SqlIdentifier.Quote(c.Name) + " DESC");
        var columns = fields.Select(c => new PreviewColumn(c.Name, c.DisplayType, c.Kind)).ToArray();
        var sql = $"SELECT TOP (@take) {string.Join(", ", fields.Select(c => SqlIdentifier.Quote(c.Name)))} " +
            $"FROM {SqlIdentifier.Quote(request.Schema)}.{SqlIdentifier.Quote(request.Table)} " +
            $"WHERE {SqlIdentifier.Quote(time.Name)} IS NOT NULL ORDER BY {string.Join(", ", order)}";
        return new LivePlan(sql, columns, keys.Count > 0);
    }
}

// One shared, serialized polling cycle per source and selection. Long-poll requests
// recheck authorization on every frame. No timer or SQL work between subscribers.
public sealed class LiveMonitor(SchemaExplorer explorer, ISqlConnectionFactory connections, TimeProvider clock, ReportingScope? scope = null)
{
    private sealed class Feed
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public int Users;
        public DateTimeOffset IdleSince;
        public bool Retiring;
        public LivePlan? Plan;
        public LiveFrame? Last;
        public DateTimeOffset Next;
        public int Failures;
        public ExplorerException? Error;
    }

    private readonly Dictionary<(ExplorerConnection Source, string Selection), Feed> feeds = new();

    public async Task<LiveFrame> NextAsync(ExplorerConnection source, LiveRequest request, CancellationToken ct)
    {
        (scope ?? ReportingScope.Development).RequireObject(source.DataSource, request.Database, request.Schema, request.Table);
        if (request.Values is not { Length: > 0 and <= 24 } || request.Seconds is not (1 or 2 or 5 or 10 or 30 or 60)
            || request.Values.Append(request.Database).Append(request.Schema).Append(request.Table).Append(request.Timestamp)
                .Any(n => string.IsNullOrWhiteSpace(n) || n.Length > 128))
            throw new ExplorerException(400, "Choose a valid interval and between 1 and 24 numeric readings.");
        var key = (source with { LastUsedUtc = null }, JsonSerializer.Serialize(request with { After = null }));
        Feed feed;
        lock (feeds)
        {
            if (!feeds.TryGetValue(key, out feed!))
            {
                if (feeds.Count >= 32) throw new ExplorerException(429, "Monitor capacity reached.");
                feeds[key] = feed = new Feed();
            }
            if (feed.Users >= 64) throw new ExplorerException(429, "Viewer limit reached.");
            feed.Users++;
        }
        try
        {
            await feed.Gate.WaitAsync(ct);
            try
            {
                var now = clock.GetUtcNow();
                if (feed.Error is not null && now < feed.Next) throw feed.Error;
                if (feed.Last is { } last && request.After != last.Version && now < feed.Next) return last;
                if (now < feed.Next) await Task.Delay(feed.Next - now, clock, ct);
                feed.Next = clock.GetUtcNow().AddSeconds(request.Seconds);
                try
                {
                    feed.Plan ??= LivePlan.Create(request, await explorer.ListColumnsAsync(source, request.Database, request.Schema, request.Table, ct));
                    var result = await ReadAsync(source, request, feed.Plan, ct);
                    feed.Error = null;
                    feed.Failures = 0;
                    return feed.Last = new LiveFrame(Guid.NewGuid(), result, feed.Plan.HasKey);
                }
                catch (ExplorerException error)
                {
                    feed.Error = error;
                    feed.Plan = null;
                    feed.Next = clock.GetUtcNow().AddSeconds(error.Status < 500 ? 60 : Math.Min(60, 1 << Math.Min(6, ++feed.Failures)));
                    throw;
                }
            }
            finally { feed.Gate.Release(); }
        }
        finally
        {
            lock (feeds)
            {
                if (--feed.Users == 0)
                {
                    feed.IdleSince = clock.GetUtcNow();
                    if (!feed.Retiring)
                    {
                        feed.Retiring = true;
                        _ = RetireAsync(key, feed);
                    }
                }
            }
        }
    }

    private async Task RetireAsync((ExplorerConnection, string) key, Feed feed)
    {
        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(75), clock);
            lock (feeds)
            {
                if (feed.Users != 0)
                {
                    feed.Retiring = false;
                    return;
                }
                if (clock.GetUtcNow() - feed.IdleSince < TimeSpan.FromSeconds(75)) continue;
                feeds.Remove(key);
                return;
            }
        }
    }

    private async Task<PreviewResult> ReadAsync(ExplorerConnection source, LiveRequest request, LivePlan plan, CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        await using var conn = await connections.OpenAsync(source, request.Database, ct);
        await using var command = new SqlCommand(plan.Sql, conn) { CommandTimeout = 5 };
        command.Parameters.Add("@take", System.Data.SqlDbType.Int).Value = 100;
        var rows = new List<object?[]>();
        try
        {
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var row = new object?[reader.FieldCount];
                for (int i = 0; i < row.Length; i++) row[i] = ReportService.Normalize(reader.GetValue(i));
                rows.Add(row);
            }
        }
        catch (SqlException ex) { throw SqlErrorTranslator.Translate(ex, false); }
        return new PreviewResult(request.Database, request.Schema, request.Table, plan.Columns, rows, 100, null, rows.Count == 100, timer.ElapsedMilliseconds);
    }
}
