using PlantReport.Server.Reports;
using System.Security.Claims;
using PlantReport.Licensing;
using PlantReport.Server.Audit;
using PlantReport.Server.Auth;
using PlantReport.Server.Data;
using PlantReport.Server.Licensing;
using PlantReport.Server.Source;

namespace PlantReport.Server.Endpoints;

public static class AdminEndpoints
{
    public sealed record CreateUserRequest(string UserName, string DisplayName, string Role, string Password);
    public sealed record UpdateUserRequest(string DisplayName, string Role, bool IsDisabled);
    public sealed record ResetPasswordRequest(string Password);
    public sealed record SiteSettings(string SiteName);
    public sealed record InstallLicenseRequest(string LicenseKey);
    public sealed record SourceSettingsDto(string Server, SourceAuthMode AuthMode, string? UserName, string? Password, bool Encrypt,
        bool TrustServerCertificate, int CommandTimeoutSeconds);

    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        // Users
        app.MapGet("/api/users", (UserStore users) => Results.Ok(users.List().Select(AuthEndpoints.ToDto))).RequireAdmin();

        app.MapPost("/api/users", (CreateUserRequest req, UserStore users, LicenseService license, AuditTrail audit, ClaimsPrincipal me, HttpContext ctx) =>
        {
            if (string.IsNullOrWhiteSpace(req.UserName) || !Roles.IsValid(req.Role))
                return EndpointHelpers.Problem(400, "User name and a valid role (Admin or Viewer) are required.");
            if (UserStore.ValidatePassword(req.Password) is { } err)
                return EndpointHelpers.Problem(400, err);
            if (users.Find(req.UserName.Trim()) is not null)
                return EndpointHelpers.Problem(409, "A user with this name already exists.");
            var status = license.GetStatus();
            if (users.Count(activeOnly: true) >= status.MaxUsers)
                return EndpointHelpers.Problem(403, $"Your license allows {status.MaxUsers} active users.");
            var user = users.Create(req.UserName.Trim(), string.IsNullOrWhiteSpace(req.DisplayName) ? req.UserName.Trim() : req.DisplayName.Trim(), req.Role, req.Password);
            audit.Write(me.UserName(), "User.Created", $"User '{user.UserName}' created with role {user.Role}.", ctx.ClientIp());
            return Results.Ok(AuthEndpoints.ToDto(user));
        }).RequireAdmin().RequireWritable();

        app.MapPut("/api/users/{id:long}", (long id, UpdateUserRequest req, UserStore users, AuditTrail audit, ClaimsPrincipal me, HttpContext ctx) =>
        {
            var user = users.Find(id);
            if (user is null) return Results.NotFound();
            if (!Roles.IsValid(req.Role)) return EndpointHelpers.Problem(400, "Invalid role.");
            if (user.UserName.Equals(me.UserName(), StringComparison.OrdinalIgnoreCase) && (req.IsDisabled || req.Role != Roles.Admin))
                return EndpointHelpers.Problem(400, "You cannot disable or demote your own account.");
            users.Update(id, string.IsNullOrWhiteSpace(req.DisplayName) ? user.DisplayName : req.DisplayName.Trim(), req.Role, req.IsDisabled);
            var changes = new List<string>();
            if (user.Role != req.Role) changes.Add($"role {user.Role} -> {req.Role}");
            if (user.IsDisabled != req.IsDisabled) changes.Add(req.IsDisabled ? "disabled" : "enabled");
            if (user.DisplayName != req.DisplayName) changes.Add($"display name '{user.DisplayName}' -> '{req.DisplayName}'");
            audit.Write(me.UserName(), "User.Updated", $"User '{user.UserName}': {(changes.Count > 0 ? string.Join(", ", changes) : "no changes")}.", ctx.ClientIp());
            return Results.Ok(AuthEndpoints.ToDto(users.Find(id)!));
        }).RequireAdmin();

        app.MapPost("/api/users/{id:long}/password", (long id, ResetPasswordRequest req, UserStore users, AuditTrail audit, ClaimsPrincipal me, HttpContext ctx) =>
        {
            var user = users.Find(id);
            if (user is null) return Results.NotFound();
            if (UserStore.ValidatePassword(req.Password) is { } err) return EndpointHelpers.Problem(400, err);
            users.SetPassword(id, req.Password);
            audit.Write(me.UserName(), "User.PasswordReset", $"Password reset for '{user.UserName}'.", ctx.ClientIp());
            return Results.NoContent();
        }).RequireAdmin();

        // Application audit trail
        app.MapGet("/api/audit", (DateTime? from, DateTime? to, string? user, string? action, string? search, int? page, int? pageSize, AuditTrail audit) =>
        {
            var size = Math.Clamp(pageSize ?? 100, 1, 1000);
            var (rows, total) = audit.Query(from?.ToUniversalTime(), to?.ToUniversalTime(), user, action, search, page ?? 1, size);
            return Results.Ok(new { rows, total, page = page ?? 1, pageSize = size });
        }).RequireAdmin();

        app.MapGet("/api/audit/verify", (AuditTrail audit, ClaimsPrincipal me, HttpContext ctx) =>
        {
            var result = audit.Verify();
            audit.Write(me.UserName(), "Audit.Verified", result.Valid ? $"Audit chain verified ({result.Checked} events)." : $"Audit chain BROKEN at event {result.FirstBrokenId}.", ctx.ClientIp());
            return Results.Ok(result);
        }).RequireAdmin();

