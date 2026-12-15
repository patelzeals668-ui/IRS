using PlantReport.Server.Reports;
using PlantReport.Server.Source;

namespace PlantReport.Tests;

public class ReportTemplateTests
{
    private static TableInfo AuditLog() => new("dbo", "AuditLog", 10,
    [
        new("Message", "nvarchar", true, 1), new("Description", "nvarchar", true, 2), new("ValueBefore", "nvarchar", true, 3),
        new("ValueAfter", "nvarchar", true, 4), new("TimeStamp", "datetime", true, 5), new("UserName", "nvarchar", true, 6),
        new("Id", "int", false, 7),
    ]);

    [Fact]
    public void AuditLogColumnsAreDetectedAndOrdered()
    {
        var t = ReportTemplate.AuditTrail;
        var table = AuditLog();
        var time = t.FindTimeColumn(table);
        Assert.Equal("TimeStamp", time?.Name);
        Assert.Equal("UserName", t.FindUserColumn(table)?.Name);
        var order = t.OrderColumns(table, time).Select(c => c.Name).ToArray();
        Assert.Equal(["TimeStamp", "UserName", "Description", "Message", "ValueBefore", "ValueAfter"], order);
        Assert.Equal("Old Value", t.TitleFor(table.Columns[2]));
    }

    [Fact]
    public void UnknownTablesFallBackToFirstDateColumn()
    {
        var table = new TableInfo("dbo", "Custom", 0, [new("Value", "float", true, 1), new("LoggedAt", "datetime2", false, 2)]);
        Assert.Equal("LoggedAt", ReportTemplate.DataLog.FindTimeColumn(table)?.Name);
        Assert.Null(ReportTemplate.DataLog.FindUserColumn(table));
    }

    [Fact]
    public void DiscoveryKeepsSpecializedReportsAndIncludesAllOtherScopedTables()
    {
        var batch = new TableInfo("dbo", "BatchHeader_00", 2,
            [new("Id", "int", false, 1) { KeyOrdinal = 1 }, new("Time", "datetime", false, 2),
             new("BatchStartTime", "datetime2", false, 3), new("BatchNumber", "nvarchar", false, 4)]);
        var recipe = new TableInfo("ops", "Demo_Recipe", 0, [new("Name", "nvarchar", true, 1)]);
        var alarm = new TableInfo("dbo", "AlarmServer", 3,
            [new("ActiveTime", "datetime", false, 1), new("Text", "nvarchar", true, 2)]);
        var samples = new TableInfo("ops", "Readings", 1, [new("LoggedAt", "datetime2", false, 1), new("Value", "float", true, 2)]);
        var options = ReportCatalog.Describe([AuditLog(), alarm, batch, recipe, samples], [new BeijerReportAdapter()]);
        Assert.Equal(5, options.Count);
        Assert.Contains(options, o => o.Table == "dbo.AuditLog" && o.Kind == ReportKind.AuditTrail && o.UserColumn == "UserName");
        Assert.Contains(options, o => o.Table == "dbo.AlarmServer" && o.Kind == ReportKind.Alarms);
        Assert.Contains(options, o => o.Table == "ops.Demo_Recipe" && o.Kind == ReportKind.DataLog &&
            o.TimeColumns.Count == 0 && o.CanSearchText && !o.HasPrimaryKey);
        Assert.Contains(options, o => o.Table == "ops.Readings" && o.DefaultTimeColumn == "LoggedAt" && !o.CanSearchText);
        var selected = Assert.Single(options, o => o.Table == batch.FullName);
        Assert.True(selected.IsBatch);
        Assert.True(selected.HasPrimaryKey);
        Assert.Equal(["Time", "BatchStartTime"], selected.TimeColumns);
        Assert.Equal("BatchStartTime", ReportCatalog.ResolveTime(batch, selected, null)?.Name);
        Assert.Equal("Time", ReportCatalog.ResolveTime(batch, selected, "Time")?.Name);
        Assert.Throws<ArgumentException>(() => ReportCatalog.ResolveTime(batch, selected, "BatchNumber"));
    }

    [Theory]
    [InlineData("AuditLog", "[AuditLog]")]
    [InlineData("Weird]Name", "[Weird]]Name]")]
    [InlineData("x]; DROP TABLE Users;--", "[x]]; DROP TABLE Users;--]")]
    public void IdentifiersAreQuoted(string name, string expected) => Assert.Equal(expected, SqlIdentifier.Quote(name));
}
