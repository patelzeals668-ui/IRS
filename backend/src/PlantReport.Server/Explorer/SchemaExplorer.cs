using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Dapper;
using Microsoft.Data.SqlClient;
using PlantReport.Server.Reports;
using PlantReport.Server.Source;

namespace PlantReport.Server.Explorer;

/// <summary>
/// Read-only schema discovery and data extraction for user-supplied SQL Server connections.
/// Only SELECT statements built from catalog-validated identifiers are executed, with ApplicationIntent=ReadOnly,
/// inside a transaction that is always rolled back.
/// </summary>
public sealed class SchemaExplorer(ISqlConnectionFactory connections, ReportingScope? reporting = null)
{
    private readonly ReportingScope scope = reporting ?? ReportingScope.Development;
    public const int PreviewRows = 100;
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private const int CommandTimeoutSeconds = 30;
    private const int MaxPreviewTextLength = 2000;

    private static readonly HashSet<string> DateTypes = new(StringComparer.OrdinalIgnoreCase)
        { "datetime", "datetime2", "smalldatetime", "datetimeoffset", "date", "time" };
    private static readonly HashSet<string> NumericTypes = new(StringComparer.OrdinalIgnoreCase)
        { "int", "bigint", "smallint", "tinyint", "decimal", "numeric", "float", "real", "money", "smallmoney" };
    private static readonly HashSet<string> BinaryTypes = new(StringComparer.OrdinalIgnoreCase)
        { "binary", "varbinary", "image", "timestamp", "rowversion" };
    private static readonly HashSet<string> SizedTypes = new(StringComparer.OrdinalIgnoreCase)
        { "char", "varchar", "nchar", "nvarchar", "binary", "varbinary" };

    public static string BuildConnectionString(ExplorerConnection c, string? database = null) =>
        SqlConnectionFactory.Build(c, database);

    public async Task<ServerInfo> TestAsync(ExplorerConnection c, CancellationToken ct)
    {
        await using var conn = await OpenAsync(c, ct);
        return await Guard(async () =>
        {
            var info = await conn.QuerySingleAsync<(string Version, string Level, string Edition, string Login)>(Cmd("""
                SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)), CAST(SERVERPROPERTY('ProductLevel') AS nvarchar(128)),
                       CAST(SERVERPROPERTY('Edition') AS nvarchar(128)), SUSER_SNAME()
                """, ct: ct));
            var perms = (await conn.QueryAsync<string>(Cmd("""
                SELECT permission_name FROM fn_my_permissions(NULL, 'SERVER')
                WHERE permission_name IN ('CONTROL SERVER', 'ALTER ANY DATABASE', 'CREATE ANY DATABASE')
                UNION
                SELECT permission_name FROM fn_my_permissions(NULL, 'DATABASE')
                WHERE permission_name IN ('INSERT', 'UPDATE', 'DELETE', 'ALTER', 'CONTROL')
                """, ct: ct))).Order().ToList();
            return new ServerInfo(info.Version, info.Level, info.Edition, info.Login, perms);
        });
    }

    public async Task<IReadOnlyList<DatabaseEntry>> ListDatabasesAsync(ExplorerConnection c, CancellationToken ct)
    {
        await using var conn = await OpenAsync(c, ct);
        return await Guard(async () => (await QueryDatabasesAsync(conn, ct))
            .Where(d => scope.AllowsDatabase(c.DataSource, d.Name)).ToList());
    }

