using PlantReport.Licensing;
using PlantReport.Server.Licensing;

namespace PlantReport.Tests;

public class LicenseServiceTests
{
    private const string Machine = "1111-2222-3333-4444";
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);

    private static (TempAppData Data, LicenseService Service, ManualTimeProvider Clock, string PrivateKey) Create()
    {
        var (priv, pub) = LicenseCodec.GenerateKeyPair();
        var data = new TempAppData(new() { ["PlantReport:LicensePublicKeyPem"] = pub, ["PlantReport:MachineCodeOverride"] = Machine });
        var clock = new ManualTimeProvider(Start);
        return (data, new LicenseService(data.Settings, data.Paths, data.Config, clock), clock, priv);
    }

    private static string Issue(string priv, string machine = Machine, DateTimeOffset? expires = null) => LicenseCodec.Sign(new LicenseInfo
    {
        LicenseId = "L-42", Customer = "Acme", MachineCode = machine, MaxUsers = 20, IssuedUtc = Start, ExpiresUtc = expires,
    }, priv);

    [Fact]
    public void TrialRunsFortyFiveDaysThenBecomesReadOnly()
    {
        var (data, svc, clock, _) = Create();
        using var _d = data;
        var s = svc.GetStatus();
        Assert.Equal(LicenseMode.Trial, s.Mode);
        Assert.False(s.ReadOnly);
        Assert.Equal(45, s.DaysRemaining);

        clock.Advance(TimeSpan.FromDays(45) - TimeSpan.FromTicks(1));
        Assert.Equal(LicenseMode.Trial, svc.GetStatus().Mode);

        clock.Advance(TimeSpan.FromTicks(1));
        var expired = svc.GetStatus();
        Assert.Equal(LicenseMode.Expired, expired.Mode);
        Assert.True(expired.ReadOnly);
    }

    [Fact]
    public void UpgradePreservesOriginalStartAndExtendsOldTrial()
    {
        var (data, svc, _, _) = Create();
        using var scope = data;
        var original = Start.AddDays(-31);
        data.Settings.Set("license.firstRunUtc", original.ToString("O"));
        var status = svc.GetStatus();
        Assert.Equal(original, status.TrialStartedUtc);
        Assert.Equal(14, status.DaysRemaining);
        Assert.Equal(original.AddDays(45), status.ExpiresUtc);
    }

    [Fact]
    public void DeletingSettingsDoesNotResetTrial()
    {
        var (data, svc, clock, _) = Create();
        using var _d = data;
        svc.GetStatus();
        clock.Advance(TimeSpan.FromDays(46));
        using (var conn = data.Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM Settings";
            cmd.ExecuteNonQuery();
        }
        Assert.Equal(LicenseMode.Expired, svc.GetStatus().Mode);
    }

    [Fact]
    public void SettingClockBackMakesTrialReadOnly()
    {
        var (data, svc, clock, _) = Create();
        using var _d = data;
        clock.Advance(TimeSpan.FromDays(10));
        svc.GetStatus();
        clock.Advance(TimeSpan.FromDays(-5));
        Assert.True(svc.GetStatus().ReadOnly);
    }

    [Fact]
    public void ValidLicenseIsInstalled()
    {
        var (data, svc, clock, priv) = Create();
        using var _d = data;
        var s = svc.Install(Issue(priv, expires: Start.AddDays(365)));
        Assert.Equal(LicenseMode.Licensed, s.Mode);
        Assert.Equal(20, s.MaxUsers);
        clock.Advance(TimeSpan.FromDays(100));
        Assert.Equal(LicenseMode.Licensed, svc.GetStatus().Mode);
        clock.Advance(TimeSpan.FromDays(300));
        Assert.True(svc.GetStatus().ReadOnly);
    }

    [Fact]
    public void WildcardLicenseWorksOnAnyMachine()
    {
        var (data, svc, _, priv) = Create();
        using var _d = data;
        Assert.Equal(LicenseMode.Licensed, svc.Install(Issue(priv, machine: "*")).Mode);
    }

    [Fact]
    public void LicenseForOtherMachineIsRejected()
    {
        var (data, svc, _, priv) = Create();
        using var _d = data;
        Assert.Throws<LicenseException>(() => svc.Install(Issue(priv, machine: "9999-9999-9999-9999")));
        Assert.Equal(LicenseMode.Trial, svc.GetStatus().Mode);
    }

    [Fact]
    public void ExpiredLicenseIsRejectedOnInstall()
    {
        var (data, svc, _, priv) = Create();
        using var _d = data;
        Assert.Throws<LicenseException>(() => svc.Install(Issue(priv, expires: Start.AddDays(-1))));
    }
}
