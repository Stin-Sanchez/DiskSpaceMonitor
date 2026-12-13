using System.IO.Compression;

namespace DiskSpaceMonitor.Core;

public sealed record ArchiveDbHit(
    string ArchivePath,
    long ArchiveSize,
    DateTime LastWriteUtc,
    int DbFileCount,
    long DbUncompressedBytes,
    IReadOnlyList<string> DbNames);

public sealed record ArchiveScanProgress(int Done, int Total, string CurrentPath);

/// <summary>
/// Detecta qué archivos comprimidos contienen bases de datos (.bak, .dump, .sql, .mdf...).
/// .zip/.jar se leen nativo; .rar requiere UnRAR.exe o 7z.exe (WinRAR/7-Zip).
/// </summary>
public static class ArchiveInspector
{
    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".rar", ".zip", ".jar", ".war", ".ear", ".7z", ".tar", ".gz", ".tgz",
    };

    private static readonly string[] UnRarCandidates =
    {
        @"C:\Program Files\WinRAR\UnRAR.exe",
        @"C:\Program Files (x86)\WinRAR\UnRAR.exe",
        @"C:\Program Files\WinRAR\Rar.exe",
        @"C:\Program Files (x86)\WinRAR\Rar.exe",
    };

    /// <summary>Comprimidos por debajo de este tamaño no vale la pena analizarlos.</summary>
    public const long MinInterestingSize = 1 * 1024 * 1024;

    public static bool IsArchiveExtension(string extension) =>
        ArchiveExtensions.Contains(extension.StartsWith('.') ? extension : "." + extension);

    public static string? FindUnRar()
    {
        foreach (var candidate in UnRarCandidates)
            if (File.Exists(candidate))
                return candidate;

        var result = ProcessRunner.Run("where.exe", new[] { "unrar" }, 5000);
        if (result.Success)
        {
            var first = result.StandardOutput
                .Replace("\r", string.Empty)
                .Split('\n')
                .Select(line => line.Trim())
                .FirstOrDefault(line => line.Length > 0 && File.Exists(line));
            if (first is not null)
                return first;
        }

        return null;
    }

    public static List<ArchiveDbHit> Scan(
        IEnumerable<string> archivePaths,
        IProgress<ArchiveScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var list = archivePaths as IReadOnlyList<string> ?? archivePaths.ToList();
        var unrar = FindUnRar();
        var hits = new List<ArchiveDbHit>();

        for (var i = 0; i < list.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            progress?.Report(new ArchiveScanProgress(i, list.Count, list[i]));
            try
            {
                var hit = Inspect(list[i], unrar);
                if (hit is not null)
                    hits.Add(hit);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
            }
        }

        return hits.OrderByDescending(h => h.ArchiveSize).ToList();
    }

    public static ArchiveDbHit? Inspect(string archivePath, string? unrarPath)
    {
        var extension = Path.GetExtension(archivePath).ToLowerInvariant();
        var archiveSize = FileSize(archivePath);
        var lastWrite = LastWrite(archivePath);

        List<(string Name, long Size)> entries;
        if (extension is ".zip" or ".jar" or ".war" or ".ear")
        {
            entries = ReadZip(archivePath);
        }
        else if (extension == ".rar")
        {
            if (string.IsNullOrEmpty(unrarPath))
                return null;
            var result = ProcessRunner.Run(unrarPath, new[] { "lt", archivePath }, 60000);
            if (string.IsNullOrEmpty(result.StandardOutput))
                return null;
            entries = ParseUnRarList(result.StandardOutput);
        }
        else
        {
            return null;
        }

        var dbEntries = entries
            .Where(e => !string.IsNullOrEmpty(e.Name) && DbArtifacts.IsDatabaseExtension(Path.GetExtension(e.Name)))
            .ToList();

        if (dbEntries.Count == 0)
            return null;

        return new ArchiveDbHit(
            archivePath,
            archiveSize,
            lastWrite,
            dbEntries.Count,
            dbEntries.Sum(e => e.Size),
            dbEntries.Select(e => e.Name).Take(50).ToList());
    }

    private static List<(string Name, long Size)> ReadZip(string path)
    {
        var entries = new List<(string, long)>();
        using var archive = ZipFile.OpenRead(path);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
                continue;
            entries.Add((entry.FullName, entry.Length));
        }
        return entries;
    }

    /// <summary>
    /// Parsea la salida de <c>unrar lt</c> por posición (Nombre / Tipo / Tamaño), para no
    /// depender del idioma de los rótulos.
    /// </summary>
    public static List<(string Name, long Size)> ParseUnRarList(string output)
    {
        var entries = new List<(string, long)>();
        var block = new List<string>();

        void Flush()
        {
            if (block.Count >= 3)
            {
                var name = ValueAfterColon(block[0]);
                var sizeText = ValueAfterColon(block[2]);
                if (!string.IsNullOrEmpty(name) && long.TryParse(sizeText, out var size))
                    entries.Add((name, size));
            }
            block.Clear();
        }

        foreach (var rawLine in output.Replace("\r", string.Empty).Split('\n'))
        {
            if (rawLine.Trim().Length == 0)
                Flush();
            else
                block.Add(rawLine);
        }
        Flush();

        return entries;
    }

    private static string ValueAfterColon(string line)
    {
        var index = line.IndexOf(':');
        return index >= 0 ? line[(index + 1)..].Trim() : string.Empty;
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
