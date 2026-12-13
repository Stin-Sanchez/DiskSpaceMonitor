namespace DiskSpaceMonitor.Core;

public sealed record CleanupCandidate(
    string RuleName,
    string Path,
    long SizeBytes,
    DateTime LastWriteUtc,
    bool IsDirectory,
    CleanupAction Action,
    bool RequiresAdmin);

public sealed record CleanupExecution(int Deleted, int Failed, long CandidateBytes);

/// <summary>Avance de una limpieza, para mostrar estado en vivo (heurística de visibilidad).</summary>
public sealed record CleanupProgress(int Done, int Total, long FreedBytes, string CurrentPath);

/// <summary>Arma la vista previa (qué se borraría) y ejecuta una limpieza por reglas.</summary>
public static class CleanupPlanner
{
    public static List<CleanupCandidate> Plan(IEnumerable<CleanupRule> rules, IProgress<string>? progress = null)
    {
        var candidates = new List<CleanupCandidate>();
        foreach (var rule in rules)
        {
            if (!rule.Enabled)
                continue;

            var root = CleanupRuleStore.ExpandPath(rule.Path);
            if (!Directory.Exists(root))
                continue;

            progress?.Report($"Analizando {rule.Name}...");
            candidates.AddRange(PlanRule(rule, root));
        }

        return candidates
            .OrderByDescending(c => c.SizeBytes)
            .ToList();
    }

    private static IEnumerable<CleanupCandidate> PlanRule(CleanupRule rule, string root)
    {
        var cutoff = rule.MinAgeDays > 0 ? DateTime.UtcNow.AddDays(-rule.MinAgeDays) : DateTime.MaxValue;
        var results = new List<CleanupCandidate>();

        if (rule.IncludeDirectories)
        {
            // Entradas de primer nivel: borrar una carpeta arrastra todo su contenido, así que
            // no se baja recursivamente (evita doble conteo y borrados que fallan al padre).
            foreach (var entry in EnumerateEntriesSafe(root, rule.Pattern))
            {
                var isDirectory = Directory.Exists(entry);
                var size = isDirectory ? DirectorySize(entry) : FileSize(entry);
                var lastWrite = LastWrite(entry);

                if (size < rule.MinSizeBytes)
                    continue;
                if (rule.MinAgeDays > 0 && lastWrite > cutoff)
                    continue;

                results.Add(new CleanupCandidate(rule.Name, entry, size, lastWrite, isDirectory, rule.Action, rule.RequiresAdmin));
            }

            return results;
        }

        var option = rule.Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        foreach (var file in EnumerateFilesSafe(root, rule.Pattern, option))
        {
            var size = FileSize(file);
            var lastWrite = LastWrite(file);
            if (size < rule.MinSizeBytes)
                continue;
            if (rule.MinAgeDays > 0 && lastWrite > cutoff)
                continue;

            results.Add(new CleanupCandidate(rule.Name, file, size, lastWrite, false, rule.Action, rule.RequiresAdmin));
        }

        return results;
    }

    public static CleanupExecution Execute(
        IEnumerable<CleanupCandidate> candidates,
        IProgress<CleanupProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var list = candidates as IReadOnlyList<CleanupCandidate> ?? candidates.ToList();
        var total = list.Count;
        var deleted = 0;
        var failed = 0;
        long candidateBytes = 0;

        for (var i = 0; i < list.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            var candidate = list[i];
            progress?.Report(new CleanupProgress(i, total, candidateBytes, candidate.Path));

            var ok = candidate.Action == CleanupAction.Permanent
                ? PermanentDelete.Delete(candidate.Path)
                : SilentRecycle.Delete(candidate.Path);

            if (ok)
            {
                deleted++;
                candidateBytes += candidate.SizeBytes;
            }
            else
            {
                failed++;
            }
        }

        progress?.Report(new CleanupProgress(deleted + failed, total, candidateBytes, string.Empty));
        return new CleanupExecution(deleted, failed, candidateBytes);
    }

    private static IEnumerable<string> EnumerateFilesSafe(string root, string pattern, SearchOption option)
    {
        try
        {
            return Directory.EnumerateFiles(root, pattern, option).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>Archivos y carpetas del primer nivel que matchean el patrón.</summary>
    private static IEnumerable<string> EnumerateEntriesSafe(string root, string pattern)
    {
        try
        {
            return Directory.EnumerateFiles(root, pattern, SearchOption.TopDirectoryOnly)
                .Concat(Directory.EnumerateDirectories(root, pattern, SearchOption.TopDirectoryOnly))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Array.Empty<string>();
        }
    }

    private static long DirectorySize(string dir)
    {
        long total = 0;
        try
        {
            foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                if (entry is DirectoryInfo subdirectory)
                {
                    if ((subdirectory.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;
                    total += DirectorySize(subdirectory.FullName);
                }
                else if (entry is FileInfo file)
                {
                    total += file.Length;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return total;
    }

    private static long FileSize(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static DateTime LastWrite(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.GetLastWriteTimeUtc(path) : File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }
}
