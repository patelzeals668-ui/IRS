namespace PlantReport.Server.Source;

public static class SqlIdentifier
{
    /// <summary>Quotes an identifier for T-SQL. Callers must also validate names against the discovered catalog.</summary>
    public static string Quote(string name) => "[" + name.Replace("]", "]]") + "]";
}
