using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PlantReport.Desktop.Services;

internal static partial class WindowsServiceIdentity
{
    // Query SCM and the TCP listener tables. An HTTP health document alone is not service identity.
    public static bool OwnsListener(int port)
    {
        using var manager = OpenSCManager(null, null, 1); // SC_MANAGER_CONNECT
        if (manager.IsInvalid)
            throw new Win32Exception();

        using var service = OpenService(manager, "PlantReport", 4); // SERVICE_QUERY_STATUS
        if (service.IsInvalid)
        {
            if (Marshal.GetLastWin32Error() == 1060) // ERROR_SERVICE_DOES_NOT_EXIST
                return false;
            throw new Win32Exception();
        }

        if (!QueryServiceStatusEx(service, 0, out var status, Marshal.SizeOf<ServiceStatus>(), out _))
            throw new Win32Exception();

        if (status.State != 4 || status.ProcessId == 0)
            return false;

        var ownership = ListenerOwnership(port, status.ProcessId, ipv6: false);
        // Kestrel ListenAnyIP can expose IPv4 through a dual-mode IPv6 wildcard socket.
        return ownership == Ownership.Expected ||
            ownership == Ownership.Missing && ListenerOwnership(port, status.ProcessId, ipv6: true) == Ownership.Expected;
    }

    private enum Ownership { Missing, Expected, Unexpected }

    private static Ownership ListenerOwnership(int port, uint processId, bool ipv6)
    {
        const uint insufficientBuffer = 122;
        var family = ipv6 ? 23 : 2; // AF_INET6 / AF_INET
        const int ownerPidListener = 3;
        var size = 0;
        if (GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, ownerPidListener, 0) != insufficientBuffer)
            return Ownership.Unexpected;

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                var result = GetExtendedTcpTable(buffer, ref size, false, family, ownerPidListener, 0);
                if (result == insufficientBuffer)
                    continue;
                if (result != 0)
                    return Ownership.Unexpected;

                var count = Marshal.ReadInt32(buffer);
                var rowSize = ipv6 ? 56 : 24;
                var portOffset = ipv6 ? 20 : 8;
                var pidOffset = ipv6 ? 52 : 20;
                var found = false;
                for (var i = 0; i < count; i++)
                {
                    var row = buffer + sizeof(uint) + i * rowSize;
                    var networkPort = Marshal.ReadInt32(row, portOffset);
                    var rowPort = (networkPort & 0xff) << 8 | (networkPort >> 8 & 0xff);
                    if (rowPort != port || !MatchesLoopback(row, ipv6))
                        continue;
                    if (unchecked((uint)Marshal.ReadInt32(row, pidOffset)) != processId)
                        return Ownership.Unexpected;
                    found = true;
                }
                return found ? Ownership.Expected : Ownership.Missing;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        return Ownership.Unexpected;
    }

    private static bool MatchesLoopback(nint row, bool ipv6) => ipv6
        ? Marshal.ReadInt64(row) == 0 && Marshal.ReadInt64(row, 8) == 0
        : Marshal.ReadInt32(row, 4) is 0 or 0x0100007f;

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint Type, State, Controls, Win32ExitCode, ServiceExitCode, CheckPoint, WaitHint, ProcessId, Flags;
    }

    private sealed class ServiceHandle() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial ServiceHandle OpenSCManager(string? machine, string? database, uint access);

    [LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial ServiceHandle OpenService(ServiceHandle manager, string name, uint access);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceStatusEx(ServiceHandle service, int level, out ServiceStatus status, int size, out int needed);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(nint service);

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedTcpTable(nint table, ref int size,
        [MarshalAs(UnmanagedType.Bool)] bool order, int family, int tableClass, uint reserved);
}
