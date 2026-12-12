using Microsoft.Extensions.Configuration;
using PlantReport.Server.Data;

namespace PlantReport.Tests;

public sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan by) => Now += by;
}

public sealed class TempAppData : IDisposable
{
    public TempAppData(Dictionary<string, string?>? extra = null)
    {
        Dir = Path.Combine(Path.GetTempPath(), "plantreport-tests", Guid.NewGuid().ToString("N"));
        var values = new Dictionary<string, string?> { ["PlantReport:DataDir"] = Dir };
        foreach (var kv in extra ?? []) values[kv.Key] = kv.Value;
        Config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        Paths = new AppPaths(Config);
        Db = new AppDb(Paths);
        Db.Initialize();
        Settings = new SettingsStore(Db);
    }

    public string Dir { get; }
    public IConfiguration Config { get; }
    public AppPaths Paths { get; }
    public AppDb Db { get; }
    public SettingsStore Settings { get; }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Dir, recursive: true); } catch (IOException) { }
    }
}
