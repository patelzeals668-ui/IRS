using Microsoft.Data.SqlClient;
using PlantReport.Server.Explorer;

namespace PlantReport.Server.Source;

public interface ISqlConnectionFactory
{
    Task<SqlConnection> OpenAsync(ExplorerConnection source, string? database, CancellationToken ct);
}

public sealed class SqlConnectionFactory(ReportingScope? scope = null) : ISqlConnectionFactory
{
    public static string Build(ExplorerConnection source, string? database = null) =>
        new SqlConnectionStringBuilder
        {
            DataSource = source.DataSource,
            InitialCatalog = database ?? source.Database ?? "master",
            ApplicationName = "PlantReport",
            ApplicationIntent = ApplicationIntent.ReadOnly,
            Encrypt = source.Encrypt ? SqlConnectionEncryptOption.Mandatory : SqlConnectionEncryptOption.Optional,
            TrustServerCertificate = source.TrustServerCertificate,
            ConnectTimeout = 10,
            CommandTimeout = source.CommandTimeoutSeconds,
            IntegratedSecurity = source.AuthMode == SourceAuthMode.Windows,
            UserID = source.AuthMode == SourceAuthMode.Sql ? source.UserName ?? "" : "",
            Password = source.AuthMode == SourceAuthMode.Sql ? source.Password ?? "" : "",
        }.ConnectionString;

    public async Task<SqlConnection> OpenAsync(ExplorerConnection source, string? database, CancellationToken ct)
    {
        var connection = new SqlConnection(Build(source, (scope ?? ReportingScope.Development).InitialDatabase(source, database)));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            await connection.OpenAsync(timeout.Token);
            return connection;
        }
        catch (Exception ex)
        {
            await connection.DisposeAsync();
            if (ex is SqlException sql)
                throw SqlErrorTranslator.Translate(sql, connecting: true);
            if (ex is OperationCanceledException && !ct.IsCancellationRequested)
                throw new ExplorerException(504, SqlErrorTranslator.Unreachable);
            throw;
        }
    }
}
