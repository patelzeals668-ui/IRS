using System.Globalization;
using PlantReport.Licensing;
using PlantReport.Server.Data;

namespace PlantReport.Server.Licensing;

public enum LicenseMode { Trial, Licensed, Expired }

public sealed record LicenseStatus(
    LicenseMode Mode,
    bool ReadOnly,
    int? DaysRemaining,
    string? Customer,
    string? Edition,
    string? LicenseId,
    int MaxUsers,
    DateTimeOffset? ExpiresUtc,
    string MachineCode,
    string Message, DateTimeOffset? TrialStartedUtc = null);

/// <summary>
/// Trial: 45 days from initial setup, with Excel exports marked as trial. Licensed: a signed license key bound to this machine.
/// When a trial or license expires the app becomes read-only (on-screen preview still works); it never locks users out.
/// </summary>
public sealed class LicenseService(SettingsStore settings, AppPaths paths, IConfiguration config, TimeProvider time)
{
    public const int TrialDays = 45;
    public const int TrialMaxUsers = 5;
    private const string FirstRunKey = "license.firstRunUtc";
    private const string LastSeenKey = "license.lastSeenUtc";
    private const string LicenseKey = "license.key";
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromHours(2);

    private string PublicKeyPem => config["PlantReport:LicensePublicKeyPem"] is { Length: > 0 } pem ? pem : LicenseCodec.EmbeddedPublicKeyPem();

    public string MachineCode => config["PlantReport:MachineCodeOverride"] is { Length: > 0 } code ? code : PlantReport.Licensing.MachineCode.Current();

    public LicenseStatus GetStatus()
    {
        var now = time.GetUtcNow();
        var clockTampered = TouchLastSeen(now);

        var key = settings.Get(LicenseKey);
        if (key is not null)
        {
            try
            {
                return Evaluate(LicenseCodec.Verify(key, PublicKeyPem), now, clockTampered);
            }
            catch (LicenseException ex)
            {
                return Expired(null, $"Installed license is invalid: {ex.Message}");
            }
        }

        var firstRun = FirstRunUtc(now);
        var trialEnd = firstRun.AddDays(TrialDays);
        if (clockTampered)
            return Expired(null, "The system clock appears to have been set back. Install a license to continue.");
        if (now >= trialEnd)
            return Expired(null, $"The {TrialDays}-day trial has ended. The application is read-only until a license is installed.")
                with { TrialStartedUtc = firstRun, ExpiresUtc = trialEnd };
        var days = (int)Math.Ceiling((trialEnd - now).TotalDays);
        return new LicenseStatus(LicenseMode.Trial, false, days, null, "Trial", null, TrialMaxUsers, trialEnd, MachineCode,
            $"Trial version: {days} day(s) remaining.", firstRun);
    }

    /// <exception cref="LicenseException">The key is invalid, for another machine, or already expired.</exception>
    public LicenseStatus Install(string licenseKey)
    {
        var info = LicenseCodec.Verify(licenseKey, PublicKeyPem);
        var status = Evaluate(info, time.GetUtcNow(), clockTampered: false);
        if (status.Mode != LicenseMode.Licensed)
            throw new LicenseException(status.Message);
        settings.Set(LicenseKey, licenseKey.Trim());
        return status;
    }

    private LicenseStatus Evaluate(LicenseInfo info, DateTimeOffset now, bool clockTampered)
    {
        if (info.MachineCode != "*" && !string.Equals(info.MachineCode, MachineCode, StringComparison.OrdinalIgnoreCase))
            return Expired(info, $"This license is for machine {info.MachineCode}, but this machine is {MachineCode}.");
        if (clockTampered)
            return Expired(info, "The system clock appears to have been set back. Correct the clock to continue.");
        if (info.ExpiresUtc is { } exp && now >= exp)
            return Expired(info, $"The license expired on {exp:yyyy-MM-dd}. The application is read-only until it is renewed.");

        int? days = info.ExpiresUtc is { } e ? (int)Math.Ceiling((e - now).TotalDays) : null;
        var message = days is { } d ? $"Licensed to {info.Customer}. {d} day(s) remaining." : $"Licensed to {info.Customer}.";
        return new LicenseStatus(LicenseMode.Licensed, false, days, info.Customer, info.Edition, info.LicenseId, info.MaxUsers,
            info.ExpiresUtc, MachineCode, message);
    }

    private LicenseStatus Expired(LicenseInfo? info, string message) =>
        new(LicenseMode.Expired, true, 0, info?.Customer, info?.Edition, info?.LicenseId, info?.MaxUsers ?? TrialMaxUsers,
            info?.ExpiresUtc, MachineCode, message);

    private DateTimeOffset FirstRunUtc(DateTimeOffset now)
    {
        // Stored both in the app database and in a marker file; the earliest wins so deleting one does not reset the trial.
        var marker = Path.Combine(paths.DataDir, ".install");
        var candidates = new List<DateTimeOffset>();
        if (Parse(settings.Get(FirstRunKey)) is { } fromDb) candidates.Add(fromDb);
        if (File.Exists(marker) && Parse(File.ReadAllText(marker).Trim()) is { } fromFile) candidates.Add(fromFile);
        var first = candidates.Count > 0 ? candidates.Min() : now;
        var text = first.ToString("O", CultureInfo.InvariantCulture);
        if (settings.Get(FirstRunKey) != text) settings.Set(FirstRunKey, text);
        if (!File.Exists(marker))
            File.WriteAllText(marker, text);
        return first;
    }

    private bool TouchLastSeen(DateTimeOffset now)
    {
        var lastSeen = Parse(settings.Get(LastSeenKey));
        if (lastSeen is { } ls && now < ls - ClockTolerance)
            return true;
        if (lastSeen is null || now > lastSeen.Value.AddMinutes(1))
            settings.Set(LastSeenKey, now.ToString("O", CultureInfo.InvariantCulture));
        return false;
    }

    private static DateTimeOffset? Parse(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var v) ? v : null;
}
