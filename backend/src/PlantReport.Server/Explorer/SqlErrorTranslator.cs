using Microsoft.Data.SqlClient;

namespace PlantReport.Server.Explorer;

/// <summary>Turns SqlClient errors into short, user-facing messages.</summary>
public static class SqlErrorTranslator
{
    public const string AuthenticationFailed = "Authentication failed. Please check your credentials.";
    public const string Unreachable = "Unable to connect to the server. Please check the host and port.";

    private static readonly HashSet<int> AuthErrors = [18456, 18452, 18470, 18486, 18487, 18488];
    private static readonly HashSet<int> NetworkErrors = [-2, -1, 2, 26, 40, 53, 64, 121, 258, 1225, 10053, 10054, 10060, 10061, 11001, 11004];

    public static ExplorerException Translate(SqlException ex, bool connecting)
    {
        var detail = Describe(ex, connecting);
        return new ExplorerException(detail.Status, $"SQL {ex.Number}: {detail.Message}");
    }

    private static ExplorerException Describe(SqlException ex, bool connecting)
    {
        if (ex.Number == 26)
            return new ExplorerException(504, "Named instance not found. Verify the instance name or ask the DBA for its TCP port.");
        if (ex.Number == 942)
            return new ExplorerException(409, "The database is offline. Contact the database administrator.");
        if (AuthErrors.Contains(ex.Number))
            return new ExplorerException(400, AuthenticationFailed);
        if (ex.Number == 4060)
            return new ExplorerException(400, "The database could not be opened. Check the database name and that the login has access to it.");
        if (connecting && ex.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase))
            return new ExplorerException(502, "The server's TLS certificate is not trusted. Ask the DBA to verify the server name and certificate chain.");
        if (connecting && (ex.Message.Contains("SSPI", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("Kerberos", StringComparison.OrdinalIgnoreCase)))
            return new ExplorerException(400, "Windows authentication failed. Grant the PlantReport service account access to the SQL Server, or use SQL Server authentication.");
        if (connecting || ex.Number != -2 && NetworkErrors.Contains(ex.Number))
            return new ExplorerException(504, Unreachable);
        if (ex.Number == -2)
            return new ExplorerException(504, "The query took too long and was cancelled. Try selecting fewer columns.");
        if (ex.Number is 229 or 230 or 916)
            return new ExplorerException(403, "The login does not have permission to read this object.");
        return new ExplorerException(502, "SQL Server could not complete the request.");
    }
}
