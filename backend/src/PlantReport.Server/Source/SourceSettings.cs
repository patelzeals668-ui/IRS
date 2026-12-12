using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using PlantReport.Server.Data;
using PlantReport.Server.Explorer;

namespace PlantReport.Server.Source;

public enum SourceAuthMode { Windows, Sql }

public sealed record SourceSettings
{
    public string Server { get; init; } = "localhost";
    public SourceAuthMode AuthMode { get; init; } = SourceAuthMode.Windows;
    public string? UserName { get; init; }
    /// <summary>Only populated in memory; persisted encrypted.</summary>
    public string? Password { get; init; }
    public bool Encrypt { get; init; } = true;
    public bool TrustServerCertificate { get; init; } = true;
    public int CommandTimeoutSeconds { get; init; } = 60;

    public ExplorerConnection AsSiteSource() => new()
    {
        Id = ExplorerConnectionStore.SiteSourceId, Owner = "", Name = "Site SQL Server", Host = Server,
        AuthMode = AuthMode, UserName = UserName, Password = Password, Encrypt = Encrypt,
        TrustServerCertificate = TrustServerCertificate, CommandTimeoutSeconds = CommandTimeoutSeconds,
        CreatedUtc = DateTime.UtcNow,
    };
}

public sealed class SourceSettingsStore(AppDb db, ExplorerConnectionStore sources, IDataProtectionProvider dataProtection)
{
    private const string Key = "source.connection";
    private readonly IDataProtector _legacyProtector = dataProtection.CreateProtector("PlantReport.SourcePassword.v1");
    private readonly IDataProtector _protector = dataProtection.CreateProtector("PlantReport.ExplorerPassword.v1");

    public SourceSettings? Load()
    {
        var source = sources.Find("", ExplorerConnectionStore.SiteSourceId);
        return source is null ? null : new SourceSettings
        {
            Server = source.Host, AuthMode = source.AuthMode, UserName = source.UserName, Password = source.Password,
            Encrypt = source.Encrypt, TrustServerCertificate = source.TrustServerCertificate,
            CommandTimeoutSeconds = source.CommandTimeoutSeconds,
        };
    }

    public void Save(SourceSettings value)
    {
        using var conn = db.Open();
        using var tx = conn.BeginTransaction();
        Save(value, conn, tx);
        tx.Commit();
    }

    public void Migrate()
    {
        using var conn = db.Open();
        using var tx = conn.BeginTransaction();
        var json = conn.QuerySingleOrDefault<string>("SELECT Value FROM Settings WHERE Key = @Key", new { Key }, tx);
        if (json is null)
            return;
        var stored = JsonSerializer.Deserialize<StoredSettings>(json)!;
        Save(stored.Settings with
        {
            Password = stored.ProtectedPassword is { } encrypted ? _legacyProtector.Unprotect(encrypted) : null,
        }, conn, tx);
        conn.Execute("DELETE FROM Settings WHERE Key = @Key", new { Key }, tx);
        tx.Commit();
    }

    private void Save(SourceSettings value, Microsoft.Data.Sqlite.SqliteConnection conn, Microsoft.Data.Sqlite.SqliteTransaction tx)
    {
        var source = value.AsSiteSource();
        conn.Execute("""
            INSERT INTO ExplorerConnections (Id, Owner, Name, Host, AuthMode, UserName, ProtectedPassword, Encrypt, TrustServerCertificate, CreatedUtc)
            VALUES (@Id, @Owner, @Name, @Host, @AuthMode, @UserName, @Password, @Encrypt, @TrustServerCertificate, @CreatedUtc)
            ON CONFLICT(Id) DO UPDATE SET Host=excluded.Host, AuthMode=excluded.AuthMode, UserName=excluded.UserName,
                ProtectedPassword=excluded.ProtectedPassword, Encrypt=excluded.Encrypt, TrustServerCertificate=excluded.TrustServerCertificate;
            INSERT OR IGNORE INTO SharedSources VALUES (@Id);
            INSERT INTO SourceTimeouts VALUES (@Id, @CommandTimeoutSeconds)
                ON CONFLICT(SourceId) DO UPDATE SET Seconds=excluded.Seconds;
            """, new { source.Id, source.Owner, source.Name, source.Host, AuthMode = source.AuthMode.ToString(),
            source.UserName, Password = source.Password is { Length: > 0 } password ? _protector.Protect(password) : null,
            source.Encrypt, source.TrustServerCertificate, CreatedUtc = source.CreatedUtc.ToString("O"), source.CommandTimeoutSeconds }, tx);
    }
    private sealed record StoredSettings(SourceSettings Settings, string? ProtectedPassword);
}
