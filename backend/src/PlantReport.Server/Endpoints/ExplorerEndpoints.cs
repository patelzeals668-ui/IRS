using System.Security.Claims;
using PlantReport.Server.Audit;
using PlantReport.Server.Auth;
using PlantReport.Server.Data;
using PlantReport.Server.Explorer;
using PlantReport.Server.Licensing;
using PlantReport.Server.Reports;
using PlantReport.Server.Source;

namespace PlantReport.Server.Endpoints;

public static class ExplorerEndpoints
{
    private const int MaxNameLength = 100;

    public static void MapExplorerEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/explorer").RequireAuthorization();

        group.MapGet("/key", (CredentialEnvelope envelope, ClaimsPrincipal me) =>
        {
            var (modulus, exponent) = envelope.PublicParameters;
            return Results.Ok(new { keyId = envelope.KeyId, publicKey = envelope.PublicKey, modulus, exponent, nonce = envelope.IssueNonce(me.UserName()) });
        });

        group.MapGet("/connections", (ExplorerConnectionStore store, ClaimsPrincipal me, ReportingScope scope) =>
            Results.Ok(store.List(me.UserName()).Where(scope.AllowsConnection).Select(c => ExplorerConnectionDto.From(c, me.UserName()))));

        group.MapPut("/connections/{id}/default", (string id, ExplorerConnectionStore store, ClaimsPrincipal me) =>
            store.SetDefault(me.UserName(), id) ? Results.NoContent() : Results.NotFound());

        group.MapPut("/connections/{id}/sharing", (string id, bool shared, ExplorerConnectionStore store, AuditTrail audit,
            ClaimsPrincipal me, HttpContext ctx) =>
        {
            if (!store.SetShared(me.UserName(), id, shared))
                return Results.NotFound();
            audit.Write(me.UserName(), "Source.SharingChanged", $"source={id}, shared={shared}.", ctx.ClientIp());
            return Results.NoContent();
        }).RequireAdmin().RequireWritable();

