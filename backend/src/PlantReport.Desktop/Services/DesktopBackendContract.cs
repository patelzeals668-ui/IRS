namespace PlantReport.Desktop.Services;

internal static class DesktopBackendContract
{
    public static bool IsSameOrigin(Uri origin, string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == origin.Scheme &&
        uri.Host == origin.Host && uri.Port == origin.Port && uri.UserInfo.Length == 0;

    public static bool IsCompatibleVersion(string desktop, string service) =>
        string.Equals(desktop, service, StringComparison.Ordinal);

    public static bool IsApplicationBlob(Uri origin, string address) =>
        address.StartsWith("blob:", StringComparison.OrdinalIgnoreCase) && IsSameOrigin(origin, address[5..]);
}
