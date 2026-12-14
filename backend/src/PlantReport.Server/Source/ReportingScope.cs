using PlantReport.Server.Explorer;

namespace PlantReport.Server.Source;

/// <summary>Deployment-owned allowlist. Not writable from the application UI.
/// All non-Development environments are fail-closed, including empty configuration.</summary>
public sealed class ReportingScope
{
    public sealed record Entry(string Server, string Database, string Schema, string Table);

    private static readonly HashSet<string> SystemDatabases = new(StringComparer.OrdinalIgnoreCase)
        { "master", "model", "msdb", "tempdb", "distribution", "resource" };
    private static readonly HashSet<string> SecretTables = new(StringComparer.OrdinalIgnoreCase)
        { "Users", "PasswordResetTokens", "AspNetUsers", "AspNetRoles", "AspNetUserRoles",
          "AspNetUserClaims", "AspNetUserLogins", "AspNetUserTokens", "AspNetRoleClaims" };
    private readonly Entry[] entries;

    public ReportingScope(bool enforced, IEnumerable<Entry> entries)
    {
        Enforced = enforced;
        this.entries = entries.Where(e => Valid(e.Server) && Valid(e.Database) && Valid(e.Schema) && Valid(e.Table) &&
            !SystemDatabases.Contains(e.Database) && !SecretTables.Contains(e.Table) &&
            !e.Schema.Equals("sys", StringComparison.OrdinalIgnoreCase) &&
            !e.Schema.Equals("INFORMATION_SCHEMA", StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    public bool Enforced { get; }
    public static ReportingScope Development { get; } = new(false, []);

    public static ReportingScope FromConfiguration(IConfiguration configuration, bool development) => new(!development,
        configuration.GetSection("PlantReport:ApprovedReportingSources").GetChildren()
            .Select(c => new Entry(c["Server"] ?? "", c["Database"] ?? "", c["Schema"] ?? "", c["Table"] ?? "")));

    private static bool Valid(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256 && !value.Any(char.IsControl);
    private static bool SameServer(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public bool AllowsConnection(ExplorerConnection source) => !Enforced ||
        entries.Any(e => SameServer(e.Server, source.DataSource) && (source.Database is null || e.Database == source.Database));

    public bool AllowsDatabase(string server, string database) => !Enforced ||
        entries.Any(e => SameServer(e.Server, server) && e.Database == database);

    public bool AllowsObject(string server, string database, string schema, string table) => !Enforced ||
        entries.Any(e => SameServer(e.Server, server) && e.Database == database && e.Schema == schema && e.Table == table);

    public void RequireDatabase(string server, string database)
    {
        if (!AllowsDatabase(server, database))
            throw new ExplorerException(404, "This database is not available for reporting.");
    }

    public void RequireObject(string server, string database, string schema, string table)
    {
        if (!AllowsObject(server, database, schema, table))
            throw new ExplorerException(404, "This table is not available for reporting.");
    }

    public string? InitialDatabase(ExplorerConnection source, string? requested)
    {
        if (!Enforced)
            return requested;
        var database = requested ?? source.Database ?? entries.FirstOrDefault(e => SameServer(e.Server, source.DataSource))?.Database;
        if (database is null)
            throw new ExplorerException(404, "No reporting database has been approved for this server.");
        RequireDatabase(source.DataSource, database);
        return database;
    }
}
