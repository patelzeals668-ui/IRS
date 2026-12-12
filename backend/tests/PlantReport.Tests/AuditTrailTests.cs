using PlantReport.Server.Audit;

namespace PlantReport.Tests;

public class AuditTrailTests
{
    [Fact]
    public void ChainVerifiesWhenUntouched()
    {
        using var data = new TempAppData();
        var audit = new AuditTrail(data.Db);
        for (var i = 0; i < 10; i++) audit.Write("admin", "Test.Event", $"event {i}", "127.0.0.1");
        var result = audit.Verify();
        Assert.True(result.Valid);
        Assert.Equal(10, result.Checked);
    }

    [Fact]
    public void UpdatesAndDeletesAreBlocked()
    {
        using var data = new TempAppData();
        var audit = new AuditTrail(data.Db);
        audit.Write("admin", "Test.Event", "original");
        using var conn = data.Db.Open();
        foreach (var sql in new[] { "UPDATE AuditEvents SET Details = 'x'", "DELETE FROM AuditEvents" })
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            Assert.ThrowsAny<Exception>(() => cmd.ExecuteNonQuery());
        }
    }

    [Fact]
    public void TamperingIsDetected()
    {
        using var data = new TempAppData();
        var audit = new AuditTrail(data.Db);
        for (var i = 0; i < 5; i++) audit.Write("admin", "Test.Event", $"event {i}");
        using (var conn = data.Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            // Simulate an attacker with file access who bypasses the triggers.
            cmd.CommandText = "DROP TRIGGER AuditEvents_NoUpdate; " +
                              "UPDATE AuditEvents SET Details = 'forged' WHERE Id = 3";
            cmd.ExecuteNonQuery();
        }
        var result = audit.Verify();
        Assert.False(result.Valid);
        Assert.Equal(3, result.FirstBrokenId);
    }

    [Fact]
    public void QueryFiltersByUserAndAction()
    {
        using var data = new TempAppData();
        var audit = new AuditTrail(data.Db);
        audit.Write("alice", "Report.Exported", "a");
        audit.Write("bob", "User.Created", "b");
        audit.Write("alice", "User.Created", "c");
        Assert.Equal(2, audit.Query(null, null, "alice", null, null, 1, 10).Total);
        Assert.Equal(2, audit.Query(null, null, null, "User.Created", null, 1, 10).Total);
    }
}
