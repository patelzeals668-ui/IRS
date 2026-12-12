using PlantReport.Licensing;

// Vendor-only tool. Keep the private key out of source control.
return Run(args);

static int Run(string[] args)
{
    if (args.Length == 0)
        return Usage();

    var opts = ParseOptions(args.Skip(1).ToArray());
    try
    {
        switch (args[0])
        {
            case "keygen":
            {
                var dir = opts.GetValueOrDefault("out", ".");
                Directory.CreateDirectory(dir);
                var (priv, pub) = LicenseCodec.GenerateKeyPair();
                var privPath = Path.Combine(dir, "license-private.pem");
                if (File.Exists(privPath))
                {
                    Console.Error.WriteLine($"{privPath} already exists; refusing to overwrite.");
                    return 1;
                }
                File.WriteAllText(privPath, priv);
                File.WriteAllText(Path.Combine(dir, "license-public.pem"), pub);
                Console.WriteLine($"Wrote {privPath} (keep secret) and license-public.pem.");
                Console.WriteLine("Copy license-public.pem to src/PlantReport.Licensing/ and rebuild before shipping.");
                return 0;
            }
            case "machine-code":
                Console.WriteLine(MachineCode.Current());
                return 0;
            case "issue":
            {
                var key = File.ReadAllText(Required(opts, "key"));
                DateTimeOffset? expires = opts.TryGetValue("days", out var days)
                    ? DateTimeOffset.UtcNow.Date.AddDays(int.Parse(days) + 1)
                    : null;
                var info = new LicenseInfo
                {
                    LicenseId = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant(),
                    Customer = Required(opts, "customer"),
                    MachineCode = Required(opts, "machine"),
                    Edition = opts.GetValueOrDefault("edition", "Standard"),
                    MaxUsers = int.Parse(opts.GetValueOrDefault("max-users", "10")),
                    IssuedUtc = DateTimeOffset.UtcNow,
                    ExpiresUtc = expires,
                };
                var licenseKey = LicenseCodec.Sign(info, key);
                if (opts.TryGetValue("out", out var outFile))
                {
                    File.WriteAllText(outFile, licenseKey);
                    Console.WriteLine($"License {info.LicenseId} written to {outFile}");
                }
                else
                {
                    Console.WriteLine(licenseKey);
                }
                return 0;
            }
            case "verify":
            {
                var pub = opts.TryGetValue("pub", out var pubPath) ? File.ReadAllText(pubPath) : LicenseCodec.EmbeddedPublicKeyPem();
                var info = LicenseCodec.Verify(File.ReadAllText(Required(opts, "license")), pub);
                Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(info, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                return 0;
            }
            default:
                return Usage();
        }
    }
    catch (Exception ex) when (ex is LicenseException or ArgumentException or IOException or FormatException)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
}

static string Required(Dictionary<string, string> opts, string name) =>
    opts.TryGetValue(name, out var v) ? v : throw new ArgumentException($"Missing --{name}");

static Dictionary<string, string> ParseOptions(string[] args)
{
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i].StartsWith("--") && i + 1 < args.Length)
            result[args[i][2..]] = args[++i];
    }
    return result;
}

static int Usage()
{
    Console.WriteLine("""
        PlantReport LicenseTool
          keygen       --out <dir>
          machine-code
          issue        --key <private.pem> --customer <name> --machine <code|*> [--days <n>] [--max-users <n>] [--edition <name>] [--out <file>]
          verify       --license <file> [--pub <public.pem>]
        """);
    return 2;
}
