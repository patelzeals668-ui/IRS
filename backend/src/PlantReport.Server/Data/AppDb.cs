using Dapper;
using Microsoft.Data.Sqlite;

namespace PlantReport.Server.Data;

/// <summary>Local application database (users, settings, audit trail). The source databases are never written.</summary>
public sealed class AppDb(AppPaths paths)
{
    /// <summary>Embedded from system-database/app-database/schema.sql.</summary>
    private static readonly Lazy<string> Schema = new(() =>
    {
        using var stream = typeof(AppDb).Assembly.GetManifestResourceStream("PlantReport.Server.AppDbSchema.sql")
            ?? throw new InvalidOperationException("Embedded app database schema is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = paths.DatabaseFile,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared,
    }.ToString();

    public SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        conn.Execute("PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;");
        return conn;
    }

    public void Initialize()
    {
        using var conn = Open();
        conn.Execute("PRAGMA journal_mode = WAL;");
        conn.Execute(Schema.Value);
    }
}
