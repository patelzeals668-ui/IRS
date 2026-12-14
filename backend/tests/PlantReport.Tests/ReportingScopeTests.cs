using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using PlantReport.Server.Explorer;
using PlantReport.Server.Source;

namespace PlantReport.Tests;

public sealed class ReportingScopeTests
{
    private static ExplorerConnection Connection(string host = "tcp:host", int? port = 1433, string? database = null) =>
        new() { Id = "sample", Name = "sample", Owner = "admin", Host = host, Port = port, Database = database };

    private static ReportingScope Scope() => ReportingScope.FromConfiguration(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["PlantReport:ApprovedReportingSources:0:Server"] = "tcp:host,1433",
            ["PlantReport:ApprovedReportingSources:0:Database"] = "Plant",
            ["PlantReport:ApprovedReportingSources:0:Schema"] = "reporting",
            ["PlantReport:ApprovedReportingSources:0:Table"] = "Readings",
            ["PlantReport:ApprovedReportingSources:1:Server"] = "tcp:host,1433",
            ["PlantReport:ApprovedReportingSources:1:Database"] = "Plant",
            ["PlantReport:ApprovedReportingSources:1:Schema"] = "dbo",
            ["PlantReport:ApprovedReportingSources:1:Table"] = "PasswordResetTokens",
        }).Build(), development: false);

    [Fact]
    public void ProductionExactObjectAllowlistAndReservedObjectsFailClosed()
    {
        var s = Scope();
        Assert.True(s.AllowsObject("TCP:HOST,1433", "Plant", "reporting", "Readings"));
        Assert.False(s.AllowsObject("tcp:host,1433", "plant", "reporting", "Readings"));
        Assert.False(s.AllowsObject("tcp:host,1433", "Plant", "dbo", "Readings"));
        Assert.False(s.AllowsObject("tcp:host,1433", "Plant", "dbo", "PasswordResetTokens"));
        Assert.False(s.AllowsConnection(Connection(port: 1434)));
        Assert.False(new ReportingScope(true, []).AllowsDatabase("tcp:host,1433", "Plant"));
        Assert.False(new ReportingScope(true, [new("host", "master", "dbo", "Readings")]).AllowsDatabase("host", "master"));
        Assert.True(ReportingScope.Development.AllowsObject("host", "db", "dbo", "anything"));
        Assert.Equal("Plant", s.InitialDatabase(Connection(), null));
        Assert.Throws<ExplorerException>(() => s.InitialDatabase(Connection(), "master"));
    }

    [Fact]
    public async Task DirectCallsRejectUnapprovedReadBeforeOpeningSql()
    {
        var f = new RejectSql();
        var scope = Scope();
        var e = new SchemaExplorer(f, scope);
        var c = new SourceCatalog(f, scope);
        var live = new LiveMonitor(e, f, TimeProvider.System, scope);
        var source = Connection();
        var ct = CancellationToken.None;
        var denied = new DataSelection("Plant", "dbo", "Users", ["Id"]);
        Assert.Equal(404, (await Assert.ThrowsAsync<ExplorerException>(() => e.ListTablesAsync(source,"master",ct))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<ExplorerException>(() => e.ListColumnsAsync(source,"Plant","dbo","Users",ct))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<ExplorerException>(() => e.FetchAsync(source,denied,100,true,ct))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<ExplorerException>(() => c.GetTableAsync(source,"Plant","dbo.Users",ct))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<ExplorerException>(() => live.NextAsync(source,new("Plant","dbo","Users","Time",["Id"],1,null),ct))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<ExplorerException>(() => new SqlConnectionFactory(scope).OpenAsync(Connection(port:1434),null,ct))).Status);
    }

    private sealed class RejectSql : ISqlConnectionFactory
    {
        public Task<SqlConnection> OpenAsync(ExplorerConnection source, string? database, CancellationToken ct) =>
            throw new InvalidOperationException("Unauthorised request opened SQL.");
    }
}
