using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using PlantReport.Server.Explorer;
using PlantReport.Server.Source;

namespace PlantReport.Tests;

public class CredentialEnvelopeTests
{
    private static string Seal(CredentialEnvelope envelope, string nonce, string password)
    {
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(envelope.PublicKey), out _);
        var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { n = nonce, p = password }));
        return Convert.ToBase64String(rsa.Encrypt(payload, RSAEncryptionPadding.OaepSHA256));
    }

    [Fact]
    public void DecryptsPasswordSealedWithPublicKey()
    {
        using var envelope = new CredentialEnvelope(TimeProvider.System);
        var nonce = envelope.IssueNonce("alice");
        Assert.Equal("S3cret!pässword", envelope.Decrypt("alice", envelope.KeyId, Seal(envelope, nonce, "S3cret!pässword")));
    }

    [Fact]
    public void PublicParametersMatchSubjectPublicKeyInfo()
    {
        using var envelope = new CredentialEnvelope(TimeProvider.System);
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(envelope.PublicKey), out _);
        var p = rsa.ExportParameters(false);
        Assert.Equal(Convert.ToBase64String(p.Modulus!), envelope.PublicParameters.Modulus);
        Assert.Equal(Convert.ToBase64String(p.Exponent!), envelope.PublicParameters.Exponent);
    }

    [Fact]
    public void NonceIsSingleUse()
    {
        using var envelope = new CredentialEnvelope(TimeProvider.System);
        var sealedPassword = Seal(envelope, envelope.IssueNonce("alice"), "pw");
        envelope.Decrypt("alice", envelope.KeyId, sealedPassword);
        Assert.Equal(400, Assert.Throws<ExplorerException>(() => envelope.Decrypt("alice", envelope.KeyId, sealedPassword)).Status);
    }

    [Fact]
    public void NonceIsBoundToTheUserItWasIssuedTo()
    {
        using var envelope = new CredentialEnvelope(TimeProvider.System);
        var sealedPassword = Seal(envelope, envelope.IssueNonce("alice"), "pw");
        Assert.Throws<ExplorerException>(() => envelope.Decrypt("mallory", envelope.KeyId, sealedPassword));
    }

    [Fact]
    public void ExpiredNonceIsRejected()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        using var envelope = new CredentialEnvelope(clock);
        var sealedPassword = Seal(envelope, envelope.IssueNonce("alice"), "pw");
        clock.Advance(CredentialEnvelope.NonceLifetime + TimeSpan.FromSeconds(1));
        Assert.Throws<ExplorerException>(() => envelope.Decrypt("alice", envelope.KeyId, sealedPassword));
    }

    [Fact]
    public void StaleKeyIdAndGarbageAreRejected()
    {
        using var envelope = new CredentialEnvelope(TimeProvider.System);
        var sealedPassword = Seal(envelope, envelope.IssueNonce("alice"), "pw");
        Assert.Throws<ExplorerException>(() => envelope.Decrypt("alice", "old-key", sealedPassword));
        Assert.Throws<ExplorerException>(() => envelope.Decrypt("alice", envelope.KeyId, "bm90LXJzYQ=="));
        Assert.Throws<ExplorerException>(() => envelope.Decrypt("alice", envelope.KeyId, "%%%"));
    }
}

