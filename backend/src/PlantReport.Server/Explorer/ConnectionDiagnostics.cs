using Microsoft.Data.SqlClient;
using PlantReport.Server.Source;

namespace PlantReport.Server.Explorer;

public sealed record ConnectionDiagnosticRequest(string? Database, string? Schema, string? Table);
public sealed record DiagnosticStep(string State, string Message);
public sealed record ConnectionDiagnostic(string? Principal, DiagnosticStep Login, DiagnosticStep Database, DiagnosticStep Table);

/// <summary>Read-only, deployment-scoped troubleshooting for an already saved connection.</summary>
public sealed class ConnectionDiagnostics(ISqlConnectionFactory connections, ReportingScope scope)
{
    private static DiagnosticStep Passed(string detail) => new("passed", detail);
    private static DiagnosticStep Failed(string detail) => new("failed", detail);
    private static DiagnosticStep Skipped(string detail) => new("skipped", detail);

    public async Task<ConnectionDiagnostic> Run(ExplorerConnection source, ConnectionDiagnosticRequest req, CancellationToken ct)
    {
        var db = req.Database?.Trim();
        var schema = req.Schema?.Trim();
        var table = req.Table?.Trim();
        if (new[] {db,schema,table}.Any(value=>value is not null && (value.Length>128||value.Any(char.IsControl))) ||
            !string.IsNullOrEmpty(table) && (string.IsNullOrEmpty(db)||string.IsNullOrEmpty(schema)))
            throw new ExplorerException(400,"Enter a valid database, schema and table name.");
        if (!scope.AllowsConnection(source))
            return new(null,Skipped("This saved server is not approved for reporting."),Skipped("No database was probed."),Skipped("No table was probed."));

        // Do not enumerate or read master objects. Query only the current login identity.
        string? principal = null;
        DiagnosticStep login;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            await using var identity = new SqlConnection(SqlConnectionFactory.Build(source,"master"));
            await identity.OpenAsync(limit.Token);
            principal = await Principal(identity,limit.Token);
            login=Passed("SQL accepted the saved PlantReport identity.");
        }
        catch (Exception ex) when ((ex is SqlException or OperationCanceledException) && !ct.IsCancellationRequested)
        {
            login=Failed(Safe(ex,true));
        }
        if (string.IsNullOrEmpty(db))
            return new(principal,login,Skipped("Choose a database to check."),Skipped("Choose a table or view to check."));
        if (!scope.AllowsDatabase(source.DataSource,db))
            return new(principal,login,Skipped("Database is not approved by the reporting allowlist."),Skipped("No table was probed."));
        try
        {
            await using var connection = await connections.OpenAsync(source,db,ct);
            if (principal is null)
            {
                principal = await Principal(connection,ct);
                login=Passed("SQL accepted the saved identity on the selected database.");
            }
            var database = Passed("Opened the selected database.");
            if (string.IsNullOrEmpty(table))
                return new(principal,login,database,Skipped("Choose a table or view to check."));
            if (!scope.AllowsObject(source.DataSource,db,schema!,table))
                return new(principal,login,database,Skipped("Table is not approved by the reporting allowlist."));
            try
            {
                await using var check=new SqlCommand(
                    $"SELECT TOP (1) 1 FROM {SqlIdentifier.Quote(schema!)}.{SqlIdentifier.Quote(table)}",connection) {CommandTimeout=5};
                var sample=await check.ExecuteScalarAsync(ct);
                return new(principal,login,database,Passed(sample is null
                    ? "Readable; the table returned no rows."
                    : "Readable; this test did not return any source values."));
            }
            catch (SqlException ex)
            {
                return new(principal,login,database,Failed(Safe(ex,false)));
            }
        }
        catch (Exception ex) when (ex is SqlException or ExplorerException)
        {
            return new(principal,login,Failed(Safe(ex,true)),Skipped("Table check needs a working database connection."));
        }
    }

    private static async Task<string?> Principal(SqlConnection connection, CancellationToken ct)
    {
        await using var query = new SqlCommand("SELECT ORIGINAL_LOGIN()",connection) {CommandTimeout=3};
        return (await query.ExecuteScalarAsync(ct)) as string;
    }

    private static string Safe(Exception error, bool opening)
    {
        if (error is SqlException sql)
        {
            if (sql.Number==208) return "SQL 208: Object not found or not visible to this login. Verify its name and read permission.";
            if (sql.Number is 229 or 230 or 916)
                return $"SQL {sql.Number}: The login lacks access to this database or object.";
            return SqlErrorTranslator.Translate(sql,opening).Message;
        }
        return error is ExplorerException explorer ? explorer.Message : "Connection timed out.";
    }
}

