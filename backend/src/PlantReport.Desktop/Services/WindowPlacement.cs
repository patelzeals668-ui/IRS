using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;

namespace PlantReport.Desktop.Services;

internal static partial class WindowPlacement
{
    public static void Restore(Window window, string directory)
    {
        try
        {
            var file = Path.Combine(directory, "window.json");
            if (!File.Exists(file))
                return;
            var placement = JsonSerializer.Deserialize<Placement>(File.ReadAllText(file), JsonOptions);
            if (placement.Length != Marshal.SizeOf<Placement>() ||
                MonitorFromRect(ref placement.NormalPosition, 0) == 0)
                return;
            placement.Flags = 0;
            placement.ShowCommand = placement.ShowCommand == 3 ? 3u : 1u;
            SetWindowPlacement(new WindowInteropHelper(window).Handle, ref placement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public static void Save(Window window, string directory)
    {
        try
        {
            var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
            if (!GetWindowPlacement(new WindowInteropHelper(window).Handle, ref placement))
                return;
            if (placement.ShowCommand == 2)
                placement.ShowCommand = (placement.Flags & 2) != 0 ? 3u : 1u;

            Directory.CreateDirectory(directory);
            var file = Path.Combine(directory, "window.json");
            var temp = Path.Combine(directory, $"window-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(temp, JsonSerializer.Serialize(placement, JsonOptions));
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { IncludeFields = true };

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int Length;
        public uint Flags, ShowCommand;
        public Point MinimumPosition, MaximumPosition;
        public Rect NormalPosition;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowPlacement(nint window, ref Placement placement);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPlacement(nint window, ref Placement placement);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromRect(ref Rect rect, uint flags);
}
