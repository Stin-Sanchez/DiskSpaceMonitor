using System.Collections.Concurrent;

namespace DiskSpaceMonitor.Core;

public sealed record ProjectArtifact(
    string Path,
    string ProjectName,
    string Kind,
    long SizeBytes,
    DateTime LastWriteUtc);

/// <summary>
/// Busca carpetas regenerables de compilación y dependencias (node_modules, bin, obj, target, .venv...)
/// verificando que pertenezcan a un proyecto real antes de listarlas.
/// </summary>
public static class ProjectArtifactScanner
{
    private static readonly HashSet<string> SkipDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".hg", ".svn", "$RECYCLE.BIN", "System Volume Information",
    };

    public static Task<List<ProjectArtifact>> ScanAsync(
        string root,
        CancellationToken cancellationToken = default,
        IProgress<string>? progress = null)
    {
        return Task.Run(() => Scan(root, cancellationToken, progress), cancellationToken);
    }

    public static List<ProjectArtifact> Scan(
        string root,
        CancellationToken cancellationToken = default,
        IProgress<string>? progress = null)
    {
        var results = new ConcurrentBag<ProjectArtifact>();
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return new List<ProjectArtifact>();

        var queue = new ConcurrentQueue<string>();
        queue.Enqueue(root);
        var scanned = 0;

        while (queue.TryDequeue(out var current))
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            var count = Interlocked.Increment(ref scanned);
            if (count % 100 == 0)
                progress?.Report($"Explorando proyectos ({count:N0} carpetas)...");

            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(current);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var sub in subDirs)
            {
                if (cancellationToken.IsCancellationRequested)
                    break;

                DirectoryInfo info;
                try
                {
                    info = new DirectoryInfo(sub);
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    continue;
                }

                var name = info.Name;
                if (SkipDirectories.Contains(name))
                    continue;

                var kind = ClassifyIfSafeProjectArtifact(current, sub, name);
                if (kind is not null)
                {
                    var (size, lastWrite) = MeasureDirectory(sub, cancellationToken);
                    if (size > 0)
                    {
                        var projectName = Path.GetFileName(current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                        results.Add(new ProjectArtifact(sub, projectName, kind, size, lastWrite));
                    }
                    continue; // No descender dentro de node_modules/.venv/etc.
                }

                queue.Enqueue(sub);
            }
        }

        return results.OrderByDescending(a => a.SizeBytes).ToList();
    }

    /// <summary>
    /// Devuelve el tipo si la carpeta es un artefacto de proyecto verificable (evita tocar carpetas "bin" genéricas).
    /// </summary>
    public static string? ClassifyIfSafeProjectArtifact(string parentDir, string artifactDir, string folderName)
    {
        if (folderName.Equals("node_modules", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(Path.Combine(parentDir, "package.json")))
            return "Node (node_modules)";

        if ((folderName.Equals(".next", StringComparison.OrdinalIgnoreCase) ||
             folderName.Equals(".nuxt", StringComparison.OrdinalIgnoreCase) ||
             folderName.Equals(".turbo", StringComparison.OrdinalIgnoreCase)) &&
            File.Exists(Path.Combine(parentDir, "package.json")))
            return $"Frontend ({folderName})";

        if ((folderName.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
             folderName.Equals("obj", StringComparison.OrdinalIgnoreCase)) &&
            HasDotNetProject(parentDir))
            return $".NET ({folderName})";

        if (folderName.Equals("target", StringComparison.OrdinalIgnoreCase) &&
            (File.Exists(Path.Combine(parentDir, "pom.xml")) ||
             File.Exists(Path.Combine(parentDir, "Cargo.toml"))))
            return File.Exists(Path.Combine(parentDir, "pom.xml")) ? "Maven (target)" : "Rust (target)";

        if (folderName.Equals(".gradle", StringComparison.OrdinalIgnoreCase) &&
            (File.Exists(Path.Combine(parentDir, "build.gradle")) ||
             File.Exists(Path.Combine(parentDir, "build.gradle.kts"))))
            return "Gradle (.gradle)";

        if ((folderName.Equals(".venv", StringComparison.OrdinalIgnoreCase) ||
             folderName.Equals("venv", StringComparison.OrdinalIgnoreCase)) &&
            (File.Exists(Path.Combine(artifactDir, "pyvenv.cfg")) ||
             File.Exists(Path.Combine(parentDir, "pyproject.toml")) ||
             File.Exists(Path.Combine(parentDir, "requirements.txt"))))
            return $"Python ({folderName})";

        return null;
    }

    private static bool HasDotNetProject(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly).Any() ||
                   Directory.EnumerateFiles(dir, "*.fsproj", SearchOption.TopDirectoryOnly).Any() ||
                   Directory.EnumerateFiles(dir, "*.vbproj", SearchOption.TopDirectoryOnly).Any();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private static (long Size, DateTime LastWriteUtc) MeasureDirectory(string dir, CancellationToken cancellationToken)
    {
        long total = 0;
        var newest = DateTime.MinValue;
        var stack = new Stack<string>();
        stack.Push(dir);

        while (stack.Count > 0)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            var current = stack.Pop();
            try
            {
                foreach (var entry in new DirectoryInfo(current).EnumerateFileSystemInfos())
                {
                    if (entry is DirectoryInfo sub)
                    {
                        if ((sub.Attributes & FileAttributes.ReparsePoint) == 0)
                            stack.Push(sub.FullName);
                    }
                    else if (entry is FileInfo file)
                    {
                        total += file.Length;
                        if (file.LastWriteTimeUtc > newest)
                            newest = file.LastWriteTimeUtc;
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
            }
        }

        if (newest == DateTime.MinValue)
        {
            try { newest = Directory.GetLastWriteTimeUtc(dir); } catch { }
        }

        return (total, newest);
    }
}
