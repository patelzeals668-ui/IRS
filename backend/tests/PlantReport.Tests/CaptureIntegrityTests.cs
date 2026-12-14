using PlantReport.Server.Explorer;
using PlantReport.Server.History;

namespace PlantReport.Tests;

public class CaptureIntegrityTests
{
    private static readonly Profile Plan = new("id","admin","sql",new("connection","Machine","dbo","Readings","LogTime"),
        [new("LogTime","datetime2","datetime"),new("RowId","bigint","number")],"RowId");

    [Fact]
    public void RejectsRestoreOrEmptySourceWithoutRewinding()
    {
        Assert.Throws<ExplorerException>(()=>CaptureIntegrity.VerifyCheckpoint(Plan,501,"[\"2026-01-01T09:00:00\",\"500\"]"));
        Assert.Throws<ExplorerException>(()=>CaptureIntegrity.VerifyCheckpoint(Plan,501,null));
        CaptureIntegrity.VerifyCheckpoint(Plan,501,"[\"2026-01-01T09:00:00\",\"501\"]");
        CaptureIntegrity.VerifyCheckpoint(Plan,501,"[\"2026-01-01T09:00:00\",502]");
        CaptureIntegrity.VerifyCheckpoint(Plan with { Cursor=null },501,null);
    }

    [Fact]
    public void RestartRetainsCheckpointAndReconcilesBurstAndDuplicateTimestamps()
    {
        using var data = new TempAppData();
        var first = new Archive(data.Paths);
        var now = DateTimeOffset.UtcNow;
        first.SetActive(Plan);
        string Payload(int n) => $"[\"2026-01-01T09:00:00\",{n}]";
        first.Commit(Plan,first.State(Plan.Id),[Payload(1)],1,now);
        var restarted = new Archive(data.Paths);
        Assert.Equal(1L,restarted.State(Plan.Id).LastId);
        var next = Enumerable.Range(2,500).Select(Payload).ToList();
        restarted.Commit(Plan,restarted.State(Plan.Id),next,501,now.AddSeconds(1));
        restarted.Commit(Plan,restarted.State(Plan.Id),[Payload(502),Payload(503)],503,now.AddSeconds(2));
        Assert.Equal(503L,restarted.State(Plan.Id).LastId);
        var rows = restarted.ExportRange(Plan.Id,now.AddSeconds(-1),now.AddSeconds(3),600);
        Assert.Equal(Enumerable.Range(1,503).Select(Payload),rows.Select(r=>r.Payload));
    }

    [Fact]
    public void CheckpointAndWindowModesReportDifferentRisk()
    {
        var old = Enumerable.Range(0,100).Select(i=>i.ToString()).ToArray();
        var current = Enumerable.Range(100,100).Select(i=>i.ToString()).ToList();
        var state = new Progress(null,System.Text.Json.JsonSerializer.Serialize(old),null,null,0);
        Assert.Contains("no overlap",CaptureIntegrity.PollMessage(Plan with { Cursor=null },state,current));
        Assert.Contains("checkpoint mode",CaptureIntegrity.PollMessage(Plan,state,current));
        Assert.Contains("Catching up",CaptureIntegrity.PollMessage(Plan,state,Enumerable.Repeat("sample",500).ToList()));
    }
}