        group.MapMethods("/connections/{id?}", ["POST", "PUT"], async (string? id, ExplorerConnectRequest req, ExplorerConnectionStore store, CredentialEnvelope envelope,
            SchemaExplorer explorer, AuditTrail audit, TimeProvider time, ReportingScope scope, ClaimsPrincipal me, HttpContext ctx, CancellationToken ct) =>
        {
            if (scope.Enforced && !me.IsInRole(Roles.Admin))
                return Results.Forbid();
            var owner = me.UserName();
            if (HttpMethods.IsPut(ctx.Request.Method) != (id is not null))
                return Results.NotFound();
            var current = id is null ? null : store.Find(owner, id);
            if (id is not null && (current is null || !current.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase)))
                return Results.NotFound();
            if (current?.Shared == true && !me.IsInRole(Roles.Admin))
                return Results.Forbid();
            if (!Enum.IsDefined(req.AuthMode))
                return EndpointHelpers.Problem(400, "Unsupported authentication mode.");

            var host = req.Host?.Trim();
            if (string.IsNullOrWhiteSpace(host))
                return EndpointHelpers.Problem(400, "Host is required.");
            if (req.Port is < 1 or > 65535)
                return EndpointHelpers.Problem(400, "Port must be between 1 and 65535.");
            if (req.Port is not null && host.Contains(','))
                return EndpointHelpers.Problem(400, "Enter the port either in the host or in the port field, not both.");
            if (req.AuthMode == SourceAuthMode.Windows && !me.IsInRole(Roles.Admin))
                return EndpointHelpers.Problem(403, "Windows authentication connects as the PlantReport service account and is limited to administrators.");

            string? userName = null, password = null;
            if (req.AuthMode == SourceAuthMode.Sql)
            {
                userName = req.UserName?.Trim();
                if (string.IsNullOrEmpty(userName))
                    return EndpointHelpers.Problem(400, "Username is required for SQL Server authentication.");
                if (!string.IsNullOrEmpty(req.EncryptedPassword))
                    password = envelope.Decrypt(owner, req.KeyId, req.EncryptedPassword);
                else if (current?.AuthMode == SourceAuthMode.Sql && current.Host == host && current.Port == req.Port && current.UserName == userName)
                    password = current.Password;
                if (string.IsNullOrEmpty(password))
                    return EndpointHelpers.Problem(400, "Enter a password when adding a connection or changing the server or SQL login.");
            }

            var now = time.GetUtcNow().UtcDateTime;
            var dataSource = req.Port is { } port ? $"{host},{port}" : host;
            var name = string.IsNullOrWhiteSpace(req.Name) ? (userName is null ? dataSource : $"{userName}@{dataSource}") : req.Name.Trim();
            var connection = new ExplorerConnection
            {
                Id = current?.Id ?? Guid.NewGuid().ToString("N"),
                Owner = owner,
                Name = name.Length > MaxNameLength ? name[..MaxNameLength] : name,
                Host = host,
                Port = req.Port,
                Database = string.IsNullOrWhiteSpace(req.Database) ? null : req.Database.Trim(),
                AuthMode = req.AuthMode,
                UserName = userName,
                Password = password,
                Encrypt = req.Encrypt,
                TrustServerCertificate = req.TrustServerCertificate,
                CreatedUtc = current?.CreatedUtc ?? now,
                Shared = current?.Shared ?? false,
                LastUsedUtc = now,
            };

            scope.InitialDatabase(connection, null);
            ServerInfo info;
            try
            {
                info = await explorer.TestAsync(connection, ct);
            }
            catch (ExplorerException ex)
            {
                audit.Write(owner, "Explorer.ConnectionFailed", $"{dataSource} as {userName ?? "Windows authentication"}: {ex.Message}", ctx.ClientIp());
                throw;
            }

            if (current is null)
                store.Add(connection);
            else if (!store.Update(connection))
                return Results.NotFound();
            audit.Write(owner, current is null ? "Explorer.ConnectionAdded" : "Source.ConnectionUpdated",
                $"Connection '{connection.Name}' to {dataSource} as {info.LoginName} ({connection.AuthMode}){(info.WritePermissions.Count > 0 ? $"; login has write rights: {string.Join(", ", info.WritePermissions)}" : "")}.",
                ctx.ClientIp());
            return Results.Ok(new ExplorerConnectResult(ExplorerConnectionDto.From(connection, owner), info));
        });

        group.MapPost("/connections/{id}/diagnostics", async (string id, ConnectionDiagnosticRequest req,
            ExplorerConnectionStore store, ConnectionDiagnostics diagnostics, ClaimsPrincipal me, CancellationToken ct) =>
            Results.Ok(await diagnostics.Run(store.Get(me.UserName(),id),req,ct))).RequireAdmin();

        group.MapPost("/connections/{id}/test", async (string id, ExplorerConnectionStore store, SchemaExplorer explorer, ClaimsPrincipal me, CancellationToken ct) =>
        {
            var connection = store.Get(me.UserName(), id);
            var info = await explorer.TestAsync(connection, ct);
            store.Touch(id);
            var dto = ExplorerConnectionDto.From(connection, me.UserName());
            return Results.Ok(new ExplorerConnectResult(dto, dto.Owned || me.IsInRole(Roles.Admin) ? info : info with { LoginName = "" }));
        });

        group.MapDelete("/connections/{id}", (string id, ExplorerConnectionStore store, AuditTrail audit, ClaimsPrincipal me, HttpContext ctx) =>
        {
            var connection = store.Find(me.UserName(), id);
            if (connection is null || !store.Delete(me.UserName(), id))
                return Results.NotFound();
            audit.Write(me.UserName(), "Explorer.ConnectionRemoved", $"Connection '{connection.Name}' to {connection.DataSource} removed.", ctx.ClientIp());
            return Results.NoContent();
        });

        group.MapGet("/connections/{id}/databases", async (string id, ExplorerConnectionStore store, SchemaExplorer explorer, ClaimsPrincipal me, CancellationToken ct) =>
            Results.Ok(await explorer.ListDatabasesAsync(store.Get(me.UserName(), id), ct)));

        group.MapGet("/connections/{id}/tables", async (string id, string database, ExplorerConnectionStore store, SchemaExplorer explorer,
            ClaimsPrincipal me, CancellationToken ct) =>
            Results.Ok(await explorer.ListTablesAsync(store.Get(me.UserName(), id), database, ct)));

        group.MapGet("/connections/{id}/columns", async (string id, string database, string schema, string table, ExplorerConnectionStore store,
            SchemaExplorer explorer, ClaimsPrincipal me, CancellationToken ct) =>
            Results.Ok(await explorer.ListColumnsAsync(store.Get(me.UserName(), id), database, schema, table, ct)));

        group.MapPost("/connections/{id}/live", async (string id, LiveRequest req, ExplorerConnectionStore store, LiveMonitor monitor,
            ClaimsPrincipal me, CancellationToken ct) =>
            Results.Ok(await monitor.NextAsync(store.Get(me.UserName(), id), req, ct))).RequireWritable();

        group.MapPost("/connections/{id}/preview", async (string id, DataSelection req, ExplorerConnectionStore store, SchemaExplorer explorer,
            ClaimsPrincipal me, CancellationToken ct) =>
            Results.Ok(await explorer.FetchAsync(store.Get(me.UserName(), id), req, SchemaExplorer.PreviewRows, exactCount: false, ct)));

        group.MapPost("/connections/{id}/export", async (string id, ExplorerExportRequest req, ExplorerConnectionStore store, SchemaExplorer explorer,
            LicenseService license, SettingsStore settings, ReportExportService exports, IConfiguration config, ClaimsPrincipal me, HttpContext ctx, CancellationToken ct) =>
        {
            var format = req.Format?.ToLowerInvariant();
            if (format is not ("pdf" or "xlsx"))
                return EndpointHelpers.Problem(400, "Format must be 'pdf' or 'xlsx'.");

            var connection = store.Get(me.UserName(), id);
            var maxRows = Math.Clamp(config.GetValue("PlantReport:MaxExportRows", format == "pdf" ? 20_000 : 200_000), 1, 200_000);
            var data = await explorer.FetchAsync(connection, new DataSelection(req.Database, req.Schema, req.Table, req.Columns, req.Filter), maxRows, exactCount: true, ct);

            var table = $"{data.Schema}.{data.Table}";
            var result = new ReportResult($"Data extract: {table}", data.Database, table, null, null,
                data.Columns.Select(c => new ReportColumn(c.Name, c.Name, c.Kind is "datetime" or "number" or "bool" ? c.Kind : "text")).ToList(),
                data.Rows, data.TotalRows ?? data.Rows.Count, 1, data.Rows.Count, null);
            var context = new ExportContext(
                new ReportRequest { Database = data.Database, Kind = ReportKind.DataLog, Table = table, Ascending = true },
                result,
                settings.Get(SettingsKeys.SiteName) ?? SettingsKeys.DefaultSiteName,
                me.FindFirstValue("display_name") ?? me.UserName(), DateTime.Now,
                license.GetStatus().Mode == LicenseMode.Trial, Program.AppVersion)
            {
                FilterDescription = req.Filter is { } filter ? $"{filter.Column} contains \"{filter.Contains}\"" : null,
            };

            ct.ThrowIfCancellationRequested();
            var export = exports.Generate(context, format, connection.Id, "Explorer.Exported", me.UserName(), ctx.ClientIp(), me.IsInRole("Admin") ? "Admin" : "Viewer");
            ctx.Response.Headers["X-Content-SHA256"] = export.Sha256;
            return Results.File(export.Bytes, export.ContentType, export.FileName);
        }).RequireWritable();
    }

}
