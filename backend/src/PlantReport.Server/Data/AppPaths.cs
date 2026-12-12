namespace PlantReport.Server.Data;

public sealed class AppPaths
{
    public AppPaths(IConfiguration config)
    {
        var configured = config["PlantReport:DataDir"];
        DataDir = !string.IsNullOrWhiteSpace(configured)
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PlantReport");
        Directory.CreateDirectory(DataDir);
    }

    public string DataDir { get; }
    public string DatabaseFile => Path.Combine(DataDir, "plantreport.db");
    public string KeysDir => Path.Combine(DataDir, "keys");
    public string LogsDir => Path.Combine(DataDir, "logs");
}
