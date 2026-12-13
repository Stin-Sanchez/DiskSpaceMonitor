using System.Security.Principal;

namespace DiskSpaceMonitor.Core;

public sealed record CompactOutcome(bool Success, long BeforeBytes, long AfterBytes, string Message)
{
    public long FreedBytes => Math.Max(0, BeforeBytes - AfterBytes);
}

/// <summary>
/// Compacta un .vhdx (WSL/Docker no lo encogen solos). Requiere administrador y
/// que la distro esté detenida; usa <c>diskpart</c> porque funciona sin el módulo Hyper-V.
/// </summary>
public static class VirtualDiskCompactor
{
    public static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static CompactOutcome Compact(VirtualDiskInfo disk, IProgress<string>? progress = null)
    {
        var before = Size(disk.Path);
        if (!IsElevated())
            return new CompactOutcome(false, before, before, "Se requieren permisos de administrador.");

        progress?.Report("Deteniendo WSL...");
        WslCli.Shutdown();

        var wasSparse = IsSparse(disk.Path);
        if (wasSparse)
        {
            progress?.Report("Desactivando modo disperso temporalmente...");
            if (disk.Kind == VirtualDiskKind.WslDistro)
                WslCli.SetSparse(disk.Name, false);
            if (IsSparse(disk.Path))
                ProcessRunner.Run("fsutil.exe", new[] { "sparse", "setflag", disk.Path, "0" }, 30000);
        }

        var scriptPath = Path.Combine(Path.GetTempPath(), $"dsm-compact-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(scriptPath, BuildDiskpartScript(disk.Path));
            progress?.Report("Compactando...");
            var result = ProcessRunner.Run("diskpart.exe", $"/s \"{scriptPath}\"", 600000);
            var after = Size(disk.Path);

            if (wasSparse && disk.Kind == VirtualDiskKind.WslDistro)
            {
                progress?.Report("Restaurando modo disperso...");
                WslCli.SetSparse(disk.Name, true);
            }

            if (result.Success)
                return new CompactOutcome(true, before, after, "Disco compactado.");

            var detail = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
            return new CompactOutcome(false, before, after, $"diskpart falló: {detail.Trim()}");
        }
        finally
        {
            try { File.Delete(scriptPath); } catch { /* temporal */ }
        }
    }

    public static bool IsSparse(string path)
    {
        try
        {
            return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.SparseFile) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static string BuildDiskpartScript(string vhdxPath) =>
        $"select vdisk file=\"{vhdxPath}\"\r\n" +
        "attach vdisk readonly\r\n" +
        "compact vdisk\r\n" +
        "detach vdisk\r\n" +
        "exit\r\n";

    private static long Size(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }
}
