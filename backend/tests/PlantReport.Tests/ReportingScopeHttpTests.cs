using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PlantReport.Server;
using PlantReport.Server.Auth;
using PlantReport.Server.Explorer;

namespace PlantReport.Tests;

public sealed class ReportingScopeHttpTests
{
    [Fact]
    public async Task ProductionApiDoesNotReturnUnapprovedTableOrLoginMetadata()
    {
        using var data = new TempAppData();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["PlantReport:DataDir"] = data.Dir,
            ["PlantReport:ApprovedReportingSources:0:Server"] = "test.example.invalid",
            ["PlantReport:ApprovedReportingSources:0:Database"] = "Plant",
            ["PlantReport:ApprovedReportingSources:0:Schema"] = "reporting",
            ["PlantReport:ApprovedReportingSources:0:Table"] = "Readings",
        });
        Program.ConfigureServices(builder);
        await using var app = builder.Build();
        Program.Configure(app);
        const string password = "TestLocalFixture84";
        app.Services.GetRequiredService<UserStore>().Create("admin", "Admin", Roles.Admin, password);
        var store = app.Services.GetRequiredService<ExplorerConnectionStore>();
        store.Add(new() { Id = "site", Owner = "admin", Host = "test.example.invalid", Name = "fixture" });
        await app.StartAsync();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(Program.CsrfHeader, "1");
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        using var columns = await client.GetAsync("/api/explorer/connections/site/columns?database=Plant&schema=dbo&table=Users");
        Assert.Equal(HttpStatusCode.NotFound, columns.StatusCode);
        using var tables = await client.GetAsync("/api/databases/master/tables?connectionId=site");
        Assert.Equal(HttpStatusCode.NotFound, tables.StatusCode);
        using var preview = await client.PostAsJsonAsync("/api/explorer/connections/site/preview",
            new { database="Plant",schema="dbo",table="PasswordResetTokens",columns=new[]{"Token"} });
        Assert.Equal(HttpStatusCode.NotFound, preview.StatusCode);
    }
}
