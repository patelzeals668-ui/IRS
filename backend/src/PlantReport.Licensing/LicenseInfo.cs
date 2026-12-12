namespace PlantReport.Licensing;

public sealed record LicenseInfo
{
    public required string LicenseId { get; init; }
    public required string Customer { get; init; }
    public string Edition { get; init; } = "Standard";
    /// <summary>Machine code the license is bound to, or "*" for any machine.</summary>
    public required string MachineCode { get; init; }
    public int MaxUsers { get; init; } = 10;
    public DateTimeOffset IssuedUtc { get; init; }
    /// <summary>Null means perpetual.</summary>
    public DateTimeOffset? ExpiresUtc { get; init; }
}
