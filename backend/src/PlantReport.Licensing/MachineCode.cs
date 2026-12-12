using System.Security.Cryptography;
using System.Text;

namespace PlantReport.Licensing;

public static class MachineCode
{
    /// <summary>A stable, non-reversible code identifying this machine, formatted XXXX-XXXX-XXXX-XXXX.</summary>
    public static string Current()
    {
        var raw = $"{ReadMachineId()}|{Environment.MachineName}".ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("PlantReport/machine/" + raw));
        var hex = Convert.ToHexString(hash, 0, 8);
        return string.Join('-', Enumerable.Range(0, 4).Select(i => hex.Substring(i * 4, 4)));
    }

    private static string ReadMachineId()
    {
        if (OperatingSystem.IsWindows())
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            if (key?.GetValue("MachineGuid") is string guid)
                return guid;
        }
        foreach (var path in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
        {
            if (File.Exists(path))
                return File.ReadAllText(path).Trim();
        }
        return Environment.MachineName;
    }
}
