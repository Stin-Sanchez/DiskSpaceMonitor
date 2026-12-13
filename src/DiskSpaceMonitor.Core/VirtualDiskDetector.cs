using Microsoft.Win32;

namespace DiskSpaceMonitor.Core;

public enum VirtualDiskKind
{
    WslDistro,
    DockerDesktop,
    HyperV,
    Emulator,
    Other,
}

public sealed record VirtualDiskInfo(
    string Name,
    VirtualDiskKind Kind,
    string Path,
    long SizeBytes,
    DateTime LastWriteTimeUtc,
    bool InUse);

/// <summary>
/// Encuentra los discos virtuales que suelen llenar Windows: distros WSL (registro Lxss),
/// Docker Desktop (WSL v2) y otros .vhdx/.vhd conocidos (Hyper-V, C:\WSL, Packages).
/// </summary>
public static class VirtualDiskDetector
{
    public static IReadOnlyList<VirtualDiskInfo> Detect()
    {
        var byPath = new Dictionary<string, VirtualDiskInfo>(StringComparer.OrdinalIgnoreCase);

        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var distro in WslCli.ListDistros())
            if (distro.IsRunning)
                running.Add(distro.Name);

        foreach (var (name, basePath) in ReadWslRegistry())
        {
            var vhdx = ResolveWslVhdxPath(basePath);
            if (vhdx is null)
                continue;
            Add(byPath, new VirtualDiskInfo(
                name, VirtualDiskKind.WslDistro, vhdx, FileSize(vhdx), LastWrite(vhdx), running.Contains(name)));
        }

        var dockerRoot = Path.Combine(LocalAppData, "Docker");
        foreach (var path in FindVirtualDisks(dockerRoot, 3))
            Add(byPath, new VirtualDiskInfo(
                Path.GetFileName(path), VirtualDiskKind.DockerDesktop, path, FileSize(path), LastWrite(path), false));

        foreach (var root in KnownRoots())
        {
            if (!Directory.Exists(root))
                continue;
            foreach (var path in FindVirtualDisks(root, 3))
                Add(byPath, new VirtualDiskInfo(
                    Path.GetFileName(path), VirtualDiskKind.HyperV, path, FileSize(path), LastWrite(path), false));
        }

        var driveRoots = DriveInfo.GetDrives()
            .Where(d => d.IsReady && d.DriveType == DriveType.Fixed)
            .Select(d => d.Name);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        foreach (var path in FindEmulatorDisks(driveRoots, LocalAppData, programData))
            Add(byPath, new VirtualDiskInfo(
                EmulatorDisplayName(path), VirtualDiskKind.Emulator, path, FileSize(path), LastWrite(path), false));

