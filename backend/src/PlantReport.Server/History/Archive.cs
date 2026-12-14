using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using PlantReport.Server.Data;

namespace PlantReport.Server.History;

public record SourceSelection(string Connection, string Database, string Schema, string Table, string Timestamp);
public record Field(string Name, string Type, string Kind);
public record Profile(string Id, string Owner, string Host, SourceSelection Source, Field[] Fields, string? Cursor);
public record Progress(long? LastId, string Window, string? LastPoll, string? LastChange, long Epoch);
public record Sample(long Id, string Observed, string Payload);

// Keep history out of the account database. Never delete history on pause, restart or reconfiguration.
public sealed class Archive(AppPaths paths)
{
    private readonly string file = Path.Combine(paths.DataDir, "history.db");
    private readonly Lock gate = new();
    private bool ready;
    public const int MaxActive = 4;

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, DefaultTimeout = 5 }.ToString());
        try
        {
            db.Open();
            lock (gate)
            {
                if (!ready)
                {
                    db.Execute("""
                        PRAGMA journal_mode=WAL;
                        CREATE TABLE IF NOT EXISTS Profiles(
                          Id TEXT PRIMARY KEY, Definition TEXT NOT NULL, Active INTEGER NOT NULL DEFAULT 0,
                          LastId INTEGER, Window TEXT NOT NULL DEFAULT '[]', LastPoll TEXT, LastChange TEXT);
                        DROP INDEX IF EXISTS OneActive;
                        CREATE TABLE IF NOT EXISTS Samples(
                          Id INTEGER PRIMARY KEY, Profile TEXT NOT NULL, Observed TEXT NOT NULL, Payload TEXT NOT NULL);
                        CREATE INDEX IF NOT EXISTS SamplePage ON Samples(Profile,Id);
                        CREATE INDEX IF NOT EXISTS SampleObserved ON Samples(Profile,Observed,Id);
                        """);
                    if (!db.Query<string>("SELECT name FROM pragma_table_info('Profiles')").Contains("Epoch"))
                        db.Execute("ALTER TABLE Profiles ADD COLUMN Epoch INTEGER NOT NULL DEFAULT 0");
                    if (!db.Query<string>("SELECT name FROM pragma_table_info('Samples')").Contains("MachineTicks"))
                        db.Execute("ALTER TABLE Samples ADD COLUMN MachineTicks INTEGER");
                    db.Execute("""
                        CREATE INDEX IF NOT EXISTS SampleMachine ON Samples(Profile,MachineTicks,Id);
                        CREATE INDEX IF NOT EXISTS SamplePendingMachine ON Samples(Profile,Id) WHERE MachineTicks IS NULL;
                        """);
                    ready = true;
                }
            }
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    public List<Profile> List(bool activeOnly = false)
    {
        using var db = Open();
        return db.Query<string>("SELECT Definition FROM Profiles WHERE @all=1 OR Active=1 ORDER BY rowid DESC",
            new { all = !activeOnly }).Select(s => JsonSerializer.Deserialize<Profile>(s)!).ToList();
    }

    public void SetActive(Profile? profile)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (profile is null)
            db.Execute("UPDATE Profiles SET Active=0, Epoch=Epoch+1 WHERE Active=1", transaction:tx);
        else
        {
            if (db.QuerySingle<int>("SELECT COUNT(*) FROM Profiles WHERE Id=@Id AND Active=1", new { profile.Id }, tx) == 0)
            {
                if (db.QuerySingle<int>("SELECT COUNT(*) FROM Profiles WHERE Active=1", transaction:tx) >= MaxActive)
                    throw new PlantReport.Server.Explorer.ExplorerException(409, $"At most {MaxActive} sources can record simultaneously. Pause an existing source first.");
                db.Execute("""
                    INSERT INTO Profiles(Id, Definition, Active) VALUES(@Id,@definition,1)
                    ON CONFLICT(Id) DO UPDATE SET Active=1, Epoch=Profiles.Epoch+1
                    """, new { profile.Id, definition = JsonSerializer.Serialize(profile) }, tx);
            }
        }
        tx.Commit();
    }

    public void Pause(string id)
    {
        using var db = Open();
        db.Execute("UPDATE Profiles SET Active=0, Epoch=Epoch+1 WHERE Id=@id AND Active=1", new { id });
    }

    public Progress State(string id)
    {
        using var db = Open();
        return db.QuerySingle<Progress>("SELECT LastId, Window, LastPoll, LastChange, Epoch FROM Profiles WHERE Id=@id", new { id });
    }

    public List<Sample> Page(string id, long? before)
    {
        using var db = Open();
        return db.Query<Sample>("SELECT Id,Observed,Payload FROM Samples WHERE Profile=@id AND Id<@limit ORDER BY Id DESC LIMIT 120",
            new { id, limit = before ?? long.MaxValue }).ToList();
    }

    // Range is the local collector's UTC observation time, not inferred PLC timezone.
    // Refuse oversized exports instead of silently discarding data.
    public List<Sample> ExportRange(string id, DateTimeOffset from, DateTimeOffset to, int limit, bool preview = false)
    {
        using var db = Open();
        var rows = new List<Sample>();
        long bytes = 0;
        foreach (var row in db.Query<Sample>("""
            SELECT Id,Observed,Payload FROM Samples
            WHERE Profile=@id AND Observed>=@start AND Observed<@end
            ORDER BY Observed,Id LIMIT @take
            """, new { id, start=from.ToUniversalTime().ToString("O"), end=to.ToUniversalTime().ToString("O"), take=preview?limit:limit+1 }, buffered:false))
        {
            bytes += System.Text.Encoding.UTF8.GetByteCount(row.Payload);
            if (rows.Count >= limit || bytes > 16*1024*1024)
                throw new PlantReport.Server.Explorer.ExplorerException(400,"Too many archived records for one export. Select a shorter period.");
            rows.Add(row);
        }
        return rows;
    }

    private void IndexLegacyMachineTimes(Profile profile, CancellationToken cancellationToken)
    {
        var column = MachineClock.Column(profile);
        for (var batch = 0; batch < 20; batch++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var db = Open();
            var indexed = new List<(long Id,long Ticks)>();
            long bytes = 0;
            foreach (var row in db.Query<Sample>("""
                SELECT Id,Observed,Payload FROM Samples
                WHERE Profile=@id AND MachineTicks IS NULL ORDER BY Id LIMIT 500
                """, new { id = profile.Id },buffered:false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                indexed.Add((row.Id,MachineClock.IndexPayload(row.Payload,column)));
                bytes += System.Text.Encoding.UTF8.GetByteCount(row.Payload);
                if (bytes >= 16*1024*1024) break;
            }
            if (indexed.Count == 0) return;
            using var tx = db.BeginTransaction();
            db.Execute("UPDATE Samples SET MachineTicks=@Ticks WHERE Id=@Id AND MachineTicks IS NULL", indexed.Select(r=>new { r.Id,r.Ticks }), tx);
            tx.Commit();
        }
        using var check = Open();
        if (check.ExecuteScalar<int>("SELECT EXISTS(SELECT 1 FROM Samples WHERE Profile=@id AND MachineTicks IS NULL)",
                new { id = profile.Id }) != 0)
            throw new PlantReport.Server.Explorer.ExplorerException(409,
                "Older machine timestamps are still being indexed (up to 10,000 per request). Try Preview again, or use Archived time for now. No partial Machine time report was returned.");
    }

    public (List<Sample> Rows,long Invalid) ExportMachineRange(Profile profile, DateTime from,
        DateTime to, int limit, bool preview, CancellationToken cancellationToken = default)
    {
        IndexLegacyMachineTimes(profile, cancellationToken);
        using var db = Open();
        var rows = new List<Sample>();
        long bytes = 0;
        foreach (var row in db.Query<Sample>("""
            SELECT Id,Observed,Payload FROM Samples
            WHERE Profile=@id AND MachineTicks>=@start AND MachineTicks<@end
            ORDER BY MachineTicks,Id LIMIT @take
            """, new { id = profile.Id, start = from.Ticks, end = to.Ticks, take = preview ? limit : limit+1 }, buffered:false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            bytes += System.Text.Encoding.UTF8.GetByteCount(row.Payload);
            if (rows.Count >= limit || bytes > 16*1024*1024)
                throw new PlantReport.Server.Explorer.ExplorerException(400,"Too many archived records for one export. Select a shorter period.");
            rows.Add(row);
        }
        var invalid = db.ExecuteScalar<long>("SELECT COUNT(*) FROM Samples WHERE Profile=@id AND MachineTicks=-1", new { id = profile.Id });
        return (rows, invalid);
    }

    // Without an ordered identity, compare multisets, preserving multiple identical rows in the same window.
    public static IEnumerable<string> NewRows(IEnumerable<string> previous, IEnumerable<string> current)
    {
        var counts = previous.CountBy(s => s).ToDictionary();
        foreach (var row in current)
        {
            if (counts.GetValueOrDefault(row) > 0) counts[row]--;
            else yield return row;
        }
    }

    public void Commit(Profile p, Progress previous, List<string> rows, long? cursor, DateTimeOffset now)
    {
        var time = now.ToUniversalTime().ToString("O");
        var added = p.Cursor == null ? NewRows(JsonSerializer.Deserialize<string[]>(previous.Window)!, rows).ToList() : rows;
        using var db = Open();
        using var tx = db.BeginTransaction();
        var updated = db.Execute("""
            UPDATE Profiles SET LastId=@cursor, Window=@window, LastPoll=@time,
                LastChange=CASE WHEN @changed THEN @time ELSE LastChange END
            WHERE Id=@Id AND Active=1 AND Epoch=@epoch AND LastPoll IS @prior
            """, new { p.Id, cursor, window = p.Cursor == null ? JsonSerializer.Serialize(rows) : "[]", time,
                changed = added.Count > 0, prior = previous.LastPoll, epoch = previous.Epoch }, tx);
        if (updated != 1) return;
        var machineColumn = MachineClock.Column(p);
        foreach (var payload in added)
            db.Execute("INSERT INTO Samples(Profile,Observed,Payload,MachineTicks) VALUES(@Id,@time,@payload,@ticks)",
                new { p.Id, time, payload, ticks = MachineClock.IndexPayload(payload, machineColumn) }, tx);
        tx.Commit();
    }
}