public class ExplorerConnectionStoreTests
{
    private static ExplorerConnection Sample(string owner, string password = "Pl@intext-Password-123") => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Owner = owner,
        Name = "Line 3",
        Host = "sql01",
        Port = 1433,
        AuthMode = SourceAuthMode.Sql,
        UserName = "reader",
        Password = password,
        CreatedUtc = DateTime.UtcNow,
    };

    [Fact]
    public void PasswordIsEncryptedAtRestAndRoundTrips()
    {
        using var data = new TempAppData();
        var store = new ExplorerConnectionStore(data.Db, new EphemeralDataProtectionProvider(), TimeProvider.System);
        var c = store.Add(Sample("alice"));

        Assert.Equal("Pl@intext-Password-123", store.Get("alice", c.Id).Password);

        SqliteConnectionPoolFlush();
        var bytes = File.ReadAllBytes(data.Paths.DatabaseFile);
        Assert.DoesNotContain("Pl@intext-Password-123", Encoding.UTF8.GetString(bytes));
        Assert.DoesNotContain("Pl@intext-Password-123", Encoding.Unicode.GetString(bytes));
    }

    [Fact]
    public void ConnectionsAreVisibleOnlyToTheirOwner()
    {
        using var data = new TempAppData();
        var store = new ExplorerConnectionStore(data.Db, new EphemeralDataProtectionProvider(), TimeProvider.System);
        var c = store.Add(Sample("alice"));

        Assert.Single(store.List("alice"));
        Assert.Empty(store.List("bob"));
        Assert.Null(store.Find("bob", c.Id));
        Assert.Equal(404, Assert.Throws<ExplorerException>(() => store.Get("bob", c.Id)).Status);
        Assert.False(store.Delete("bob", c.Id));
        Assert.True(store.Delete("alice", c.Id));
        Assert.Empty(store.List("alice"));
    }

    [Fact]
    public void DtoNeverContainsThePassword()
    {
        var json = JsonSerializer.Serialize(ExplorerConnectionDto.From(Sample("alice")));
        Assert.DoesNotContain("Pl@intext-Password-123", json);
        Assert.Contains("\"HasPassword\":true", json);
    }

    [Fact]
    public void SharingAndDefaultsRequireAccessAndSharingCanBeRevoked()
    {
        using var data = new TempAppData();
        var store = new ExplorerConnectionStore(data.Db, new EphemeralDataProtectionProvider(), TimeProvider.System);
        var source = store.Add(Sample("alice"));
        var bobSource = store.Add(Sample("bob"));
        Assert.False(store.SetDefault("bob", source.Id));
        Assert.False(store.SetShared("bob", source.Id, true));
        Assert.True(store.SetShared("alice", source.Id, true));
        Assert.True(store.SetDefault("bob", source.Id));
        Assert.Equal(source.Id, store.Get("bob", null).Id);
        var dto = ExplorerConnectionDto.From(store.List("bob").First(), "bob");
        Assert.Null(dto.UserName);
        Assert.False(dto.Owned);
        Assert.False(dto.HasPassword);
        Assert.False(store.Delete("bob", source.Id));
        Assert.True(store.SetShared("alice", source.Id, false));
        Assert.Null(store.Find("bob", source.Id));
        Assert.Equal(bobSource.Id, store.Get("bob", null).Id);
    }

    [Fact]
    public void LegacySiteSourceMigratesWithoutChangingPersonalOwnership()
    {
        using var data = new TempAppData();
        var protection = new EphemeralDataProtectionProvider();
        var store = new ExplorerConnectionStore(data.Db, protection, TimeProvider.System);
        var personal = store.Add(Sample("alice"));
        var legacy = new SourceSettings { Server = "site", AuthMode = SourceAuthMode.Sql, UserName = "reader", CommandTimeoutSeconds = 90 };
        var settings = new PlantReport.Server.Data.SettingsStore(data.Db);
        settings.Set("source.connection", JsonSerializer.Serialize(new
        {
            Settings = legacy,
            ProtectedPassword = protection.CreateProtector("PlantReport.SourcePassword.v1").Protect("synthetic"),
        }));
        var migration = new SourceSettingsStore(data.Db, store, protection);
        migration.Migrate();
        migration.Migrate();
        Assert.Null(settings.Get("source.connection"));
        var shared = store.Get("bob", null);
        Assert.Equal(ExplorerConnectionStore.SiteSourceId, shared.Id);
        Assert.Equal("synthetic", shared.Password);
        Assert.Equal(90, shared.CommandTimeoutSeconds);
        Assert.Null(store.Find("bob", personal.Id));
        using var sqlite = data.Db.Open();
        Assert.Equal(2L, sqlite.ExecuteScalar<long>("SELECT COUNT(*) FROM ExplorerConnections"));
    }

    private static void SqliteConnectionPoolFlush() => Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
}

public class SchemaExplorerTests
{
    [Fact]
    public void ConnectionStringIsReadOnlyWithTenSecondTimeout()
    {
        var b = new SqlConnectionStringBuilder(SchemaExplorer.BuildConnectionString(new ExplorerConnection
        {
            Id = "x", Owner = "alice", Name = "n", Host = "sql01", Port = 14330,
            AuthMode = SourceAuthMode.Sql, UserName = "reader", Password = "pw",
        }));
        Assert.Equal(ApplicationIntent.ReadOnly, b.ApplicationIntent);
        Assert.Equal(10, b.ConnectTimeout);
        Assert.Equal("sql01,14330", b.DataSource);
        Assert.Equal("master", b.InitialCatalog);
        Assert.False(b.IntegratedSecurity);
    }

    [Fact]
    public void WindowsAuthUsesIntegratedSecurityAndNoPassword()
    {
        var b = new SqlConnectionStringBuilder(SchemaExplorer.BuildConnectionString(new ExplorerConnection
        {
            Id = "x", Owner = "alice", Name = "n", Host = "sql01", Database = "CHTQ007", AuthMode = SourceAuthMode.Windows,
        }));
        Assert.True(b.IntegratedSecurity);
        Assert.Equal("", b.Password);
        Assert.Equal("CHTQ007", b.InitialCatalog);
    }

    [Theory]
    [InlineData("nvarchar", -1, null, null, "nvarchar(max)")]
    [InlineData("varchar", 50, null, null, "varchar(50)")]
    [InlineData("decimal", null, 18, 4, "decimal(18,4)")]
    [InlineData("int", null, 10, 0, "int")]
    public void DisplayTypeFormatsSizes(string type, int? len, int? precision, int? scale, string expected) =>
        Assert.Equal(expected, SchemaExplorer.DisplayType(type, len, precision, scale));

    [Theory]
    [InlineData("datetime2", "datetime")]
    [InlineData("money", "number")]
    [InlineData("bit", "bool")]
    [InlineData("varbinary", "binary")]
    [InlineData("uniqueidentifier", "text")]
    public void KindMapsSqlTypes(string type, string kind) => Assert.Equal(kind, SchemaExplorer.Kind(type));
}