        return byPath.Values.OrderByDescending(d => d.SizeBytes).ToList();
    }

    private static string LocalAppData =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static IEnumerable<string> KnownRoots()
    {
        yield return @"C:\WSL";
        yield return Path.Combine(LocalAppData, "Packages");
        yield return @"C:\ProgramData\Microsoft\Windows\Hyper-V";
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments),
            "Hyper-V", "Virtual hard disks");
    }

    /// <summary>Lee las distros instaladas desde <c>HKCU\...\Lxss</c> (nombre + carpeta base).</summary>
    public static IEnumerable<(string Name, string BasePath)> ReadWslRegistry()
    {
        var results = new List<(string, string)>();
        try
        {
            using var lxss = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Lxss");
            if (lxss is null)
                return results;

            foreach (var subKeyName in lxss.GetSubKeyNames())
            {
                using var sub = lxss.OpenSubKey(subKeyName);
                var name = sub?.GetValue("DistroName") as string;
                var basePath = sub?.GetValue("BasePath") as string;
                if (string.IsNullOrEmpty(basePath))
                    continue;
                var resolved = ResolveDistroName(name, basePath);
                if (!string.IsNullOrEmpty(resolved))
                    results.Add((resolved, basePath));
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Sin acceso al registro: no hay distros que reportar.
        }
        return results;
    }

    /// <summary>
    /// Las versiones nuevas de WSL dejan <c>DistroName</c> vacío en el registro; en ese caso
    /// el nombre se deduce del último componente del <c>BasePath</c> (p. ej. <c>C:\WSL\Alpine</c>).
    /// </summary>
    public static string ResolveDistroName(string? distroName, string basePath)
    {
        if (!string.IsNullOrWhiteSpace(distroName))
            return distroName;
        var trimmed = basePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.GetFileName(trimmed);
    }

    /// <summary>Deduce la ruta del <c>ext4.vhdx</c> a partir del BasePath de una distro.</summary>
    public static string? ResolveWslVhdxPath(string basePath)
    {
        if (string.IsNullOrWhiteSpace(basePath))
            return null;

        if (basePath.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase) && File.Exists(basePath))
            return basePath;

        var direct = Path.Combine(basePath, "ext4.vhdx");
        if (File.Exists(direct))
            return direct;

        var nested = Path.Combine(basePath, "LocalState", "ext4.vhdx");
        if (File.Exists(nested))
            return nested;

        try
        {
            return Directory.EnumerateFiles(basePath, "*.vhdx", SearchOption.TopDirectoryOnly).FirstOrDefault();
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>Busca archivos .vhdx/.vhd bajo <paramref name="root"/> sin entrar en reparse points.</summary>
    public static IEnumerable<string> FindVirtualDisks(string root, int maxDepth) =>
        FindDisksByExtensions(root, maxDepth, ".vhdx", ".vhd");

    /// <summary>Detecta discos virtuales de emuladores Android (.vmdk/.vdi/.qcow2) en rutas conocidas.</summary>
    public static IEnumerable<string> FindEmulatorDisks(
        IEnumerable<string> driveRoots,
        string localAppData,
        string programData)
    {
        var candidateRoots = new List<string>();
        foreach (var drive in driveRoots)
        {
            if (!Directory.Exists(drive))
                continue;
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(drive, "LDPlayer*", SearchOption.TopDirectoryOnly))
                    candidateRoots.Add(dir);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
            }
        }

        if (!string.IsNullOrEmpty(localAppData))
            candidateRoots.Add(Path.Combine(localAppData, "Android", "Sdk", "avd"));

        if (!string.IsNullOrEmpty(programData))
            candidateRoots.Add(Path.Combine(programData, "BlueStacks_nxt", "Engine"));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<string>();
        foreach (var root in candidateRoots)
        {
            foreach (var path in FindDisksByExtensions(root, 3, ".vmdk", ".vdi", ".qcow2"))
            {
                if (seen.Add(path))
                    results.Add(path);
            }
        }
        return results;
    }

    private static string EmulatorDisplayName(string path)
    {
        var parent = Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty);
        var file = Path.GetFileName(path);
        return string.IsNullOrEmpty(parent) ? file : $"{parent}/{file}";
    }

    private static IEnumerable<string> FindDisksByExtensions(string root, int maxDepth, params string[] extensions)
    {
        var found = new List<string>();
        if (!Directory.Exists(root))
            return found;

        var allowed = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
        Walk(root, 0);
        return found;

        void Walk(string dir, int depth)
        {
            if (depth > maxDepth)
                return;

            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    if (allowed.Contains(Path.GetExtension(file)))
                        found.Add(file);
                }

                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    if ((new DirectoryInfo(sub).Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;
                    Walk(sub, depth + 1);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
            }
        }
    }

    private static void Add(IDictionary<string, VirtualDiskInfo> map, VirtualDiskInfo info)
    {
        if (!map.ContainsKey(info.Path))
            map[info.Path] = info;
    }

    private static long FileSize(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static DateTime LastWrite(string path)
    {
        try { return File.GetLastWriteTimeUtc(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DateTime.MinValue; }
    }
}
