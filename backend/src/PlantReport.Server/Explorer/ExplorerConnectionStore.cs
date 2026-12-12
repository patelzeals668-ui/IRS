using Dapper;
using Microsoft.AspNetCore.DataProtection;
using PlantReport.Server.Data;
using PlantReport.Server.Source;

namespace PlantReport.Server.Explorer;

/// <summary>Per-user saved SQL Server connections. Passwords are encrypted at rest with Data Protection (AES-256).</summary>
public sealed class ExplorerConnectionStore(AppDb db, IDataProtectionProvider dataProtection, TimeProvider time)
{
    public const string SiteSourceId = "site-source";
    private const string Visible = "(Owner = @owner OR Id IN (SELECT SourceId FROM SharedSources))";
    private readonly IDataProtector _protector = dataProtection.CreateProtector("PlantReport.ExplorerPassword.v1");

    public IReadOnlyList<ExplorerConnection> List(string owner)
    {
        using var conn = db.Open();
        return conn.Query<Row>($"{SelectSql} WHERE {Visible} ORDER BY Id IS (SELECT SourceId FROM SourceDefaults WHERE Owner = @owner) DESC, Id = 'site-source' DESC, COALESCE(LastUsedUtc, CreatedUtc) DESC, Id", new { owner })
            .Select(r => ToModel(r, false)).ToList();
    }

    public ExplorerConnection? Find(string owner, string id)
    {
        using var conn = db.Open();
        var row = conn.QuerySingleOrDefault<Row>($"{SelectSql} WHERE {Visible} AND Id = @id", new { owner, id });
        return row is null ? null : ToModel(row, true);
    }

    public ExplorerConnection Get(string owner, string? id)
    {
        id ??= List(owner).FirstOrDefault()?.Id;
        if (id is null)
            throw new ExplorerException(409, "Add a SQL Server connection in Data Explorer or ask an administrator to share a source.");
        return Find(owner, id) ?? throw new ExplorerException(404, "This connection is unavailable.");
    }

    public bool SetShared(string owner, string id, bool shared)
    {
        using var conn = db.Open();
        using var tx = conn.BeginTransaction();
        if (conn.ExecuteScalar<long>("SELECT COUNT(*) FROM ExplorerConnections WHERE Id = @id AND Owner = @owner",
            new { id, owner }, tx) == 0)
            return false;
        conn.Execute(shared ? "INSERT OR IGNORE INTO SharedSources VALUES (@id)" : "DELETE FROM SharedSources WHERE SourceId = @id",
            new { id }, tx);
        if (!shared)
            conn.Execute("DELETE FROM SourceDefaults WHERE SourceId = @id AND Owner <> @owner", new { id, owner }, tx);
        tx.Commit();
        return true;
    }

    public bool SetDefault(string owner, string id)
    {
        using var conn = db.Open();
        return conn.Execute($"""
            INSERT INTO SourceDefaults (Owner, SourceId)
            SELECT @owner, Id FROM ExplorerConnections WHERE Id = @id AND {Visible}
            ON CONFLICT(Owner) DO UPDATE SET SourceId = excluded.SourceId
            """, new { owner, id }) > 0;
    }

    public bool Update(ExplorerConnection c)
    {
        using var conn = db.Open();
        return conn.Execute("""
            UPDATE ExplorerConnections SET Name = @Name, Host = @Host, Port = @Port, DatabaseName = @Database,
                AuthMode = @AuthMode, UserName = @UserName, ProtectedPassword = @ProtectedPassword,
                Encrypt = @Encrypt, TrustServerCertificate = @TrustServerCertificate, LastUsedUtc = @LastUsedUtc
            WHERE Id = @Id AND Owner = @Owner
            """, new
        {
            c.Id, c.Owner, c.Name, c.Host, c.Port, c.Database, AuthMode = c.AuthMode.ToString(), c.UserName,
            ProtectedPassword = c.Password is { Length: > 0 } password ? _protector.Protect(password) : null,
            c.Encrypt, c.TrustServerCertificate, LastUsedUtc = c.LastUsedUtc?.ToString("O"),
        }) > 0;
    }

