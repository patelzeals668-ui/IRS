using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PlantReport.Server.Explorer;

/// <summary>
/// Lets the browser send a SQL Server password without it ever appearing in plaintext on the wire or in DevTools.
/// The server publishes an ephemeral RSA-2048 public key plus a single-use nonce; the browser sends
/// RSA-OAEP-SHA256(<c>{"n":nonce,"p":password}</c>). The private key never leaves process memory.
/// </summary>
public sealed class CredentialEnvelope(TimeProvider time) : IDisposable
{
    public static readonly TimeSpan NonceLifetime = TimeSpan.FromMinutes(5);
    private const int MaxOutstandingNonces = 10_000;

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly ConcurrentDictionary<string, (string Owner, DateTimeOffset Expires)> _nonces = new();

    public string KeyId { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));

    public string PublicKey => Convert.ToBase64String(_rsa.ExportSubjectPublicKeyInfo());

    /// <summary>Big-endian modulus and exponent, for browsers without Web Crypto (plain-HTTP origins).</summary>
    public (string Modulus, string Exponent) PublicParameters
    {
        get
        {
            var p = _rsa.ExportParameters(false);
            return (Convert.ToBase64String(p.Modulus!), Convert.ToBase64String(p.Exponent!));
        }
    }

    public string IssueNonce(string owner)
    {
        var now = time.GetUtcNow();
        if (_nonces.Count > MaxOutstandingNonces)
            foreach (var (key, value) in _nonces)
                if (value.Expires < now) _nonces.TryRemove(key, out _);
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        _nonces[nonce] = (owner, now + NonceLifetime);
        return nonce;
    }

    public string Decrypt(string owner, string? keyId, string cipherText)
    {
        if (keyId != KeyId)
            throw new ExplorerException(400, "The encryption key has changed (the server restarted). Please submit the form again.");

        Payload? payload;
        try
        {
            var plain = _rsa.Decrypt(Convert.FromBase64String(cipherText), RSAEncryptionPadding.OaepSHA256);
            payload = JsonSerializer.Deserialize<Payload>(Encoding.UTF8.GetString(plain));
        }
        catch (Exception e) when (e is CryptographicException or FormatException or JsonException)
        {
            throw new ExplorerException(400, "The encrypted password could not be read. Please submit the form again.");
        }

        if (payload?.n is null || payload.p is null
            || !_nonces.TryRemove(payload.n, out var issued)
            || !issued.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase)
            || issued.Expires < time.GetUtcNow())
            throw new ExplorerException(400, "The encrypted password has expired or was already used. Please submit the form again.");

        return payload.p;
    }

    public void Dispose() => _rsa.Dispose();

    // Short property names keep the payload within the RSA-OAEP size limit (190 bytes for RSA-2048/SHA-256).
#pragma warning disable IDE1006
    private sealed record Payload(string? n, string? p);
#pragma warning restore IDE1006
}
