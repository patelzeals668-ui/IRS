using Microsoft.Data.Sqlite;
using PlantReport.Server.Explorer;
using PlantReport.Server.History;

namespace PlantReport.Tests;

public class MachineTimeTests
{
    private static readonly Profile Plan = new("a","admin","server",
        new SourceSelection("id","Fixture","dbo","Machine","LogTime"),
        [new Field("LogTime","datetime2","datetime"), new Field("Reading","int","number")],"Reading");

    [Fact]
    public void MachineTimeIncludesDuplicateAndFractionalStampsAndNeverUsesArchiveTime()
    {
        using var data = new TempAppData();
        var db = new Archive(data.Paths);
        var archived = DateTimeOffset.Parse("2040-01-01T00:00:00Z",System.Globalization.CultureInfo.InvariantCulture);
        db.SetActive(Plan);
        db.Commit(Plan,db.State("a"),
        [
            "[\"2025-10-26T02:00:00.5000000+02:00\",101]",
            "[\"2025-10-26T02:00:00.5000000+01:00\",102]",
            "[\"2025-10-26T02:00:01\",103]",
            "[\"2025-10-26T01:59:59.9999999\",104]",
            "[null,105]",
            "[\"2025-02-30T02:00:00\",106]",
        ],106,archived);

        var request = new ArchiveExportRequest("xlsx",null,null,["Reading"],"machine",
            "2025-10-26T02:00:00.5000000","2025-10-26T02:00:01");
        var preview = ArchiveReport.Build(db,Plan,request,preview:true);
        var pdf = ArchiveReport.Build(db,Plan,request with { Format="pdf" });
        Assert.Equal(new[] {"__archive_utc","LogTime","Reading"},preview.Columns.Select(c=>c.Name));
        Assert.Equal(new long[] {101L,102L},pdf.Rows.Select(row=>Assert.IsType<long>(row[2])));
        Assert.Equal(pdf.Rows.Select(row=>row[2]),preview.Rows.Select(row=>row[2]));
        Assert.Equal("2025-10-26T02:00:00.5000000+02:00",pdf.Rows[0][1]);
        Assert.Equal(2L,pdf.InvalidMachineTimestampsInArchive);
        Assert.Equal(6,ArchiveReport.Build(db,Plan,new("xlsx",archived.AddSeconds(-1),archived.AddSeconds(1),["Reading"],"archive")).Rows.Count);
    }

    [Fact]
    public void LegacyRowsAreIndexedWithoutChangingTheirPayload()
    {
        using var data = new TempAppData();
        var db = new Archive(data.Paths);
        db.SetActive(Plan);
        using (var legacy = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=Path.Combine(data.Paths.DataDir,"history.db")}.ToString()))
        {
            legacy.Open();
            using var cmd = legacy.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Samples(Profile,Observed,Payload) VALUES('a','2040-01-01T00:00:00.0000000+00:00','["2024-01-01T00:00:00",12]');
                """;
            cmd.ExecuteNonQuery();
        }
        var request = new ArchiveExportRequest("xlsx",null,null,["Reading"],"machine",
            "2024-01-01T00:00:00","2024-01-01T00:00:01");
        var result = ArchiveReport.Build(new Archive(data.Paths),Plan,request);
        Assert.Equal(12L,Assert.Single(result.Rows)[2]);
        Assert.Equal(0L,result.InvalidMachineTimestampsInArchive);
    }

    [Fact]
    public void MachineFilterRejectsAmbiguousRequestDateAndOffset()
    {
        var request = new ArchiveExportRequest("xlsx",null,null,["Reading"],"machine",
            "2024-01-01T00:00:00","2024-01-02T00:00:00");
        Assert.Equal(DateTimeKind.Unspecified,ArchiveReport.Range(request).From.Kind);
        Assert.Throws<ExplorerException>(()=>ArchiveReport.Range(request with { From=DateTimeOffset.UtcNow }));
        Assert.Throws<ExplorerException>(()=>ArchiveReport.Range(request with { MachineFrom="2024-01-01T00:00:00+02:00" }));
        Assert.Throws<ExplorerException>(()=>ArchiveReport.Range(request with { MachineFrom="2024-02-30T00:00:00" }));
        Assert.Throws<ExplorerException>(()=>ArchiveReport.Range(request with { MachineTo=request.MachineFrom }));
        Assert.Throws<ExplorerException>(()=>ArchiveReport.Range(request with { MachineTo="2023-12-31T00:00:00" }));
    }

    [Fact]
    public void MultiMonthMachineRangeUsesHistoricalTimestampsForPreviewAndExports()
    {
        using var data = new TempAppData();
        var db = new Archive(data.Paths);
        var archived = DateTimeOffset.Parse("2026-12-15T00:00:00Z",System.Globalization.CultureInfo.InvariantCulture);
        db.SetActive(Plan);
        db.Commit(Plan,db.State("a"),
        [
            "[\"2023-10-31T23:59:59\",1]",
            "[\"2023-11-01T00:00:00\",2]",
            "[\"2023-12-31T23:59:59\",3]",
            "[\"2024-01-01T00:00:00\",4]",
        ],4,archived);
        var request = new ArchiveExportRequest("xlsx",null,null,["Reading"],"machine",
            "2023-11-01T00:00:00","2024-01-01T00:00:00");
        Assert.Equal(new long[] {2,3},ArchiveReport.Build(db,Plan,request,preview:true).Rows.Select(r=>Assert.IsType<long>(r[2])));
        Assert.Equal(new long[] {2,3},ArchiveReport.Build(db,Plan,request).Rows.Select(r=>Assert.IsType<long>(r[2])));
        Assert.Equal(new long[] {2,3},ArchiveReport.Build(db,Plan,request with { Format="pdf" }).Rows.Select(r=>Assert.IsType<long>(r[2])));
        Assert.Empty(ArchiveReport.Build(db,Plan,new("xlsx",new DateTimeOffset(2023,11,1,0,0,0,TimeSpan.Zero),
            new DateTimeOffset(2024,1,1,0,0,0,TimeSpan.Zero),["Reading"],"archive")).Rows);
    }
}
