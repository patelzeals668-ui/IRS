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

    [Theory]
    [InlineData("AuditLog", "[AuditLog]")]
    [InlineData("Weird]Name", "[Weird]]Name]")]
    [InlineData("x]; DROP TABLE Users;--", "[x]]; DROP TABLE Users;--]")]
    public void IdentifiersAreQuoted(string name, string expected) => Assert.Equal(expected, SqlIdentifier.Quote(name));
}
