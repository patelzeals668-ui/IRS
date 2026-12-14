using PlantReport.Server.Explorer;
using Dapper;
using Microsoft.Data.SqlClient;

namespace PlantReport.Server.Source;

public sealed record ColumnInfo(string Name, string DataType, bool IsNullable, int Ordinal)
{
    public int KeyOrdinal { get; init; }
    private static readonly HashSet<string> DateTypes = new(StringComparer.OrdinalIgnoreCase)
        { "datetime", "datetime2", "smalldatetime", "datetimeoffset", "date" };
    private static readonly HashSet<string> TextTypes = new(StringComparer.OrdinalIgnoreCase)
        { "nvarchar", "varchar", "nchar", "char", "ntext", "text" };
    private static readonly HashSet<string> NumericTypes = new(StringComparer.OrdinalIgnoreCase)
        { "int", "bigint", "smallint", "tinyint", "decimal", "numeric", "float", "real", "money", "smallmoney" };

    public bool IsDateTime => DateTypes.Contains(DataType);
    public bool IsText => TextTypes.Contains(DataType);
    public bool IsNumeric => NumericTypes.Contains(DataType);
}

public sealed record TableInfo(string Schema, string Name, long RowCount, IReadOnlyList<ColumnInfo> Columns)
{
    public string FullName => $"{Schema}.{Name}";
}

public sealed record DatabaseInfo(string Name, bool LooksLikeBdc, IReadOnlyList<string> Tables);

public sealed record ConnectionTestResult(bool Success, string Message, string? ServerVersion, string? LoginName, IReadOnlyList<string> WritePermissions);

/// <summary>Read-only discovery of databases, tables and columns on the source SQL Server.</summary>
public sealed class SourceCatalog(ISqlConnectionFactory connections, ReportingScope? reporting = null)
{
    private readonly ReportingScope scope = reporting ?? ReportingScope.Development;
    private static readonly string[] BdcMarkerTables = ["AuditLog", "AlarmServer"];

    public async Task<ConnectionTestResult> TestAsync(SourceSettings settings, CancellationToken ct)
    {
        try
        {
            await using var conn = await connections.OpenAsync(settings.AsSiteSource(), null, ct);
            var info = await conn.QuerySingleAsync<(string Version, string Login)>(new CommandDefinition(
                "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)), SUSER_SNAME()", cancellationToken: ct));
            var serverPerms = (await conn.QueryAsync<string>(new CommandDefinition(
                "SELECT permission_name FROM fn_my_permissions(NULL, 'SERVER') WHERE permission_name IN ('CONTROL SERVER','ALTER ANY DATABASE','CREATE ANY DATABASE')", cancellationToken: ct))).ToList();
            return new ConnectionTestResult(true, "Connected.", info.Version, info.Login, serverPerms);
        }
        catch (ExplorerException ex)
        {
            return new ConnectionTestResult(false, ex.Message, null, null, []);
        }
        catch (SqlException ex)
        {
            return new ConnectionTestResult(false, SqlErrorTranslator.Translate(ex, false).Message, null, null, []);
        }
    }

    public async Task<IReadOnlyList<DatabaseInfo>> ListDatabasesAsync(ExplorerConnection source, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(source, null, ct);
        var names = (await conn.QueryAsync<string>(new CommandDefinition(
            "SELECT name FROM sys.databases WHERE database_id > 4 AND state = 0 AND HAS_DBACCESS(name) = 1 ORDER BY name", cancellationToken: ct))).ToList();

        var result = new List<DatabaseInfo>();
        foreach (var name in names.Where(n => scope.AllowsDatabase(source.DataSource, n)))
        {
            try
            {
                var db = SqlIdentifier.Quote(name);
                var tables = (await conn.QueryAsync<(string Schema, string Name)>(new CommandDefinition(
                    $"SELECT s.name, t.name FROM {db}.sys.objects t JOIN {db}.sys.schemas s ON s.schema_id = t.schema_id WHERE t.is_ms_shipped = 0 AND t.type IN ('U','V') ORDER BY t.name",
                    commandTimeout: source.CommandTimeoutSeconds, cancellationToken: ct)))
                    .Where(t => scope.AllowsObject(source.DataSource, name, t.Schema, t.Name))
                    .Select(t => t.Name).Distinct(StringComparer.Ordinal).ToList();
                var looksLikeBdc = tables.Any(t => BdcMarkerTables.Contains(t, StringComparer.OrdinalIgnoreCase));
                result.Add(new DatabaseInfo(name, looksLikeBdc, tables));
            }
            catch (SqlException ex) when (ex.Number is 229 or 916 or 4060)
            {
                // No permission on this database; skip it.
            }
        }
        return result;
    }

