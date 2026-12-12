using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PlantReport.Licensing;

/// <summary>
/// License key format: base64url(utf8 json payload) + "." + base64url(ECDSA P-256 / SHA-256 signature over the payload bytes).
/// </summary>
public static class LicenseCodec
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static (string PrivateKeyPem, string PublicKeyPem) GenerateKeyPair()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa.ExportPkcs8PrivateKeyPem(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    public static string Sign(LicenseInfo license, string privateKeyPem)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(license, JsonOptions);
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(privateKeyPem);
        var signature = ecdsa.SignData(payload, HashAlgorithmName.SHA256);
        return $"{Base64Url.Encode(payload)}.{Base64Url.Encode(signature)}";
    }

    /// <exception cref="LicenseException">The key is malformed or the signature is invalid.</exception>
    public static LicenseInfo Verify(string licenseKey, string publicKeyPem)
    {
        var parts = (licenseKey ?? string.Empty).Trim().Split('.');
        if (parts.Length != 2)
            throw new LicenseException("License key is malformed.");

        byte[] payload, signature;
        try
        {
            payload = Base64Url.Decode(parts[0]);
            signature = Base64Url.Decode(parts[1]);
        }
        catch (FormatException)
        {
            throw new LicenseException("License key is malformed.");
        }

        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(publicKeyPem);
        if (!ecdsa.VerifyData(payload, signature, HashAlgorithmName.SHA256))
            throw new LicenseException("License signature is invalid.");

        try
        {
            return JsonSerializer.Deserialize<LicenseInfo>(payload, JsonOptions)
                   ?? throw new LicenseException("License payload is empty.");
        }
        catch (JsonException)
        {
            throw new LicenseException("License payload is invalid.");
        }
    }

    public static string EmbeddedPublicKeyPem()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PlantReport.Licensing.license-public.pem")
                           ?? throw new InvalidOperationException("Embedded license public key not found.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}

public sealed class LicenseException(string message) : Exception(message);

internal static class Base64Url
{
    public static string Encode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Decode(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        return Convert.FromBase64String(s);
    }
}