    public async Task<IReadOnlyList<TableEntry>> ListTablesAsync(ExplorerConnection c, string database, CancellationToken ct)
    {
        scope.RequireDatabase(c.DataSource, database);
        await using var conn = await OpenAsync(c, ct);
        return await Guard(async () =>
        {
            var db = await UseDatabaseAsync(conn, c.DataSource, database, ct);
            var tables = await conn.GetSchemaAsync("Tables", [db, null, null, null], ct);

            var rowCounts = (await conn.QueryAsync<(string Schema, string Name, long Rows)>(Cmd("""
                SELECT s.name, o.name, SUM(p.rows)
                FROM sys.objects o
                JOIN sys.schemas s ON s.schema_id = o.schema_id
                JOIN sys.partitions p ON p.object_id = o.object_id AND p.index_id IN (0, 1)
                WHERE o.type = 'U'
                GROUP BY s.name, o.name
                """, ct: ct))).ToDictionary(r => (r.Schema, r.Name), r => r.Rows);
            var columnCounts = (await conn.QueryAsync<(string Schema, string Name, int Count)>(Cmd(
                "SELECT TABLE_SCHEMA, TABLE_NAME, COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS GROUP BY TABLE_SCHEMA, TABLE_NAME", ct: ct)))
                .ToDictionary(r => (r.Schema, r.Name), r => r.Count);

            return tables.Rows.Cast<DataRow>()
                .Select(r =>
                {
                    var key = ((string)r["TABLE_SCHEMA"], (string)r["TABLE_NAME"]);
                    var type = (string)r["TABLE_TYPE"] == "VIEW" ? "View" : "Table";
                    return new TableEntry(key.Item1, key.Item2, type,
                        rowCounts.TryGetValue(key, out var rows) ? rows : null,
                        columnCounts.GetValueOrDefault(key));
                })
                .Where(t => scope.AllowsObject(c.DataSource, db, t.Schema, t.Name))
                .OrderBy(t => t.Schema, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        });
    }

    public async Task<IReadOnlyList<ColumnEntry>> ListColumnsAsync(ExplorerConnection c, string database, string schema, string table, CancellationToken ct)
    {
        scope.RequireObject(c.DataSource, database, schema, table);
        await using var conn = await OpenAsync(c, ct);
        return await Guard(async () =>
        {
            var db = await UseDatabaseAsync(conn, c.DataSource, database, ct);
            return await ReadColumnsAsync(conn, db, schema, table, ct);
        });
    }

    /// <summary>Fetches at most <paramref name="limit"/> rows of the selected columns.</summary>
    public async Task<PreviewResult> FetchAsync(ExplorerConnection c, DataSelection selection, int limit, bool exactCount, CancellationToken ct)
    {
        scope.RequireObject(c.DataSource, selection.Database, selection.Schema, selection.Table);
        if (selection.Columns is not { Count: > 0 })
            throw new ExplorerException(400, "Select at least one column.");
        var sw = Stopwatch.StartNew();
        await using var conn = await OpenAsync(c, ct);
        return await Guard(async () =>
        {
            var db = await UseDatabaseAsync(conn, c.DataSource, selection.Database, ct);
            var catalog = await ReadColumnsAsync(conn, db, selection.Schema, selection.Table, ct);
            var byName = catalog.ToDictionary(x => x.Name, StringComparer.Ordinal);
            var selected = selection.Columns.Distinct(StringComparer.Ordinal)
                .Select(n => byName.TryGetValue(n, out var col) ? col
                    : throw new ExplorerException(400, $"Column '{n}' does not exist in {selection.Schema}.{selection.Table}."))
                .ToList();

            var from = $"{SqlIdentifier.Quote(selection.Schema)}.{SqlIdentifier.Quote(selection.Table)}";
            var keys = catalog.Where(x => x.IsPrimaryKey).Select(x => SqlIdentifier.Quote(x.Name)).ToList();
            var orderBy = keys.Count > 0 ? " ORDER BY " + string.Join(", ", keys) : "";
            var selectList = string.Join(", ", selected.Select(x => SqlIdentifier.Quote(x.Name)));
            var where = "";
            string? filterValue = null;
            if (selection.Filter is { } filter)
            {
                if (string.IsNullOrWhiteSpace(filter.Column) || string.IsNullOrWhiteSpace(filter.Contains) || filter.Contains.Length > 500 ||
                    !byName.TryGetValue(filter.Column, out var column) ||
                    column.DataType is not ("char" or "nchar" or "varchar" or "nvarchar" or "text" or "ntext"))
                    throw new ExplorerException(400, "Choose a text column and enter between 1 and 500 characters to filter.");
                where = $" WHERE {SqlIdentifier.Quote(column.Name)} LIKE @filterValue ESCAPE '\\'";
                filterValue = "%" + ReportService.EscapeLike(filter.Contains) + "%";
            }
            var parameters = new { limit = limit + 1, objectName = from, filterValue };

            await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            long? total = exactCount || filterValue is not null
                ? await conn.ExecuteScalarAsync<long>(Cmd($"SELECT COUNT_BIG(*) FROM {from}{where}", parameters, tx, ct))
                : await conn.ExecuteScalarAsync<long?>(Cmd(
                    "SELECT SUM(p.rows) FROM sys.partitions p WHERE p.object_id = OBJECT_ID(@objectName) AND p.index_id IN (0, 1)", parameters, tx, ct));

            var rows = new List<object?[]>();
            await using (var reader = await conn.ExecuteReaderAsync(Cmd($"SELECT TOP (@limit) {selectList} FROM {from}{where}{orderBy}", parameters, tx, ct)))
            {
                while (await reader.ReadAsync(ct))
                {
                    var row = new object?[reader.FieldCount];
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        var value = ReportService.Normalize(reader.GetValue(i));
                        if (!exactCount && value is string s && s.Length > MaxPreviewTextLength)
                            value = s[..MaxPreviewTextLength] + "â€¦";
                        row[i] = value;
                    }
                    rows.Add(row);
                }
            }
            await tx.RollbackAsync(ct);

            var truncated = rows.Count > limit;
            if (truncated)
                rows.RemoveAt(rows.Count - 1);
            return new PreviewResult(db, selection.Schema, selection.Table,
                selected.Select(x => new PreviewColumn(x.Name, x.DisplayType, x.Kind)).ToList(),
                rows, limit, total, truncated, sw.ElapsedMilliseconds);
        });
    }

