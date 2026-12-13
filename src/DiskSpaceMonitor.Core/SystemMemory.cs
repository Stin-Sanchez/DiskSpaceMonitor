using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DiskSpaceMonitor.Core;

public sealed record ProcessMemoryInfo(string Name, int InstanceCount, long WorkingSetBytes);

public sealed record MemorySnapshot(
    long TotalPhysicalBytes,
    long AvailablePhysicalBytes,
    long VmmemBytes,
    IReadOnlyList<ProcessMemoryInfo> TopProcesses)
{
    public long UsedPhysicalBytes => Math.Max(0, TotalPhysicalBytes - AvailablePhysicalBytes);
    public long NonWslUsedBytes => Math.Max(0, UsedPhysicalBytes - VmmemBytes);
    public bool WslActive => VmmemBytes > 0;
}

/// <summary>Lee RAM total/libre de Windows, consumo de WSL (vmmem) y top procesos.</summary>
public static class SystemMemory
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    public static MemorySnapshot Capture(bool includeTopProcesses = false, int topCount = 6)
    {
        var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        long total = 0;
        long avail = 0;
        if (GlobalMemoryStatusEx(ref status))
        {
            total = (long)status.ullTotalPhys;
            avail = (long)status.ullAvailPhys;
        }

        if (!includeTopProcesses)
            return new MemorySnapshot(total, avail, GetVmmemWorkingSetBytes(), Array.Empty<ProcessMemoryInfo>());

        var byName = new Dictionary<string, (int Count, long Bytes)>(StringComparer.OrdinalIgnoreCase);
        long vmmem = 0;
        foreach (var proc in Process.GetProcesses())
        {
            using (proc)
            {
                try
                {
                    var name = proc.ProcessName;
                    var ws = proc.WorkingSet64;
                    if (name.Equals("vmmem", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("vmmemWSL", StringComparison.OrdinalIgnoreCase))
                    {
                        vmmem += ws;
                    }

                    if (byName.TryGetValue(name, out var existing))
                        byName[name] = (existing.Count + 1, existing.Bytes + ws);
                    else
                        byName[name] = (1, ws);
                }
                catch
                {
                }
            }
        }

        var top = byName
            .OrderByDescending(kv => kv.Value.Bytes)
            .Take(topCount)
            .Select(kv => new ProcessMemoryInfo(kv.Key, kv.Value.Count, kv.Value.Bytes))
            .ToList();

        return new MemorySnapshot(total, avail, vmmem, top);
    }

    public static void TrimCurrentProcessWorkingSet()
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            EmptyWorkingSet(current.Handle);
        }
        catch
        {
        }
    }

    public static long GetVmmemWorkingSetBytes()
    {
        long total = 0;
        foreach (var name in new[] { "vmmem", "vmmemWSL" })
        {
            try
            {
                foreach (var proc in Process.GetProcessesByName(name))
                {
                    using (proc)
                    {
                        try { total += proc.WorkingSet64; }
                        catch { /* proceso terminó */ }
                    }
                }
            }
            catch
            {
            }
        }
        return total;
    }
}