    public ExplorerConnection Add(ExplorerConnection c)
    {
        using var conn = db.Open();
        conn.Execute("""
            INSERT INTO ExplorerConnections (Id, Owner, Name, Host, Port, DatabaseName, AuthMode, UserName, ProtectedPassword, Encrypt, TrustServerCertificate, CreatedUtc, LastUsedUtc)
            VALUES (@Id, @Owner, @Name, @Host, @Port, @Database, @AuthMode, @UserName, @ProtectedPassword, @Encrypt, @TrustServerCertificate, @CreatedUtc, @LastUsedUtc)
            """, new
        {
            c.Id, c.Owner, c.Name, c.Host, c.Port, c.Database, AuthMode = c.AuthMode.ToString(), c.UserName,
            ProtectedPassword = string.IsNullOrEmpty(c.Password) ? null : _protector.Protect(c.Password),
            c.Encrypt, c.TrustServerCertificate, CreatedUtc = c.CreatedUtc.ToString("O"), LastUsedUtc = c.LastUsedUtc?.ToString("O"),
        });
        return c;
    }

    public void Touch(string id)
    {
        using var conn = db.Open();
        conn.Execute("UPDATE ExplorerConnections SET LastUsedUtc = @now WHERE Id = @id", new { id, now = time.GetUtcNow().UtcDateTime.ToString("O") });
    }

    public bool Delete(string owner, string id)
    {
        using var conn = db.Open();
        return conn.Execute("DELETE FROM ExplorerConnections WHERE Owner = @owner AND Id = @id", new { owner, id }) > 0;
    }

    private const string SelectSql =
        "SELECT Id, Owner, Name, Host, Port, DatabaseName, AuthMode, UserName, ProtectedPassword, Encrypt, TrustServerCertificate, CreatedUtc, LastUsedUtc, COALESCE((SELECT Seconds FROM SourceTimeouts WHERE SourceId = Id), 30) AS CommandTimeoutSeconds, EXISTS(SELECT 1 FROM SharedSources WHERE SourceId = Id) AS Shared FROM ExplorerConnections";

    private ExplorerConnection ToModel(Row r, bool includePassword) => new()
    {
        Id = r.Id,
        Owner = r.Owner,
        Name = r.Name,
        Host = r.Host,
        Port = r.Port is { } p ? (int)p : null,
        Database = r.DatabaseName,
        AuthMode = Enum.Parse<SourceAuthMode>(r.AuthMode),
        UserName = r.UserName,
        Password = r.ProtectedPassword is { } pp ? (includePassword ? _protector.Unprotect(pp) : null) : null,
        HasPassword = r.ProtectedPassword is not null,
        Shared = r.Shared != 0,
        CommandTimeoutSeconds = (int)r.CommandTimeoutSeconds,
        Encrypt = r.Encrypt != 0,
        TrustServerCertificate = r.TrustServerCertificate != 0,
        CreatedUtc = DateTime.Parse(r.CreatedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind),
        LastUsedUtc = r.LastUsedUtc is { } lu ? DateTime.Parse(lu, null, System.Globalization.DateTimeStyles.RoundtripKind) : null,
    };

    private sealed class Row
    {
        public string Id { get; init; } = null!;
        public string Owner { get; init; } = null!;
        public string Name { get; init; } = null!;
        public string Host { get; init; } = null!;
        public long? Port { get; init; }
        public string? DatabaseName { get; init; }
        public string AuthMode { get; init; } = null!;
        public string? UserName { get; init; }
        public string? ProtectedPassword { get; init; }
        public long Encrypt { get; init; }
        public long TrustServerCertificate { get; init; }
        public string CreatedUtc { get; init; } = null!;
        public string? LastUsedUtc { get; init; }
        public long CommandTimeoutSeconds { get; init; }
        public long Shared { get; init; }
    }
}
