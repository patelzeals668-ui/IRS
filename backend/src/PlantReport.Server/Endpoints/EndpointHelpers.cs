using System.Security.Claims;
using PlantReport.Server.Auth;
using PlantReport.Server.Licensing;

namespace PlantReport.Server.Endpoints;

public static class EndpointHelpers
{
    public static string UserName(this ClaimsPrincipal user) => user.Identity?.Name ?? "<anonymous>";

    public static string? ClientIp(this HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString();

    public static IResult Problem(int status, string detail) => Results.Problem(detail: detail, statusCode: status);

    public static RouteHandlerBuilder RequireAdmin(this RouteHandlerBuilder builder) => builder.RequireAuthorization(p => p.RequireRole(Roles.Admin));

    /// <summary>Blocks the endpoint when the trial or license has expired (read-only mode).</summary>
    public static RouteHandlerBuilder RequireWritable(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (ctx, next) =>
        {
            var status = ctx.HttpContext.RequestServices.GetRequiredService<LicenseService>().GetStatus();
            return status.ReadOnly ? Problem(StatusCodes.Status403Forbidden, status.Message) : await next(ctx);
        });
}
