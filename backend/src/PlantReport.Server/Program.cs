using PlantReport.Server.History;
using System.Reflection;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.ConfigurationModel;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging.EventLog;
using PlantReport.Server.Audit;
using PlantReport.Server.Auth;
using PlantReport.Server.Data;
using PlantReport.Server.Endpoints;
using PlantReport.Server.Explorer;
using PlantReport.Server.Licensing;
using PlantReport.Server.Reports;
using PlantReport.Server.Source;

namespace PlantReport.Server;

public partial class Program
{
    public const string ServiceName = "PlantReport";
    public const string CsrfHeader = "X-PlantReport-Request";

    public static string AppVersion { get; } =
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : default,
        });
        builder.Host.UseWindowsService(o => o.ServiceName = ServiceName);
        ConfigureServices(builder);

        var app = builder.Build();
        Configure(app);
        app.Run();
    }

    public static void ConfigureServices(WebApplicationBuilder builder)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        if (OperatingSystem.IsWindows() && !WindowsServiceHelpers.IsWindowsService())
            builder.Logging.AddFilter<EventLogLoggerProvider>(null, LogLevel.None);

        var services = builder.Services;
        services.AddSingleton<AppPaths>();
        services.AddSingleton<AppDb>();
        services.AddSingleton<SettingsStore>();
        services.AddSingleton<UserStore>();
        services.AddSingleton<AuditTrail>();
        services.AddSingleton<SourceSettingsStore>();
        services.AddSingleton(ReportingScope.FromConfiguration(builder.Configuration, builder.Environment.IsDevelopment()
            && !WindowsServiceHelpers.IsWindowsService()));
        services.AddSingleton<ISqlConnectionFactory, SqlConnectionFactory>();
        services.AddSingleton<SourceCatalog>();
        services.AddSingleton<ReportService>();
        services.AddSingleton<ReportExportService>();
        services.AddSingleton<IIndustrialReportAdapter, BeijerReportAdapter>();
        services.AddSingleton<LicenseService>();
        services.AddSingleton<ExplorerConnectionStore>();
        services.AddSingleton<CredentialEnvelope>();
        services.AddSingleton<SchemaExplorer>();
        services.AddSingleton<ConnectionDiagnostics>();
        services.AddSingleton<LiveMonitor>();
        services.AddSingleton<Archive>();
        services.AddSingleton<HistoryReader>();
        services.AddSingleton<Collector>();
        services.AddHostedService(sp => sp.GetRequiredService<Collector>());
        services.AddSingleton(TimeProvider.System);
        services.AddProblemDetails();

        var keysDir = new AppPaths(builder.Configuration).KeysDir;
        var dp = services.AddDataProtection().SetApplicationName("PlantReport").PersistKeysToFileSystem(new DirectoryInfo(keysDir))
            .UseCryptographicAlgorithms(new AuthenticatedEncryptorConfiguration
            {
                EncryptionAlgorithm = EncryptionAlgorithm.AES_256_CBC,
                ValidationAlgorithm = ValidationAlgorithm.HMACSHA256,
            });
        if (OperatingSystem.IsWindows())
            dp.ProtectKeysWithDpapi();

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o =>
            {
                o.Cookie.Name = "PlantReport.Auth";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.ExpireTimeSpan = TimeSpan.FromMinutes(builder.Configuration.GetValue("PlantReport:SessionIdleMinutes", 30));
                o.SlidingExpiration = true;
                o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
                o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
                o.Events.OnValidatePrincipal = ctx =>
                {
                    // Disabled users or role changes take effect immediately.
                    var users = ctx.HttpContext.RequestServices.GetRequiredService<UserStore>();
                    var user = ctx.Principal?.Identity?.Name is { } name ? users.Find(name) : null;
                    if (user is null || user.IsDisabled || !ctx.Principal!.IsInRole(user.Role))
                        ctx.RejectPrincipal();
                    return Task.CompletedTask;
                };
            });
        services.AddAuthorization();
        services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
    }

    public static void Configure(WebApplication app)
    {
        app.Services.GetRequiredService<AppDb>().Initialize();
        app.Services.GetRequiredService<SourceSettingsStore>().Migrate();

        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            AllowStatusCode404Response = true,
            SuppressDiagnosticsCallback = _ => true,
            ExceptionHandler = async ctx =>
            {
                var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
                if (ex is SqlException sql)
                    ex = SqlErrorTranslator.Translate(sql, connecting: false);
                var (status, detail) = ex switch
                {
                    ExplorerException e => (e.Status, e.Message),
                    SourceObjectNotFoundException e => (404, e.Message),
                    ArgumentException e => (400, e.Message),
                    BadHttpRequestException e => (400, e.Message),
                    _ => (500, "An unexpected error occurred. See the server log for the request identifier."),
                };
                if (status >= 500)
                    app.Logger.LogWarning("API request failed with status {StatusCode}, error type {ErrorType}, trace {TraceId}",
                        status, ex?.GetType().Name, ctx.TraceIdentifier);
                await Results.Problem(detail: detail, statusCode: status,
                    extensions: new Dictionary<string, object?> { ["traceId"] = ctx.TraceIdentifier }).ExecuteAsync(ctx);
            },
        });

        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["Content-Security-Policy"] =
                "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; frame-ancestors 'none'";

            // CSRF defence in depth (on top of SameSite=Strict cookies): state-changing API calls must carry a custom header,
            // which browsers do not allow cross-site forms to send.
            if (ctx.Request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)
                && !ctx.Request.Headers.ContainsKey(CsrfHeader))
            {
                await Results.Problem(detail: $"Missing {CsrfHeader} header.", statusCode: 400).ExecuteAsync(ctx);
                return;
            }
            await next();
        });

        app.UseDefaultFiles();
        var shellFiles = new StaticFileOptions
        {
            OnPrepareResponse = context =>
            {
                if (context.File.Name.Equals("index.html", StringComparison.OrdinalIgnoreCase))
                    context.Context.Response.Headers.CacheControl = "no-store";
            }
        };
        app.UseStaticFiles(shellFiles);
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapGet("/api/health", (HttpContext ctx) =>
        {
            ctx.Response.Headers["X-PlantReport-Desktop"] = "1";
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { status = "ok", version = AppVersion });
        });
        app.MapAuthEndpoints();
        app.MapAdminEndpoints();
        app.MapReportEndpoints();
        app.MapExplorerEndpoints();
        app.MapHistory();
        app.MapFallback("/api/{**path}", () => Results.NotFound());
        app.MapFallbackToFile("index.html", shellFiles);
    }
}
