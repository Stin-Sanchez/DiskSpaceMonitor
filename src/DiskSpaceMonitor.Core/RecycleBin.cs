using System.Runtime.InteropServices;

namespace DiskSpaceMonitor.Core;

public static class RecycleBin
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SHQueryRBInfo
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQueryRBInfo pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    private const uint SherbNoconfirmation = 0x00000001;
    private const uint SherbNoprogressui = 0x00000002;
    private const uint SherbNosound = 0x00000004;

    public static long GetSize()
    {
        var info = new SHQueryRBInfo { cbSize = Marshal.SizeOf<SHQueryRBInfo>() };
        var result = SHQueryRecycleBin(null, ref info);
        return result == 0 ? info.i64Size : 0;
    }

    public static long GetItemCount()
    {
        var info = new SHQueryRBInfo { cbSize = Marshal.SizeOf<SHQueryRBInfo>() };
        var result = SHQueryRecycleBin(null, ref info);
        return result == 0 ? info.i64NumItems : 0;
    }

    public static void Empty()
    {
        var flags = SherbNoconfirmation | SherbNoprogressui | SherbNosound;
        SHEmptyRecycleBin(IntPtr.Zero, null, flags);
    }
}
