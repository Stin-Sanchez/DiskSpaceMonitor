using System.Runtime.InteropServices;

namespace DiskSpaceMonitor.Core;

/// <summary>
/// Envía un archivo o carpeta a la Papelera de reciclaje de forma totalmente silenciosa.
/// <see cref="Microsoft.VisualBasic.FileIO.FileSystem"/> no permite desactivar sus diálogos
/// (el archivo en uso abre un modal), así que se usa <c>SHFileOperation</c> con
/// <c>FOF_NOERRORUI | FOF_SILENT | FOF_NOCONFIRMATION</c>. Devuelve false en vez de lanzar.
/// </summary>
public static class SilentRecycle
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOCONFIRMMKDIR = 0x0200;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT fileOp);

    /// <summary>true si la operación se completó; false si el elemento estaba en uso o sin permiso.</summary>
    public static bool Delete(string path)
    {
        var operation = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            // La lista en pFrom debe terminar en doble nulo; el marshaller agrega uno, este es el otro.
            pFrom = path + "\0",
            pTo = null,
            fFlags = FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR | FOF_NOERRORUI,
        };

        var result = SHFileOperation(ref operation);
        return result == 0 && !operation.fAnyOperationsAborted;
    }
}
