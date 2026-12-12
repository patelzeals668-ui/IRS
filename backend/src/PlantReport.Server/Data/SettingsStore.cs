using Dapper;

namespace PlantReport.Server.Data;

public sealed class SettingsStore(AppDb db)
{
    public string? Get(string key)
    {
        using var conn = db.Open();
        return conn.QuerySingleOrDefault<string>("SELECT Value FROM Settings WHERE Key = @key", new { key });
    }

    public void Set(string key, string value)
    {
        using var conn = db.Open();
        conn.Execute("INSERT INTO Settings (Key, Value) VALUES (@key, @value) ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value",
            new { key, value });
    }

    /// <summary>Sets the value only if the key does not exist yet; returns the stored value.</summary>
    public string GetOrAdd(string key, string value)
    {
        using var conn = db.Open();
        conn.Execute("INSERT OR IGNORE INTO Settings (Key, Value) VALUES (@key, @value)", new { key, value });
        return conn.QuerySingle<string>("SELECT Value FROM Settings WHERE Key = @key", new { key });
    }
}
