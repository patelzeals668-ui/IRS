using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using PlantReport.Server.Audit;
using PlantReport.Server.Auth;
using PlantReport.Server.Data;

namespace PlantReport.Server.Endpoints;

public static class AuthEndpoints
{
    public sealed record LoginRequest(string UserName, string Password);
    public sealed record SetupRequest(string UserName, string DisplayName, string Password, string? SiteName);
    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/setup/status", (UserStore users, HttpContext ctx) =>
            Results.Ok(new { needsSetup = users.Count() == 0, isLocal = IsLocal(ctx) }));

        app.MapPost("/api/setup", async (SetupRequest req, UserStore users, SettingsStore settings, AuditTrail audit, HttpContext ctx) =>
        {
            if (users.Count() > 0)
                return EndpointHelpers.Problem(409, "Setup has already been completed.");
            if (!IsLocal(ctx))
                return EndpointHelpers.Problem(403, "Initial setup must be completed from a browser on the server itself (http://localhost).");
            if (string.IsNullOrWhiteSpace(req.UserName))
                return EndpointHelpers.Problem(400, "User name is required.");
            if (UserStore.ValidatePassword(req.Password) is { } err)
                return EndpointHelpers.Problem(400, err);

            var user = users.Create(req.UserName.Trim(), string.IsNullOrWhiteSpace(req.DisplayName) ? req.UserName.Trim() : req.DisplayName.Trim(), Roles.Admin, req.Password);
            if (!string.IsNullOrWhiteSpace(req.SiteName))
                settings.Set(SettingsKeys.SiteName, req.SiteName.Trim());
            audit.Write(user.UserName, "Setup.Completed", $"Initial administrator '{user.UserName}' created.", ctx.ClientIp());
            await SignIn(ctx, user);
            ctx.RequestServices.GetRequiredService<PlantReport.Server.Licensing.LicenseService>().GetStatus();
            return Results.Ok(ToDto(user));
        });

        app.MapPost("/api/auth/login", async (LoginRequest req, UserStore users, AuditTrail audit, HttpContext ctx) =>
        {
            var (outcome, user) = users.CheckLogin(req.UserName?.Trim() ?? "", req.Password ?? "");
            if (outcome != LoginOutcome.Success || user is null)
            {
                audit.Write(req.UserName ?? "", "Login.Failed", $"Login failed: {outcome}.", ctx.ClientIp());
                return EndpointHelpers.Problem(401, outcome switch
                {
                    LoginOutcome.LockedOut => $"Account is locked after {UserStore.MaxFailedLogins} failed attempts. Try again in {UserStore.LockoutDuration.TotalMinutes:0} minutes.",
                    LoginOutcome.Disabled => "Account is disabled.",
                    _ => "Invalid user name or password.",
                });
            }
            await SignIn(ctx, user);
            ctx.RequestServices.GetRequiredService<PlantReport.Server.Licensing.LicenseService>().GetStatus();
            audit.Write(user.UserName, "Login.Succeeded", "User logged in.", ctx.ClientIp());
            return Results.Ok(ToDto(user));
        });

        app.MapPost("/api/auth/logout", async (HttpContext ctx, AuditTrail audit) =>
        {
            if (ctx.User.Identity?.IsAuthenticated == true)
                audit.Write(ctx.User.UserName(), "Logout", "User logged out.", ctx.ClientIp());
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        });

        app.MapGet("/api/auth/me", (ClaimsPrincipal principal, UserStore users) =>
            users.Find(principal.UserName()) is { } u ? Results.Ok(ToDto(u)) : Results.Unauthorized())
            .RequireAuthorization();

        app.MapPost("/api/auth/password", (ChangePasswordRequest req, ClaimsPrincipal principal, UserStore users, AuditTrail audit, HttpContext ctx) =>
        {
            var (outcome, user) = users.CheckLogin(principal.UserName(), req.CurrentPassword ?? "");
            if (outcome != LoginOutcome.Success || user is null)
                return EndpointHelpers.Problem(400, "Current password is incorrect.");
            if (UserStore.ValidatePassword(req.NewPassword) is { } err)
                return EndpointHelpers.Problem(400, err);
            users.SetPassword(user.Id, req.NewPassword);
            audit.Write(user.UserName, "User.PasswordChanged", "User changed own password.", ctx.ClientIp());
            return Results.NoContent();
        }).RequireAuthorization();
    }

    public static object ToDto(AppUser u) => new
    {
        u.Id, u.UserName, u.DisplayName, u.Role, u.IsDisabled, u.LastLoginUtc, u.CreatedUtc,
        IsLockedOut = u.LockoutUntilUtc is { } l && DateTime.Parse(l, null, System.Globalization.DateTimeStyles.RoundtripKind) > DateTime.UtcNow,
    };

    private static Task SignIn(HttpContext ctx, AppUser user)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, user.UserName),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim("display_name", user.DisplayName),
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        return ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
    }

    private static bool IsLocal(HttpContext ctx) =>
        ctx.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);
}
