using System.Globalization;
using System.Text;
using Dapper;
using PlantReport.Server.Explorer;
using Microsoft.Data.SqlClient;
using PlantReport.Server.Source;

namespace PlantReport.Server.Reports;

public sealed class ReportService(SourceCatalog catalog, ISqlConnectionFactory connections, IEnumerable<IIndustrialReportAdapter> adapters)
{
    public const int MaxPageSize = 1000;
    private const int MaxStatsColumns = 12;

    public async Task<IReadOnlyList<ReportOption>> DiscoverAsync(ExplorerConnection source, string database, CancellationToken ct)
    {
        var tables = await catalog.ListTablesAsync(source, database, ct);
        return ReportCatalog.Describe(tables, adapters);
    }

    public async Task<ReportResult> RunAsync(ExplorerConnection source, ReportRequest request, CancellationToken ct, int? maxRowsOverride = null)
    {
        var template = ReportTemplate.For(request.Kind);
        var tableName = !string.IsNullOrWhiteSpace(request.Table) ? request.Table : template.DefaultTable
            ?? throw new ArgumentException("A table must be selected for a data log report.");
        var table = await catalog.GetTableAsync(source, request.Database, tableName, ct);
        var mapping = ReportCatalog.Describe([table], adapters).FirstOrDefault(o => o.Kind == request.Kind);
        if (mapping is null)
            throw new ExplorerException(422, "The selected report type does not match this table. Select it again from Reports.");

        var timeCol = ReportCatalog.ResolveTime(table, mapping, request.TimeColumn);
        var userCol = template.FindUserColumn(table);
        var columns = template.OrderColumns(table, timeCol);
        var (whereSql, parameters) = BuildWhere(request, table, timeCol, userCol);
        var from = $"{SqlIdentifier.Quote(table.Schema)}.{SqlIdentifier.Quote(table.Name)}";
        var direction = request.Ascending ? "ASC" : "DESC";
        var keyColumns = table.Columns.Where(c => c.KeyOrdinal > 0).OrderBy(c => c.KeyOrdinal);
        var orderColumns = (timeCol is null ? keyColumns : keyColumns.Where(c => c.Name != timeCol.Name).Prepend(timeCol)).ToList();
        var pageSize = maxRowsOverride is { } limit ? Math.Clamp(limit, 1, 200_000) : Math.Clamp(request.PageSize, 1, MaxPageSize);
        var page = maxRowsOverride is null ? Math.Max(1, request.Page) : 1;
        parameters.Add("offset", (page - 1L) * pageSize);
        parameters.Add("size", pageSize);

        var selectList = string.Join(", ", columns.Select(c => SqlIdentifier.Quote(c.Name)));
        // SQL Server requires ORDER BY for OFFSET. A keyless and timeless source has no stable order.
        var orderBy = orderColumns.Count == 0 ? "(SELECT NULL)"
            : string.Join(", ", orderColumns.Select(c => $"{SqlIdentifier.Quote(c.Name)} {direction}"));
        var dataSql = $"SELECT {selectList} FROM {from} {whereSql} ORDER BY {orderBy} OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY";
        var countSql = $"SELECT COUNT_BIG(*) FROM {from} {whereSql}";

        await using var conn = await connections.OpenAsync(source, request.Database, ct);
        var timeout = source.CommandTimeoutSeconds;

        var total = await conn.ExecuteScalarAsync<long>(new CommandDefinition(countSql, parameters, commandTimeout: timeout, cancellationToken: ct));
        if (maxRowsOverride is not null && total > pageSize)
            throw new ExplorerException(422, $"The export exceeds {pageSize:N0} rows. Narrow the report filters.");
        var rows = new List<object?[]>();
        await using (var reader = await conn.ExecuteReaderAsync(new CommandDefinition(dataSql, parameters, commandTimeout: timeout, cancellationToken: ct)))
        {
            while (await reader.ReadAsync(ct))
            {
                var row = new object?[reader.FieldCount];
                for (var i = 0; i < reader.FieldCount; i++)
                    row[i] = Normalize(reader.GetValue(i));
                rows.Add(row);
            }
        }

        var summary = await BuildSummaryAsync(conn, template, table, from, whereSql, parameters, timeout, ct);
        return new ReportResult(
            mapping.IsBatch ? $"Batch Report · {table.FullName}" : request.Kind == ReportKind.DataLog ? $"Data Report · {table.FullName}" : template.Title, request.Database, table.FullName, timeCol?.Name, userCol?.Name,
            columns.Select(c => new ReportColumn(c.Name, template.TitleFor(c), Classify(c))).ToList(),
            rows, total, page, pageSize, summary) { SortColumns = orderColumns.Select(c => c.Name).ToArray() };
    }

