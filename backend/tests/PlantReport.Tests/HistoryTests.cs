using PlantReport.Server.History;
using PlantReport.Server.Reports;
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
        db.Pause("a");
        db.Commit(Plan,db.State("a"),["[2]"],null,T.AddSeconds(1));
        db.SetActive(Plan with {Id="b"});
        Assert.Single(db.Page("a",null));
        Assert.Empty(db.Page("b",null));
        Assert.Equal("b",Assert.Single(db.List(true)).Id);
    }

    [Fact]
    public void PreviousSingleSourceArchiveMigratesWithoutLosingRowsOrCursor()
    {
        using var data = new TempAppData();
        var plan = Plan with { Cursor="ID" };
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+Path.Combine(data.Paths.DataDir,"history.db")))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE Profiles(Id TEXT PRIMARY KEY,Definition TEXT NOT NULL,Active INTEGER NOT NULL DEFAULT 0,
                    LastId INTEGER,Window TEXT NOT NULL DEFAULT '[]',LastPoll TEXT,LastChange TEXT);
                CREATE UNIQUE INDEX OneActive ON Profiles(Active) WHERE Active=1;
                CREATE TABLE Samples(Id INTEGER PRIMARY KEY,Profile TEXT NOT NULL,Observed TEXT NOT NULL,Payload TEXT NOT NULL);
                INSERT INTO Profiles(Id,Definition,Active,LastId) VALUES('a',@definition,1,10);
                INSERT INTO Samples(Profile,Observed,Payload) VALUES('a','2026-01-01T00:00:00.0000000+00:00','[10]');
                """;
            cmd.Parameters.AddWithValue("@definition",System.Text.Json.JsonSerializer.Serialize(plan));
            cmd.ExecuteNonQuery();
        }
        var db = new Archive(data.Paths);
        Assert.Equal(10L,db.State("a").LastId);
        Assert.Equal("[10]",Assert.Single(db.Page("a",null)).Payload);
        db.SetActive(plan with {Id="b"});
        Assert.Equal(2,db.List(true).Count);
    }

    [Fact]
    public void MultipleSourcesKeepIndependentCursorsAndPauseDoesNotAffectOthers()
    {
        using var data = new TempAppData();
        var db = new Archive(data.Paths);
        var first = Plan with { Cursor="ID" };
        var second = first with { Id="b" };
        db.SetActive(first);
        db.SetActive(second);
        db.Commit(first,db.State("a"),["[10]"],10,T);
        db.Commit(second,db.State("b"),["[20]"],20,T);
        Assert.Equal(2,db.List(true).Count);
        db.Pause("a");
        Assert.Equal("b",Assert.Single(db.List(true)).Id);
        var restarted = new Archive(data.Paths);
        Assert.Equal(10L,restarted.State("a").LastId);
        Assert.Equal(20L,restarted.State("b").LastId);
        Assert.Single(restarted.Page("a",null));
        Assert.Single(restarted.Page("b",null));
    }

    [Fact]
    public void InFlightReadCannotCommitAfterPauseAndResume()
    {
        using var data = new TempAppData();
        var db = new Archive(data.Paths);
        db.SetActive(Plan);
        var prior = db.State("a");
        db.Pause("a");
        db.SetActive(Plan);
        db.Commit(Plan,prior,["[1]"],null,T);
        Assert.Empty(db.Page("a",null));
        db.Commit(Plan,db.State("a"),["[2]"],null,T);
        Assert.Equal("[2]",Assert.Single(db.Page("a",null)).Payload);
    }

    [Fact]
    public void CapacityIsBoundedAndRestartPreservesActiveProfiles()
    {
        using var data = new TempAppData();
        var db = new Archive(data.Paths);
        for(var i=0;i<Archive.MaxActive;i++) db.SetActive(Plan with {Id=i.ToString()});
        Assert.Throws<PlantReport.Server.Explorer.ExplorerException>(()=>db.SetActive(Plan with {Id="extra"}));
        db.SetActive(Plan with {Id="0"});
        Assert.Equal(Archive.MaxActive,new Archive(data.Paths).List(true).Count);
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
    public void TimestampSelectionUsesOnlyUnambiguousMetadataOrExplicitChoice()
    {
        var time = new PlantReport.Server.Explorer.ColumnEntry("LogTime",1,"datetime2","datetime2",false,false,null,null,null,"datetime");
        var other = time with {Name="AlarmTime",Ordinal=2};
        Assert.Equal("LogTime",HistoryReader.ResolveTimestamp([time],null));
        Assert.Equal("AlarmTime",HistoryReader.ResolveTimestamp([time,other],"AlarmTime"));
        Assert.Throws<PlantReport.Server.Explorer.ExplorerException>(()=>HistoryReader.ResolveTimestamp([time,other],null));
        Assert.Throws<PlantReport.Server.Explorer.ExplorerException>(()=>HistoryReader.ResolveTimestamp([time],"Missing"));
    }

    [Fact]
    public void LatestQueryReadsCurrentRowRatherThanArchiveCursor()
    {
        Assert.EndsWith("ORDER BY [ID] DESC",HistoryReader.LatestQuery(Plan with {Cursor="ID"}));
        Assert.EndsWith("ORDER BY [LogTime] DESC",HistoryReader.LatestQuery(Plan));
        Assert.Contains("TOP (1)",HistoryReader.LatestQuery(Plan));
    }

    [Fact]
    public void OfflineArchiveReportPreservesSourceValuesAndUsesObservationRange()
    {
        using var data = new TempAppData();
        var db = new Archive(data.Paths);
        var plan = Plan with { Fields=[new Field("LogTime","datetime","datetime"),new Field("Reading","decimal","number")] };
        db.SetActive(plan);
        db.Commit(plan,db.State("a"),["[\"2024-03-20T09:16:28.733\",\"123456789012345.123\"]"],null,T);
        db.Pause("a");
        var report = ArchiveReport.Build(db,plan,new("xlsx",T.AddSeconds(-1),T.AddSeconds(1),["LogTime","Reading"]));
        var row = Assert.Single(report.Rows);
        Assert.Equal("2024-03-20T09:16:28.733",row[1]);
        Assert.Equal("123456789012345.123",row[2]);
        Assert.Empty(ArchiveReport.Build(db,plan,new("xlsx",T.AddSeconds(1),T.AddSeconds(2),["Reading"])).Rows);
        Assert.Throws<PlantReport.Server.Explorer.ExplorerException>(()=>ArchiveReport.Build(db,plan,new("pdf",T.AddSeconds(-1),T.AddSeconds(1),["Missing"])));
    }

    [Fact]
    public void OperatorPreviewUsesExportColumnsAndRangeAndLimitsOnlyPreview()
    {
        using var data = new TempAppData();
        var db = new Archive(data.Paths);
        var names = Enumerable.Range(1,9).Select(i=>$"BARREL_{i}").ToArray();
        var plan = Plan with { Fields=[new Field("LogTime","datetime","datetime"),
            ..names.Select(n=>new Field(n,"float","number"))] };
        db.SetActive(plan);
        string Payload(int n) => System.Text.Json.JsonSerializer.Serialize(new object[] { "2024-03-20T09:16:28.733",
            n, n+1, n+2, n+3, n+4, n+5, n+6, n+7, n+8 });
        db.Commit(plan,db.State("a"),Enumerable.Range(1,60).Select(Payload).ToList(),null,T);
        db.Commit(plan,db.State("a"),[Payload(999)],null,T.AddMinutes(1));
        var request = new ArchiveExportRequest("xlsx",T,T.AddMinutes(1),["LogTime",..names]);
        var preview = ArchiveReport.Build(db,plan,request,preview:true);
        var excel = ArchiveReport.Build(db,plan,request);
        var pdf = ArchiveReport.Build(db,plan,request with { Format = "pdf" });
        Assert.Equal(50,preview.Rows.Count);
        Assert.Equal(60,excel.Rows.Count);
        Assert.Equal(60,pdf.Rows.Count);
        Assert.Equal(excel.Columns.Select(c=>c.Name),preview.Columns.Select(c=>c.Name));
        Assert.Equal(excel.Rows[49],preview.Rows[49]);
        Assert.Equal("BARREL_9",pdf.Columns.Last().Title);
        Assert.Equal(68L,pdf.Rows.Last().Last());
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var context = new ExportContext(new ReportRequest { Database = pdf.Database, Kind = ReportKind.DataLog },
            pdf, "Fixture", "Operator", T.UtcDateTime, false, "1.0");
        var rendered = PdfExporter.Render(context);
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(rendered.AsSpan(0,5)));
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
