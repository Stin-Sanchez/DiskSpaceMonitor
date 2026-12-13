using System.Text.Json;

namespace DiskSpaceMonitor.Core;

public sealed class ScanSnapshot
{
    public DateTime CapturedAtUtc { get; set; }
    public string Root { get; set; } = string.Empty;
    public long TotalBytes { get; set; }
    public Dictionary<string, long> Folders { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record FolderGrowth(string Path, long PreviousBytes, long CurrentBytes)
{
    public long DeltaBytes => CurrentBytes - PreviousBytes;
}

/// <summary>
/// Guarda snapshots compactos de carpetas (hasta profundidad 3) para detectar en qué se fue el espacio
/// entre un escaneo y el siguiente.
/// </summary>
public static class ScanSnapshotStore
{
    private const int MaxDepth = 3;
    private const long MinTrackedFolderBytes = 10L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public static string SnapshotDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DiskSpaceMonitor", "snapshots");

    public static string PathForDrive(string root, string? directory = null)
    {
        var baseDir = directory ?? SnapshotDirectory;
        var safeName = new string(root.Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrEmpty(safeName))
            safeName = "drive";
        return Path.Combine(baseDir, $"{safeName.ToLowerInvariant()}.json");
    }

    public static ScanSnapshot Capture(string root, long totalBytes, IReadOnlyDictionary<string, long> sizeMap, DateTime? nowUtc = null)
    {
        var normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var folders = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        foreach (var (path, size) in sizeMap)
        {
            if (size < MinTrackedFolderBytes)
                continue;

            var depth = RelativeDepth(normalizedRoot, path);
            if (depth is >= 1 and <= MaxDepth)
                folders[path] = size;
        }

        return new ScanSnapshot
        {
            CapturedAtUtc = nowUtc ?? DateTime.UtcNow,
            Root = root,
            TotalBytes = totalBytes,
            Folders = folders,
        };
    }

    public static List<FolderGrowth> Compare(
        ScanSnapshot? previous,
        IReadOnlyDictionary<string, long> currentSizeMap,
        string root,
        long minDeltaBytes = 50L * 1024 * 1024,
        int maxItems = 5)
    {
        if (previous is null || previous.Folders.Count == 0)
            return new List<FolderGrowth>();

        var normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var growth = new List<FolderGrowth>();

        foreach (var (path, currentSize) in currentSizeMap)
        {
            var depth = RelativeDepth(normalizedRoot, path);
            if (depth is < 1 or > MaxDepth)
                continue;

            previous.Folders.TryGetValue(path, out var previousSize);
            var delta = currentSize - previousSize;
            if (delta >= minDeltaBytes)
                growth.Add(new FolderGrowth(path, previousSize, currentSize));
        }

        // Evita listar padre e hija cuando ambos crecieron igual: prioriza la ruta más específica (más profunda)
        // o simplemente ordena por delta, filtrando ancestros directos de una carpeta ya elegida con crecimiento similar.
        growth.Sort((a, b) => b.DeltaBytes.CompareTo(a.DeltaBytes));

        var selected = new List<FolderGrowth>();
        foreach (var candidate in growth)
        {
            var hasMoreSpecificChild = growth.Any(other =>
                !string.Equals(other.Path, candidate.Path, StringComparison.OrdinalIgnoreCase) &&
                other.Path.StartsWith(candidate.Path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                other.DeltaBytes >= candidate.DeltaBytes * 0.7);
            if (hasMoreSpecificChild)
                continue;

            selected.Add(candidate);
            if (selected.Count >= maxItems)
                break;
        }

        return selected;
    }

    public static ScanSnapshot? Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            return JsonSerializer.Deserialize<ScanSnapshot>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void Save(string path, ScanSnapshot snapshot)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, JsonSerializer.Serialize(snapshot, JsonOptions));
    }

    private static int RelativeDepth(string normalizedRoot, string path)
    {
        var clean = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (clean.Length <= normalizedRoot.Length)
            return 0;

        if (!clean.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            return int.MaxValue;

        var rest = clean.Substring(normalizedRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (rest.Length == 0)
            return 0;

        return rest.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length;
    }
}