        app.MapGet("/api/settings/pdf-layout", (SettingsStore settings) => Results.Ok(PdfLayout.Load(settings)))
            .RequireAdmin();
        app.MapPut("/api/settings/pdf-layout", (PdfLayout layout, SettingsStore settings, AuditTrail audit, ClaimsPrincipal me, HttpContext ctx) =>
        {
            if (!layout.TryValidate(out var error)) return EndpointHelpers.Problem(400, error);
            layout.Save(settings);
            audit.Write(me.UserName(), "Settings.PdfLayoutChanged", "Updated the site's PDF layout.", ctx.ClientIp());
            return Results.NoContent();
        }).RequireAdmin().RequireWritable();

        // Site settings
        app.MapGet("/api/settings/site", (SettingsStore settings) =>
            Results.Ok(new SiteSettings(settings.Get(SettingsKeys.SiteName) ?? SettingsKeys.DefaultSiteName))).RequireAuthorization();

        app.MapPut("/api/settings/site", (SiteSettings req, SettingsStore settings, AuditTrail audit, ClaimsPrincipal me, HttpContext ctx) =>
        {
            var old = settings.Get(SettingsKeys.SiteName) ?? SettingsKeys.DefaultSiteName;
            settings.Set(SettingsKeys.SiteName, string.IsNullOrWhiteSpace(req.SiteName) ? SettingsKeys.DefaultSiteName : req.SiteName.Trim());
            audit.Write(me.UserName(), "Settings.SiteChanged", $"Site name '{old}' -> '{req.SiteName}'.", ctx.ClientIp());
            return Results.NoContent();
        }).RequireAdmin().RequireWritable();

        // Source SQL Server connection
        app.MapGet("/api/source", (SourceSettingsStore store) =>
        {
            var s = store.Load();
            return Results.Ok(new
            {
                configured = s is not null,
                settings = s is null ? null : new SourceSettingsDto(s.Server, s.AuthMode, s.UserName, null, s.Encrypt, s.TrustServerCertificate, s.CommandTimeoutSeconds),
                hasPassword = !string.IsNullOrEmpty(s?.Password),
                serviceAccount = $"NT SERVICE\\{Program.ServiceName}",
            });
        }).RequireAdmin();

        app.MapPost("/api/source/test", async (SourceSettingsDto req, SourceSettingsStore store, SourceCatalog catalog, CancellationToken ct) =>
            Results.Ok(await catalog.TestAsync(Merge(req, store.Load()), ct))).RequireAdmin();

        app.MapPut("/api/source", async (SourceSettingsDto req, SourceSettingsStore store, SourceCatalog catalog, AuditTrail audit, ClaimsPrincipal me, HttpContext ctx, CancellationToken ct) =>
        {
            var old = store.Load();
            var merged = Merge(req, old);
            var test = await catalog.TestAsync(merged, ct);
            if (!test.Success)
                return EndpointHelpers.Problem(400, $"Connection failed: {test.Message}");
            store.Save(merged);
            var pwdChanged = !string.IsNullOrEmpty(req.Password) ? ", password changed" : "";
            audit.Write(me.UserName(), "Source.ConnectionChanged",
                $"Server '{old?.Server}' -> '{merged.Server}', auth {old?.AuthMode} -> {merged.AuthMode}, user '{old?.UserName}' -> '{merged.UserName}'{pwdChanged}.", ctx.ClientIp());
            return Results.Ok(test);
        }).RequireAdmin().RequireWritable();

        // License
        app.MapGet("/api/license", (LicenseService license) => Results.Ok(license.GetStatus())).RequireAuthorization();

        app.MapPost("/api/license", (InstallLicenseRequest req, LicenseService license, AuditTrail audit, ClaimsPrincipal me, HttpContext ctx) =>
        {
            try
            {
                var status = license.Install(req.LicenseKey ?? "");
                audit.Write(me.UserName(), "License.Installed", $"License {status.LicenseId} for '{status.Customer}' installed ({status.Edition}, expires {status.ExpiresUtc?.ToString("yyyy-MM-dd") ?? "never"}).", ctx.ClientIp());
                return Results.Ok(status);
            }
            catch (LicenseException ex)
            {
                audit.Write(me.UserName(), "License.Rejected", $"License key rejected: {ex.Message}", ctx.ClientIp());
                return EndpointHelpers.Problem(400, ex.Message);
            }
        }).RequireAdmin();

        app.MapGet("/api/system", (LicenseService license) => Results.Ok(new
        {
            version = Program.AppVersion,
            machineCode = license.MachineCode,
            serviceAccount = $"NT SERVICE\\{Program.ServiceName}",
        })).RequireAuthorization();
    }

    private static SourceSettings Merge(SourceSettingsDto req, SourceSettings? existing) => new()
    {
        Server = string.IsNullOrWhiteSpace(req.Server) ? "localhost" : req.Server.Trim(),
        AuthMode = req.AuthMode,
        UserName = req.AuthMode == SourceAuthMode.Sql ? req.UserName?.Trim() : null,
        Password = req.AuthMode == SourceAuthMode.Sql
            ? (!string.IsNullOrEmpty(req.Password) ? req.Password
                : existing?.Server == req.Server?.Trim() && existing?.UserName == req.UserName?.Trim() ? existing?.Password : null)
            : null,
        Encrypt = req.Encrypt,
        TrustServerCertificate = req.TrustServerCertificate,
        CommandTimeoutSeconds = Math.Clamp(req.CommandTimeoutSeconds, 5, 600),
    };
}
