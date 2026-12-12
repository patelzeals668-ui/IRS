using PlantReport.Server.Source;

namespace PlantReport.Server.Explorer;

public sealed record ExplorerConnection
{
    public required string Id { get; init; }
    public required string Owner { get; init; }
    public required string Name { get; init; }
    public required string Host { get; init; }
    public int? Port { get; init; }
    public string? Database { get; init; }
    public SourceAuthMode AuthMode { get; init; }
    public string? UserName { get; init; }
    /// <summary>Decrypted in memory only; persisted encrypted and never serialized to clients.</summary>
    public string? Password { get; init; }
    public bool HasPassword { get; init; }
    public bool Shared { get; init; }
    public bool Encrypt { get; init; } = true;
    public bool TrustServerCertificate { get; init; } = true;
    public DateTime CreatedUtc { get; init; }
    public DateTime? LastUsedUtc { get; init; }
    public int CommandTimeoutSeconds { get; init; } = 30;

    public string DataSource => Port is { } p ? $"{Host},{p}" : Host;
}

/// <summary>Connection as exposed to the browser. Contains no secret.</summary>
public sealed record ExplorerConnectionDto(string Id, string Name, string Host, int? Port, string? Database, SourceAuthMode AuthMode,
    string? UserName, bool HasPassword, bool Encrypt, bool TrustServerCertificate, DateTime CreatedUtc, DateTime? LastUsedUtc, bool Owned, bool Shared)
{
    public static ExplorerConnectionDto From(ExplorerConnection c) => From(c, c.Owner);

    public static ExplorerConnectionDto From(ExplorerConnection c, string owner)
    {
        var owned = c.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase);
        var name = !owned && c.Name == $"{c.UserName}@{c.DataSource}" ? c.DataSource : c.Name;
        return new(c.Id, name, c.Host, c.Port, c.Database, c.AuthMode,
            owned ? c.UserName : null, owned && (c.HasPassword || !string.IsNullOrEmpty(c.Password)),
            c.Encrypt, c.TrustServerCertificate, c.CreatedUtc, c.LastUsedUtc, owned, c.Shared);
    }
}

public sealed record ExplorerConnectRequest(
    string Host,
    int? Port,
    string? Database,
    SourceAuthMode AuthMode,
    string? UserName,
    /// <summary>RSA-OAEP(SHA-256) ciphertext of <c>{"n":nonce,"p":password}</c>, base64. The plaintext password is never accepted.</summary>
    string? EncryptedPassword,
    string? KeyId,
    bool Encrypt = true,
    bool TrustServerCertificate = true,
    string? Name = null);

public sealed record ServerInfo(string ServerVersion, string ProductLevel, string Edition, string LoginName, IReadOnlyList<string> WritePermissions);

public sealed record ExplorerConnectResult(ExplorerConnectionDto Connection, ServerInfo Server);

public sealed record DatabaseEntry(string Name, bool IsSystem, bool Accessible, string State, DateTime CreatedUtc);

public sealed record TableEntry(string Schema, string Name, string Type, long? RowCount, int ColumnCount);

public sealed record ColumnEntry(string Name, int Ordinal, string DataType, string DisplayType, bool IsNullable, bool IsPrimaryKey,
    int? MaxLength, int? Precision, int? Scale, string Kind);

public sealed record ExplorerFilter(string Column, string Contains);

public sealed record DataSelection(string Database, string Schema, string Table, IReadOnlyList<string> Columns, ExplorerFilter? Filter = null);

public sealed record ExplorerExportRequest(string Database, string Schema, string Table, IReadOnlyList<string> Columns, string Format,
    ExplorerFilter? Filter = null);

public sealed record PreviewColumn(string Name, string DataType, string Kind);

public sealed record PreviewResult(string Database, string Schema, string Table, IReadOnlyList<PreviewColumn> Columns,
    IReadOnlyList<object?[]> Rows, int Limit, long? TotalRows, bool Truncated, long ElapsedMs);

/// <summary>A user-facing failure of the Data Explorer, mapped to an HTTP status by the exception handler.</summary>
public sealed class ExplorerException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}
