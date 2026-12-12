using System.ComponentModel;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;

namespace PlantReport.Desktop.Services;

internal sealed class BackendAvailabilityService(int? developmentPort)
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        MaxResponseHeadersLength = 16,
    }) { Timeout = TimeSpan.FromSeconds(2), MaxResponseContentBufferSize = 4096 };

    private static readonly string Version = typeof(BackendAvailabilityService).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    public Uri Origin { get; } = new(developmentPort is { } port ? $"http://localhost:{port}/" : "http://127.0.0.1:5080/");

    public bool IsApplicationUri(string? address) => DesktopBackendContract.IsSameOrigin(Origin, address);

    public async Task WaitUntilReadyAsync(Action<string> status, CancellationToken cancellation)
    {
        status(developmentPort.HasValue ? "Connecting to the development backend…" : "Checking the PlantReport Windows service…");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(40));
        try
        {
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();
                if (await CheckAsync(timeout.Token))
                    return;

                status($"Waiting for PlantReport on {Origin.Authority}…");
                await Task.Delay(TimeSpan.FromSeconds(1), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new InvalidOperationException(developmentPort.HasValue
                ? $"The development backend did not become ready. Start it on {Origin.Authority} and retry."
                : "PlantReport did not become ready on TCP port 5080. Ask an administrator to check the PlantReport service, its listener configuration, and the Windows Application event log.");
        }
    }

    public bool IsTrustedListener()
    {
        try
        {
            return developmentPort.HasValue || WindowsServiceIdentity.OwnsListener(Origin.Port);
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    public async Task<bool> CheckAsync(CancellationToken cancellation)
    {
        if (!IsTrustedListener())
            return false;

        try
        {
            using var response = await Client.GetAsync(new Uri(Origin, "/api/health"), cancellation);
            if (response.StatusCode != HttpStatusCode.OK || !IsTrustedListener())
                return false;

            var health = await response.Content.ReadFromJsonAsync<Health>(cancellation);
            if (health?.Status != "ok" || string.IsNullOrEmpty(health.Version))
                return false;
            if (!DesktopBackendContract.IsCompatibleVersion(Version, health.Version))
                throw new InvalidOperationException($"The desktop app is version {Version} and the service is version {health.Version}. Install both components from the same PlantReport setup package.");
            if (!response.Headers.TryGetValues("X-PlantReport-Desktop", out var protocol) ||
                !protocol.SequenceEqual(["1"], StringComparer.Ordinal))
                throw new InvalidOperationException("The service does not support this desktop launcher. Install both components from the same PlantReport setup package.");
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException ||
            ex is OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            return false;
        }
    }

    private sealed record Health(string Status, string Version);
}