    private static (string Sql, DynamicParameters Parameters) BuildWhere(ReportRequest request, TableInfo table, ColumnInfo? timeCol, ColumnInfo? userCol)
    {
        var clauses = new List<string>();
        var p = new DynamicParameters();
        if (request.From is { } from && request.To is { } to && from >= to)
            throw new ArgumentException("The start time must be earlier than the end time.");
        if (timeCol is null && (request.From is not null || request.To is not null))
            throw new ArgumentException("This table has no supported timestamp column.");
        if (timeCol is not null)
        {
            if (request.From is { } f) { clauses.Add($"{SqlIdentifier.Quote(timeCol.Name)} >= @from"); p.Add("from", f); }
            if (request.To is { } t) { clauses.Add($"{SqlIdentifier.Quote(timeCol.Name)} < @to"); p.Add("to", t); }
        }
        if (!string.IsNullOrWhiteSpace(request.User))
        {
            if (userCol is null)
                throw new ArgumentException($"Table '{table.FullName}' has no user column to filter on.");
            clauses.Add($"{SqlIdentifier.Quote(userCol.Name)} = @user");
            p.Add("user", request.User.Trim());
        }
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var textCols = table.Columns.Where(c => c.IsText).ToList();
            if (textCols.Count == 0)
                throw new ArgumentException("This table has no supported text column to search.");
            clauses.Add("(" + string.Join(" OR ", textCols.Select(c => $"{SqlIdentifier.Quote(c.Name)} LIKE @search ESCAPE '\\'")) + ")");
            p.Add("search", "%" + EscapeLike(request.Search.Trim()) + "%");
        }
        return (clauses.Count > 0 ? "WHERE " + string.Join(" AND ", clauses) : "", p);
    }

    private static async Task<ReportSummary?> BuildSummaryAsync(SqlConnection conn, ReportTemplate template, TableInfo table, string from,
        string whereSql, DynamicParameters parameters, int timeout, CancellationToken ct)
    {
        if (template.Kind == ReportKind.DataLog)
        {
            var numeric = table.Columns
                .Where(c => c.IsNumeric && !c.Name.Equals("Id", StringComparison.OrdinalIgnoreCase))
                .Take(MaxStatsColumns).ToList();
            if (numeric.Count == 0)
                return null;
            var select = string.Join(", ", numeric.Select(c =>
            {
                var q = SqlIdentifier.Quote(c.Name);
                return $"MIN(CAST({q} AS float)), MAX(CAST({q} AS float)), AVG(CAST({q} AS float))";
            }));
            await using var reader = await conn.ExecuteReaderAsync(new CommandDefinition($"SELECT {select} FROM {from} {whereSql}", parameters, commandTimeout: timeout, cancellationToken: ct));
            if (!await reader.ReadAsync(ct))
                return null;
            var rows = numeric.Select((c, i) => new[]
            {
                c.Name, Format(reader.GetValue(i * 3)), Format(reader.GetValue(i * 3 + 1)), Format(reader.GetValue(i * 3 + 2)),
            }).ToArray();
            return new ReportSummary(template.SummaryTitle!, ["Value", "Min", "Max", "Average"], rows);
        }

        var group = template.FindSummaryGroupColumn(table);
        if (group is null)
            return null;
        var g = SqlIdentifier.Quote(group.Name);
        var sql = $"SELECT TOP 10 COALESCE(CAST({g} AS nvarchar(400)), '(none)') AS Label, COUNT_BIG(*) AS Cnt FROM {from} {whereSql} GROUP BY {g} ORDER BY COUNT_BIG(*) DESC";
        var groups = await conn.QueryAsync<(string Label, long Cnt)>(new CommandDefinition(sql, parameters, commandTimeout: timeout, cancellationToken: ct));
        return new ReportSummary(template.SummaryTitle!, [template.TitleFor(group), "Count"],
            groups.Select(x => new[] { x.Label, x.Cnt.ToString(CultureInfo.InvariantCulture) }).ToArray());
    }

    internal static object? Normalize(object value) => value switch
    {
        DBNull => null,
        byte[] => "<binary>",
        Guid g => g.ToString(),
        TimeSpan ts => ts.ToString(),
        _ => value,
    };

    private static string Classify(ColumnInfo c) => c.IsDateTime ? "datetime" : c.IsNumeric ? "number" : "text";

    public static string Format(object? value) => value switch
    {
        null or DBNull => "",
        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF zzz", CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        IFormattable fmt => fmt.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    internal static string EscapeLike(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is '\\' or '%' or '_' or '[') sb.Append('\\');
            sb.Append(ch);
        }
        return sb.ToString();
    }
}
