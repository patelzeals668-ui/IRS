using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using PlantReport.Server.Data;

namespace PlantReport.Server.Audit;

public sealed record AuditEvent(long Id, string TsUtc, string UserName, string Action, string Details, string? ClientIp, string PrevHash, string Hash);

public sealed record AuditVerifyResult(bool Valid, long Checked, long? FirstBrokenId);

/// <summary>Append-only, hash-chained audit trail of actions performed in this application.</summary>
public sealed class AuditTrail(AppDb db)
{
    private const string Genesis = "GENESIS";
    private static readonly Lock AppendLock = new();

    public void Write(string userName, string action, string details, string? clientIp = null)
    {
        lock (AppendLock)
        {
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var last = conn.QuerySingleOrDefault<AuditEvent>(
                "SELECT Id, TsUtc, UserName, Action, Details, ClientIp, PrevHash, Hash FROM AuditEvents ORDER BY Id DESC LIMIT 1", transaction: tx);
            var id = (last?.Id ?? 0) + 1;
            var prev = last?.Hash ?? Genesis;
            var ts = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            var hash = ComputeHash(id, ts, userName, action, details, clientIp, prev);
            conn.Execute("""
                INSERT INTO AuditEvents (Id, TsUtc, UserName, Action, Details, ClientIp, PrevHash, Hash)
                VALUES (@id, @ts, @userName, @action, @details, @clientIp, @prev, @hash)
                """, new { id, ts, userName, action, details, clientIp, prev, hash }, tx);
            tx.Commit();
        }
    }

    public (IReadOnlyList<AuditEvent> Rows, long Total) Query(DateTime? fromUtc, DateTime? toUtc, string? user, string? action, string? search, int page, int pageSize)
    {
        var where = new List<string>();
        var p = new DynamicParameters();
        if (fromUtc is { } f) { where.Add("TsUtc >= @from"); p.Add("from", f.ToString("O", CultureInfo.InvariantCulture)); }
        if (toUtc is { } t) { where.Add("TsUtc < @to"); p.Add("to", t.ToString("O", CultureInfo.InvariantCulture)); }
        if (!string.IsNullOrWhiteSpace(user)) { where.Add("UserName = @user COLLATE NOCASE"); p.Add("user", user); }
        if (!string.IsNullOrWhiteSpace(action)) { where.Add("Action = @action"); p.Add("action", action); }
        if (!string.IsNullOrWhiteSpace(search)) { where.Add("(Details LIKE @search OR Action LIKE @search)"); p.Add("search", $"%{search}%"); }
        var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "";
        p.Add("limit", pageSize);
        p.Add("offset", Math.Max(0, page - 1) * pageSize);

        using var conn = db.Open();
        var total = conn.QuerySingle<long>($"SELECT COUNT(*) FROM AuditEvents {whereSql}", p);
        var rows = conn.Query<AuditEvent>(
            $"SELECT Id, TsUtc, UserName, Action, Details, ClientIp, PrevHash, Hash FROM AuditEvents {whereSql} ORDER BY Id DESC LIMIT @limit OFFSET @offset", p).ToList();
        return (rows, total);
    }

    public AuditVerifyResult Verify()
    {
        using var conn = db.Open();
        var prev = Genesis;
        long count = 0, expectedId = 1;
        foreach (var e in conn.Query<AuditEvent>("SELECT Id, TsUtc, UserName, Action, Details, ClientIp, PrevHash, Hash FROM AuditEvents ORDER BY Id", buffered: false))
        {
            count++;
            if (e.Id != expectedId || e.PrevHash != prev ||
                e.Hash != ComputeHash(e.Id, e.TsUtc, e.UserName, e.Action, e.Details, e.ClientIp, e.PrevHash))
                return new AuditVerifyResult(false, count, e.Id);
            prev = e.Hash;
            expectedId++;
        }
        return new AuditVerifyResult(true, count, null);
    }

    private static string ComputeHash(long id, string ts, string user, string action, string details, string? ip, string prev)
    {
        var canonical = string.Join('\u001f', id.ToString(CultureInfo.InvariantCulture), ts, user, action, details, ip ?? "", prev);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