    public async Task<IReadOnlyList<TableInfo>> ListTablesAsync(ExplorerConnection source, string database, CancellationToken ct)
    {
        scope.RequireDatabase(source.DataSource, database);
        await EnsureDatabaseExistsAsync(source, database, ct);
        await using var conn = await connections.OpenAsync(source, database, ct);
        var rows = await conn.QueryAsync<(string Schema, string Table, string Column, string Type, bool Nullable, int Ordinal, long Rows, int KeyOrdinal)>(new CommandDefinition("""
            SELECT s.name, t.name, c.name, ty.name, c.is_nullable, c.column_id,
                   (SELECT COALESCE(SUM(p.rows), 0) FROM sys.partitions p WHERE p.object_id = t.object_id AND p.index_id IN (0, 1)),
                   COALESCE(pk.key_ordinal, 0)
            FROM sys.objects t
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            JOIN sys.columns c ON c.object_id = t.object_id
            JOIN sys.types ty ON ty.user_type_id = c.user_type_id
            LEFT JOIN sys.indexes i ON i.object_id = t.object_id AND i.is_primary_key = 1
            LEFT JOIN sys.index_columns pk ON pk.object_id = i.object_id AND pk.index_id = i.index_id AND pk.column_id = c.column_id
            WHERE t.is_ms_shipped = 0 AND t.type IN ('U','V')
            ORDER BY s.name, t.name, c.column_id
            """, commandTimeout: source.CommandTimeoutSeconds, cancellationToken: ct));

        return rows
            .Where(r => scope.AllowsObject(source.DataSource, database, r.Schema, r.Table))
            .GroupBy(r => (r.Schema, r.Table))
            .Select(g => new TableInfo(g.Key.Schema, g.Key.Table, g.First().Rows,
                g.Select(r => new ColumnInfo(r.Column, r.Type, r.Nullable, r.Ordinal) { KeyOrdinal = r.KeyOrdinal }).ToList()))
            .ToList();
    }

    public async Task<TableInfo> GetTableAsync(ExplorerConnection source, string database, string table, CancellationToken ct)
    {
        var parts = table.Split('.', 2);
        if (parts.Length == 2)
            scope.RequireObject(source.DataSource, database, parts[0], parts[1]);
        var tables = await ListTablesAsync(source, database, ct);
        var comparison = scope.Enforced ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var match = parts.Length == 2
            ? tables.FirstOrDefault(t => t.Schema.Equals(parts[0], comparison) && t.Name.Equals(parts[1], comparison))
            : tables.FirstOrDefault(t => t.Name.Equals(table, comparison));
        return match ?? throw new SourceObjectNotFoundException($"Table '{table}' was not found in database '{database}'.");
    }

    private async Task EnsureDatabaseExistsAsync(ExplorerConnection source, string database, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(source, null, ct);
        var exists = await conn.QuerySingleAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM sys.databases WHERE name = @database AND HAS_DBACCESS(name) = 1", new { database }, cancellationToken: ct));
        if (exists == 0)
            throw new SourceObjectNotFoundException($"Database '{database}' was not found or is not accessible.");
    }
}

public sealed class SourceObjectNotFoundException(string message) : Exception(message);