    private Task<SqlConnection> OpenAsync(ExplorerConnection source, CancellationToken ct) =>
        connections.OpenAsync(source, null, ct);

    private static async Task<IReadOnlyList<DatabaseEntry>> QueryDatabasesAsync(SqlConnection conn, CancellationToken ct) =>
        (await conn.QueryAsync<DatabaseEntry>(Cmd("""
            SELECT name AS Name,
                   CAST(CASE WHEN database_id <= 4 THEN 1 ELSE 0 END AS bit) AS IsSystem,
                   CAST(CASE WHEN state = 0 AND HAS_DBACCESS(name) = 1 THEN 1 ELSE 0 END AS bit) AS Accessible,
                   CAST(state_desc AS nvarchar(60)) AS State,
                   create_date AS CreatedUtc
            FROM sys.databases
            ORDER BY name
            """, ct: ct))).ToList();

    /// <summary>Validates the database against sys.databases and switches the connection to it.</summary>
    private async Task<string> UseDatabaseAsync(SqlConnection conn, string server, string database, CancellationToken ct)
    {
        var match = (await QueryDatabasesAsync(conn, ct))
            .FirstOrDefault(d => d.Accessible && scope.AllowsDatabase(server, d.Name) &&
                d.Name.Equals(database, scope.Enforced ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
            ?? throw new ExplorerException(404, $"Database '{database}' was not found or is not accessible.");
        await conn.ChangeDatabaseAsync(match.Name, ct);
        return match.Name;
    }

    private static async Task<IReadOnlyList<ColumnEntry>> ReadColumnsAsync(SqlConnection conn, string db, string schema, string table, CancellationToken ct)
    {
        var columns = await conn.GetSchemaAsync("Columns", [db, schema, table, null], ct);
        var matched = columns.Rows.Cast<DataRow>()
            .Where(r => (string)r["TABLE_SCHEMA"] == schema && (string)r["TABLE_NAME"] == table)
            .ToList();
        if (matched.Count == 0)
            throw new ExplorerException(404, $"Table '{schema}.{table}' was not found in database '{db}'.");
        var keys = (await conn.QueryAsync<string>(Cmd("""
            SELECT kcu.COLUMN_NAME
            FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
            JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
              ON kcu.CONSTRAINT_SCHEMA = tc.CONSTRAINT_SCHEMA AND kcu.CONSTRAINT_NAME = tc.CONSTRAINT_NAME
            WHERE tc.CONSTRAINT_TYPE = 'PRIMARY KEY' AND tc.TABLE_SCHEMA = @schema AND tc.TABLE_NAME = @table
            """, new { schema, table }, ct: ct))).ToHashSet(StringComparer.Ordinal);

        return matched
            .Select(r =>
            {
                var name = (string)r["COLUMN_NAME"];
                var type = (string)r["DATA_TYPE"];
                var maxLength = IntOrNull(r["CHARACTER_MAXIMUM_LENGTH"]);
                var precision = IntOrNull(r["NUMERIC_PRECISION"]);
                var scale = IntOrNull(r["NUMERIC_SCALE"]);
                return new ColumnEntry(name, Convert.ToInt32(r["ORDINAL_POSITION"]), type, DisplayType(type, maxLength, precision, scale),
                    (string)r["IS_NULLABLE"] == "YES", keys.Contains(name), maxLength, precision, scale, Kind(type));
            })
            .OrderBy(x => x.Ordinal)
            .ToList();
    }

    public static string DisplayType(string type, int? maxLength, int? precision, int? scale) => type.ToLowerInvariant() switch
    {
        var t when SizedTypes.Contains(t) && maxLength is { } len => $"{t}({(len == -1 ? "max" : len)})",
        "decimal" or "numeric" when precision is { } p => $"{type.ToLowerInvariant()}({p},{scale ?? 0})",
        var t => t,
    };

    public static string Kind(string type) =>
        DateTypes.Contains(type) ? "datetime"
        : NumericTypes.Contains(type) ? "number"
        : type.Equals("bit", StringComparison.OrdinalIgnoreCase) ? "bool"
        : BinaryTypes.Contains(type) ? "binary"
        : "text";

    private static int? IntOrNull(object value) => value is DBNull or null ? null : Convert.ToInt32(value);

    private static CommandDefinition Cmd(string sql, object? parameters = null, IDbTransaction? tx = null, CancellationToken ct = default) =>
        new(sql, parameters, tx, CommandTimeoutSeconds, cancellationToken: ct);

    private static async Task<T> Guard<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (SqlException ex)
        {
            throw SqlErrorTranslator.Translate(ex, connecting: false);
        }
    }
}
