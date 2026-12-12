using Microsoft.Data.SqlClient;

namespace PlantReport.Desktop.Services;

// Deliberately limited to the local default SQL Server instance and the fixed installed service identity.
// No arbitrary SQL, password, remote server or browser-to-native execution interface.
internal static class LocalSqlAccess
{
    internal const string ServiceAccount = @"NT SERVICE\PlantReport";
    internal sealed record Table(string Schema, string Name)
    {
        public string Display => Schema + "." + Name;
        public bool Suggested => Name.Equals("AuditLog", StringComparison.OrdinalIgnoreCase)
            || Name.Equals("AlarmServer", StringComparison.OrdinalIgnoreCase)
            || Name.StartsWith("BatchHeader_", StringComparison.OrdinalIgnoreCase);
    }

    private static SqlConnection CreateConnection(string database) => new(new SqlConnectionStringBuilder
    {
        DataSource = "lpc:localhost",
        InitialCatalog = database,
        IntegratedSecurity = true,
        Encrypt = SqlConnectionEncryptOption.Mandatory,
        TrustServerCertificate = true, // Shared memory only; no remote network connection.
        ConnectTimeout = 8,
        Pooling = false,
        ApplicationName = "PlantReport local SQL setup"
    }.ConnectionString);

    internal static async Task<IReadOnlyList<string>> DatabasesAsync()
    {
        using var connection = CreateConnection("master");
        await connection.OpenAsync();
        using var command = new SqlCommand("SELECT name FROM sys.databases WHERE database_id > 4 AND state = 0 AND HAS_DBACCESS(name) = 1 AND is_read_only = 0 ORDER BY name", connection);
        using var reader = await command.ExecuteReaderAsync();
        var databases = new List<string>();
        while (await reader.ReadAsync()) databases.Add(reader.GetString(0));
        return databases;
    }

    internal static async Task<IReadOnlyList<Table>> TablesAsync(string database)
    {
        using var connection = CreateConnection(database);
        await connection.OpenAsync();
        using var command = new SqlCommand("SELECT s.name, t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.is_ms_shipped=0 ORDER BY s.name,t.name", connection);
        using var reader = await command.ExecuteReaderAsync();
        var tables = new List<Table>();
        while (await reader.ReadAsync()) tables.Add(new Table(reader.GetString(0), reader.GetString(1)));
        return tables;
    }

    internal static async Task GrantAsync(string database, IReadOnlyList<Table> selected)
    {
        if (selected.Count == 0) throw new InvalidOperationException("Select at least one approved table.");
        using var connection = CreateConnection("master");
        await connection.OpenAsync();
        using (var check = new SqlCommand("SELECT IS_SRVROLEMEMBER('sysadmin')", connection))
        {
            if (await check.ExecuteScalarAsync() is not int isAdmin || isAdmin != 1)
                throw new InvalidOperationException("Your Windows account is not a SQL Server administrator. Ask your database administrator to approve this setup. PlantReport cannot grant itself access.");
        }

        // Quote metadata identifiers; the only login/user principal is the constant service identity.
        static string Quote(string value) => "[" + value.Replace("]", "]]") + "]";
        using var transaction = connection.BeginTransaction();
        async Task Execute(string sql)
        {
            using var command = new SqlCommand(sql, connection, transaction) { CommandTimeout = 20 };
            await command.ExecuteNonQueryAsync();
        }
        try
        {
            await Execute("""
                IF SUSER_ID(N'NT SERVICE\PlantReport') IS NULL
                    CREATE LOGIN [NT SERVICE\PlantReport] FROM WINDOWS WITH DEFAULT_DATABASE=[master];
                IF NOT EXISTS(SELECT 1 FROM sys.server_principals
                    WHERE name=N'NT SERVICE\PlantReport' AND type='U' AND is_disabled=0)
                    THROW 50001, 'The existing service login is not an enabled Windows login.', 1;
                """);
            await Execute("USE " + Quote(database) + ";");
            await Execute("""
                IF DB_ID() <= 4 OR DATABASEPROPERTYEX(DB_NAME(), 'Updateability') <> 'READ_WRITE'
                    THROW 50002, 'Select a writable user database.', 1;
                IF USER_ID(N'NT SERVICE\PlantReport') IS NULL
                    CREATE USER [NT SERVICE\PlantReport] FOR LOGIN [NT SERVICE\PlantReport];
                IF NOT EXISTS(SELECT 1 FROM sys.database_principals
                    WHERE name=N'NT SERVICE\PlantReport' AND sid=SUSER_SID(N'NT SERVICE\PlantReport'))
                    THROW 50003, 'The existing database user has a different identity.', 1;
                GRANT CONNECT TO [NT SERVICE\PlantReport];
                """);
            foreach (var table in selected)
                await Execute("GRANT SELECT ON OBJECT::" + Quote(table.Schema) + "." + Quote(table.Name) + " TO [NT SERVICE\\PlantReport];");
            transaction.Commit();
        }
        catch
        {
            try { transaction.Rollback(); } catch (InvalidOperationException) { } catch (SqlException) { }
            throw;
        }
    }
}
