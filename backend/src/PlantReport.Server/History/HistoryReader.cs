using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using PlantReport.Server.Explorer;
using PlantReport.Server.Source;
using static PlantReport.Server.Source.SqlIdentifier;

namespace PlantReport.Server.History;

public sealed class HistoryReader(SchemaExplorer explorer, ISqlConnectionFactory factory, ReportingScope? scope = null)
{
    public async Task<Profile> Describe(ExplorerConnection source, SourceSelection s, string owner, CancellationToken ct)
    {
        var columns = await explorer.ListColumnsAsync(source, s.Database, s.Schema, s.Table, ct);
        s = s with { Timestamp = ResolveTimestamp(columns, s.Timestamp) };
        if (columns.Count > 256 || columns.Any(c => c.Kind == "binary" ||
            (c.Kind == "text" && c.DataType is not ("varchar" or "nvarchar" or "char" or "nchar" or "uniqueidentifier"))))
            throw new ExplorerException(400, "Use an approved reporting view with at most 256 scalar columns and no binary fields.");
        var fields = columns.Select(c => new Field(c.Name,c.DataType,c.Kind)).ToArray();
        await using var conn = await factory.OpenAsync(source, s.Database, ct);
        var identity = await conn.QuerySingleOrDefaultAsync<string>(new CommandDefinition("""
            SELECT name FROM sys.identity_columns
            WHERE object_id = OBJECT_ID(@obj) AND CONVERT(bigint,increment_value)>0
            """, new { obj = $"{Quote(s.Schema)}.{Quote(s.Table)}" }, commandTimeout:5, cancellationToken:ct));
        var keys = columns.Where(c => c.IsPrimaryKey).ToList();
        var cursor = keys.Count == 1 && keys[0].Name == identity && keys[0].DataType is "int" or "bigint" or "smallint" or "tinyint" ? identity : null;
        var plan = new Profile("",owner,source.DataSource,s,fields,cursor);
        return plan with { Id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(plan)))) };
    }

    public static string ResolveTimestamp(IEnumerable<ColumnEntry> columns, string? requested)
    {
        var candidates = columns.Where(c=>c.DataType is "datetime" or "datetime2" or "datetimeoffset" or "smalldatetime").Select(c=>c.Name).ToArray();
        if (!string.IsNullOrWhiteSpace(requested) && candidates.Contains(requested,StringComparer.Ordinal)) return requested;
        if (string.IsNullOrWhiteSpace(requested) && candidates.Length==1) return candidates[0];
        throw new ExplorerException(400,candidates.Length==0 ? "No supported recording time column was found." :
            "Confirm the recording time column in Data Explorer. Multiple or invalid time columns cannot be selected safely.");
    }

    public static string Query(Profile p, bool resume)
    {
        var s = p.Source;
        var names = string.Join(", ",p.Fields.Select(f => Quote(f.Name)));
        var from = $"{Quote(s.Schema)}.{Quote(s.Table)}";
        if (p.Cursor is string col)
            return $"SELECT TOP (@limit) {names} FROM {from} " +
                (resume ? $"WHERE {Quote(col)} > @last " : "") + $"ORDER BY {Quote(col)} ASC";
        return $"SELECT TOP (@limit) {names} FROM {from} ORDER BY {Quote(s.Timestamp)} DESC";
    }

    public static string LatestQuery(Profile p)
    {
        var s=p.Source;
        var fields=string.Join(", ",p.Fields.Select(f=>Quote(f.Name)));
        // The increasing identity is indexed and reflects the append sequence. With
        // window-only sources, the latest source timestamp is a best-effort snapshot.
        return $"SELECT TOP (1) {fields} FROM {Quote(s.Schema)}.{Quote(s.Table)} ORDER BY {Quote(p.Cursor ?? s.Timestamp)} DESC";
    }

    public async Task<string?> ReadLatest(ExplorerConnection connection, Profile p, CancellationToken ct)
    {
        scope?.RequireObject(connection.DataSource,p.Source.Database,p.Source.Schema,p.Source.Table);
        await using var db=await factory.OpenAsync(connection,p.Source.Database,ct);
        await using var cmd=new SqlCommand(LatestQuery(p),db) { CommandTimeout=5 };
        await using var reader=await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? JsonSerializer.Serialize(ReadValues(reader)) : null;
    }

    private static object?[] ReadValues(SqlDataReader reader)
    {
        var values=new object?[reader.FieldCount];
        for (var i=0;i<values.Length;i++)
        {
            var value=reader.GetValue(i);
            if (value is string {Length: > 8192}) throw new ExplorerException(400,"Oversized text field. Use a reporting view.");
            values[i]=value switch
            {
                DBNull => null, long n => n.ToString(System.Globalization.CultureInfo.InvariantCulture),
                decimal d => d.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => value
            };
        }
        return values;
    }

    public async Task<(List<string> Rows,long? Last)> Read(ExplorerConnection connection, Profile p, long? last, CancellationToken ct)
    {
        scope?.RequireObject(connection.DataSource,p.Source.Database,p.Source.Schema,p.Source.Table);
        await using var db = await factory.OpenAsync(connection,p.Source.Database,ct);
        await using var cmd = new SqlCommand(Query(p,last.HasValue),db) { CommandTimeout=5 };
        cmd.Parameters.Add("@limit",System.Data.SqlDbType.Int).Value = p.Cursor == null ? CaptureIntegrity.WindowSize : CaptureIntegrity.CursorBatchSize;
        if (last.HasValue) cmd.Parameters.Add("@last",System.Data.SqlDbType.BigInt).Value = last.Value;
        var rows = new List<string>();
        var cursor = Array.FindIndex(p.Fields, f => f.Name == p.Cursor);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var values = ReadValues(reader);
            if (cursor >= 0) last = Convert.ToInt64(reader.GetValue(cursor));
            rows.Add(JsonSerializer.Serialize(values));
        }
        if (cursor < 0) rows.Reverse();
        return (rows,last);
    }
}
