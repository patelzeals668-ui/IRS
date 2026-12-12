using PlantReport.Server.Explorer;
using PlantReport.Server.Source;

namespace PlantReport.Tests;

public class LiveMonitorTests
{
    private static readonly LiveRequest Request = new("Fixture", "dbo", "Line]1", "LogTime", ["Barrel"], 1, null);
    private static ColumnEntry Column(string name, string type, bool key = false) =>
        new(name, 1, type, type, false, key, null, null, null, SchemaExplorer.Kind(type));

    [Fact]
    public void PreservesTimestampTiesWithAllKeyParts()
    {
        var plan = LivePlan.Create(Request, [Column("LogTime","datetime"), Column("Barrel","float"),
            Column("Batch","int",true), Column("Row","int",true)]);
        Assert.True(plan.HasKey);
        Assert.Contains("TOP (@take)", plan.Sql);
        Assert.Contains("[dbo].[Line]]1]", plan.Sql);
        Assert.EndsWith("ORDER BY [LogTime] DESC, [Batch] DESC, [Row] DESC", plan.Sql);
        Assert.DoesNotContain("DISTINCT", plan.Sql);
    }

    [Fact]
    public void KeylessSnapshotIsIdentified()
    {
        var plan = LivePlan.Create(Request, [Column("LogTime","datetime2"), Column("Barrel","float")]);
        Assert.False(plan.HasKey);
        Assert.Equal(2, plan.Columns.Length);
    }

    [Fact]
    public void RejectsNonNumericValuesAndRowversion()
    {
        Assert.Throws<ExplorerException>(() => LivePlan.Create(Request, [Column("LogTime","datetime"), Column("Barrel","text")]));
        Assert.Throws<ExplorerException>(() => LivePlan.Create(Request, [Column("LogTime","timestamp"), Column("Barrel","float")]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(3600)]
    public async Task RejectsUnsupportedIntervalsBeforeOpeningSql(int seconds)
    {
        var factory = new SqlConnectionFactory();
        var monitor = new LiveMonitor(new SchemaExplorer(factory), factory, TimeProvider.System);
        var source = new ExplorerConnection { Id = "1", Owner = "test", Name = "fixture", Host = "localhost" };
        var error = await Assert.ThrowsAsync<ExplorerException>(() =>
            monitor.NextAsync(source, Request with { Seconds = seconds }, CancellationToken.None));
        Assert.Equal(400, error.Status);
    }
}
