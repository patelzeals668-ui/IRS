using System.Globalization;
using Dapper;
using Microsoft.AspNetCore.Identity;
using PlantReport.Server.Data;

namespace PlantReport.Server.Auth;

public sealed class AppUser
{
    public long Id { get; init; }
    public string UserName { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Role { get; init; } = "";
    public bool IsDisabled { get; init; }
    public int FailedLogins { get; init; }
    public string? LockoutUntilUtc { get; init; }
    public string CreatedUtc { get; init; } = "";
    public string? LastLoginUtc { get; init; }
    public string PasswordHash { get; init; } = "";
}

public enum LoginOutcome { Success, InvalidCredentials, LockedOut, Disabled }

public sealed class UserStore(AppDb db)
{
    public const int MinPasswordLength = 8;
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    private static readonly PasswordHasher<string> Hasher = new();

    public int Count(bool activeOnly = false)
    {
        using var conn = db.Open();
        return conn.QuerySingle<int>(activeOnly ? "SELECT COUNT(*) FROM Users WHERE IsDisabled = 0" : "SELECT COUNT(*) FROM Users");
    }

    public IReadOnlyList<AppUser> List()
    {
        using var conn = db.Open();
        return conn.Query<AppUser>("SELECT Id, UserName, DisplayName, Role, IsDisabled, FailedLogins, LockoutUntilUtc, CreatedUtc, LastLoginUtc FROM Users ORDER BY UserName").ToList();
    }

    public AppUser? Find(string userName)
    {
        using var conn = db.Open();
        return conn.QuerySingleOrDefault<AppUser>(
            "SELECT Id, UserName, DisplayName, Role, IsDisabled, FailedLogins, LockoutUntilUtc, CreatedUtc, LastLoginUtc FROM Users WHERE UserName = @userName",
            new { userName });
    }

    public AppUser? Find(long id)
    {
        using var conn = db.Open();
        return conn.QuerySingleOrDefault<AppUser>(
            "SELECT Id, UserName, DisplayName, Role, IsDisabled, FailedLogins, LockoutUntilUtc, CreatedUtc, LastLoginUtc FROM Users WHERE Id = @id",
            new { id });
    }

    public static string? ValidatePassword(string? password) =>
        string.IsNullOrEmpty(password) || password.Length < MinPasswordLength
            ? $"Password must be at least {MinPasswordLength} characters."
            : null;

    public AppUser Create(string userName, string displayName, string role, string password)
    {
        using var conn = db.Open();
        var id = conn.QuerySingle<long>("""
            INSERT INTO Users (UserName, DisplayName, Role, PasswordHash, CreatedUtc)
            VALUES (@userName, @displayName, @role, @hash, @now);
            SELECT last_insert_rowid();
            """, new { userName, displayName, role, hash = Hasher.HashPassword(userName, password), now = Now() });
        return Find(id)!;
    }

    public void Update(long id, string displayName, string role, bool isDisabled)
    {
        using var conn = db.Open();
        conn.Execute("UPDATE Users SET DisplayName = @displayName, Role = @role, IsDisabled = @isDisabled WHERE Id = @id",
            new { id, displayName, role, isDisabled });
    }

    public void SetPassword(long id, string password)
    {
        var user = Find(id) ?? throw new InvalidOperationException("User not found.");
        using var conn = db.Open();
        conn.Execute("UPDATE Users SET PasswordHash = @hash, FailedLogins = 0, LockoutUntilUtc = NULL WHERE Id = @id",
            new { id, hash = Hasher.HashPassword(user.UserName, password) });
    }

    public (LoginOutcome Outcome, AppUser? User) CheckLogin(string userName, string password)
    {
        using var conn = db.Open();
        var u = conn.QuerySingleOrDefault<AppUser>(
            "SELECT Id, UserName, PasswordHash, IsDisabled, FailedLogins, LockoutUntilUtc FROM Users WHERE UserName = @userName", new { userName });
        if (u is null)
        {
            Hasher.HashPassword(userName, password); // equalize timing for unknown users
            return (LoginOutcome.InvalidCredentials, null);
        }
        if (u.IsDisabled)
            return (LoginOutcome.Disabled, null);
        if (u.LockoutUntilUtc is { } lockout && DateTime.Parse(lockout, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind) > DateTime.UtcNow)
            return (LoginOutcome.LockedOut, null);

        var result = Hasher.VerifyHashedPassword(u.UserName, u.PasswordHash, password);
        if (result == PasswordVerificationResult.Failed)
        {
            var failed = u.FailedLogins + 1;
            var lockUntil = failed >= MaxFailedLogins ? DateTime.UtcNow.Add(LockoutDuration).ToString("O", CultureInfo.InvariantCulture) : null;
            conn.Execute("UPDATE Users SET FailedLogins = @failed, LockoutUntilUtc = @lockUntil WHERE Id = @id",
                new { id = u.Id, failed = lockUntil is null ? failed : 0, lockUntil });
            return (lockUntil is null ? LoginOutcome.InvalidCredentials : LoginOutcome.LockedOut, null);
        }

        var newHash = result == PasswordVerificationResult.SuccessRehashNeeded ? Hasher.HashPassword(u.UserName, password) : u.PasswordHash;
        conn.Execute("UPDATE Users SET FailedLogins = 0, LockoutUntilUtc = NULL, LastLoginUtc = @now, PasswordHash = @newHash WHERE Id = @id",
            new { id = u.Id, now = Now(), newHash });
        return (LoginOutcome.Success, Find(u.Id));
    }

    private static string Now() => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
}
