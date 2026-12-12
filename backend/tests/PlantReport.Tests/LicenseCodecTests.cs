using PlantReport.Licensing;

namespace PlantReport.Tests;

public class LicenseCodecTests
{
    private static LicenseInfo Sample() => new()
    {
        LicenseId = "L-1",
        Customer = "Acme Foods",
        MachineCode = "AAAA-BBBB-CCCC-DDDD",
        MaxUsers = 7,
        IssuedUtc = DateTimeOffset.UtcNow,
        ExpiresUtc = DateTimeOffset.UtcNow.AddDays(365),
    };

    [Fact]
    public void SignedLicenseRoundTrips()
    {
        var (priv, pub) = LicenseCodec.GenerateKeyPair();
        var info = LicenseCodec.Verify(LicenseCodec.Sign(Sample(), priv), pub);
        Assert.Equal("Acme Foods", info.Customer);
        Assert.Equal(7, info.MaxUsers);
    }

    [Fact]
    public void TamperedPayloadIsRejected()
    {
        var (priv, pub) = LicenseCodec.GenerateKeyPair();
        var key = LicenseCodec.Sign(Sample(), priv);
        var other = LicenseCodec.Sign(Sample() with { MaxUsers = 999 }, priv);
        var forged = other.Split('.')[0] + "." + key.Split('.')[1];
        Assert.Throws<LicenseException>(() => LicenseCodec.Verify(forged, pub));
    }

    [Fact]
    public void KeyFromAnotherVendorIsRejected()
    {
        var (priv, _) = LicenseCodec.GenerateKeyPair();
        var (_, otherPub) = LicenseCodec.GenerateKeyPair();
        Assert.Throws<LicenseException>(() => LicenseCodec.Verify(LicenseCodec.Sign(Sample(), priv), otherPub));
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("a.b.c")]
    public void MalformedKeysAreRejected(string key)
    {
        var (_, pub) = LicenseCodec.GenerateKeyPair();
        Assert.Throws<LicenseException>(() => LicenseCodec.Verify(key, pub));
    }

    [Fact]
    public void EmbeddedPublicKeyIsPresent() => Assert.Contains("BEGIN PUBLIC KEY", LicenseCodec.EmbeddedPublicKeyPem());

    [Fact]
    public void MachineCodeIsStableAndFormatted()
    {
        var code = MachineCode.Current();
        Assert.Matches("^[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}$", code);
        Assert.Equal(code, MachineCode.Current());
    }
}
