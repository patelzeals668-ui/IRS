using PlantReport.Server.History;
using PlantReport.Server.Auth;

namespace PlantReport.Tests;

public class HistoryTests
{
    private static readonly Profile Plan = new("a","admin","server",
        new SourceSelection("id","Fixture","dbo","Machine","LogTime"),[new Field("LogTime","datetime","datetime")],null);
    private static readonly DateTimeOffset T = DateTimeOffset.UtcNow;

    [Fact]
    public void PreservesEqualRowsAcrossPollsAndRestarts()
    {
        using var data = new TempAppData();
        var db = new Archive(data.Paths);
        db.SetActive(Plan);
        db.Commit(Plan,db.State("a"),["[1]","[1]"],null,T);
        var restarted = new Archive(data.Paths);
        Assert.Equal("a",Assert.Single(restarted.List(true)).Id);
        restarted.Commit(Plan,restarted.State("a"),["[1]","[1]","[1]"],null,T.AddSeconds(1));
        restarted.Commit(Plan,restarted.State("a"),["[1]","[1]","[1]"],null,T.AddSeconds(2));
        Assert.Equal(3,restarted.Page("a",null).Count);
    }

    [Fact]
    public void PausingAndSwitchingNeverEraseHistoryOrCommitOldRead()
    {
        using var data = new TempAppData();
        var db = new Archive(data.Paths);
        db.SetActive(Plan);
        db.Commit(Plan,db.State("a"),["[1]"],null,T);
        db.SetActive(null);
        db.Commit(Plan,db.State("a"),["[2]"],null,T.AddSeconds(1));
        db.SetActive(Plan with {Id="b"});
        Assert.Single(db.Page("a",null));
        Assert.Empty(db.Page("b",null));
        Assert.Equal("b",Assert.Single(db.List(true)).Id);
    }

    [Fact]
    public void CursorAndSamplesCommitTogetherAndPagesAreStable()
    {
        using var data = new TempAppData();
        var db = new Archive(data.Paths);
        var plan = Plan with {Cursor="ID"};
        db.SetActive(plan);
        var prior = db.State("a");
        db.Commit(plan,prior,Enumerable.Range(1,121).Select(i=>$"[{i}]").ToList(),121,T);
        db.Commit(plan,prior,["[1]"],1,T.AddSeconds(2));
        var latest = db.Page("a",null);
        Assert.Equal(120,latest.Count);
        Assert.Equal(121,db.State("a").LastId);
        Assert.Equal("[1]",Assert.Single(db.Page("a",latest.Last().Id)).Payload);
        Assert.Contains("WHERE [ID] > @last ORDER BY [ID] ASC",HistoryReader.Query(plan,true));
    }

    [Fact]
    public void UsernameIsIndependentOfSiteAndDisplayName()
    {
        using var data = new TempAppData();
        var users = new UserStore(data.Db);
        const string password = "SyntheticPassword84";
        Assert.Null(UserStore.ValidatePassword(password));
        users.Create("admin","SQL",Roles.Admin,password);
        Assert.Equal(LoginOutcome.InvalidCredentials,users.CheckLogin("OS",password).Item1);
        users.Create("OS","Operator",Roles.Viewer,password);
        Assert.Equal(LoginOutcome.Success,users.CheckLogin("os",password).Item1);
    }
}
