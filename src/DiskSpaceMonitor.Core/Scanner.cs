using System.Collections.Concurrent;

namespace DiskSpaceMonitor.Core;

public class ScanResult
{
    public Dictionary<string, long> SizeMap { get; } = new();
    public int InaccessibleCount { get; set; }
    public bool Cancelled { get; set; }
    public int DirectoriesScanned { get; set; }
    public int FilesScanned { get; set; }

    /// <summary>Suma de todo lo escaneado (puede ser menor al tamaño real si hubo elementos sin acceso).</summary>
    public long TotalBytes { get; set; }

    /// <summary>Top-N archivos más grandes, de mayor a menor. Se llena según <see cref="ScanOptions.TopFileCount"/>.</summary>
    public List<FileEntry> LargestFiles { get; set; } = new();

    /// <summary>Espacio agregado por extensión, de mayor a menor.</summary>
    public List<ExtensionStat> Extensions { get; set; } = new();

    /// <summary>Archivos de bases de datos encontrados (sin tope de "más grandes").</summary>
    public List<FileEntry> DatabaseFiles { get; set; } = new();

    /// <summary>Comprimidos (.rar/.zip/...) candidatos a contener bases de datos.</summary>
    public List<FileEntry> ArchiveFiles { get; set; } = new();

    /// <summary>Capacidad de la unidad escaneada (null si no se pudo consultar).</summary>
    public DriveSpace? Drive { get; set; }
}

internal struct ExtensionAccumulator
{
    public long Size;
    public int Count;
}

public record ScanProgress(int DirectoriesScanned, int FilesScanned);

public static class Scanner
{
    private const int ProgressReportInterval = 250;
    private const int MaxDatabaseFiles = 20000;
    private const int MaxArchiveFiles = 5000;

    public static List<string> ListDrives()
    {
        return DriveInfo.GetDrives()
            .Where(d => d.IsReady)
            .Select(d => d.Name)
            .ToList();
    }

    /// <summary>Capacidad total/libre de la unidad que contiene <paramref name="path"/>.</summary>
    public static DriveSpace? GetDriveSpace(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root))
                return null;

            var drive = new DriveInfo(root);
            if (!drive.IsReady)
                return null;

            return new DriveSpace(drive.Name, drive.TotalSize, drive.TotalFreeSpace);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static Task<ScanResult> BuildSizeMapAsync(
        string root,
        CancellationToken cancellationToken = default,
        IProgress<ScanProgress>? progress = null,
        ScanOptions? options = null)
    {
        options ??= ScanOptions.Default;
        return Task.Run(() => Scan(root, cancellationToken, progress, options));
    }

    private static ScanResult Scan(
        string root,
        CancellationToken cancellationToken,
        IProgress<ScanProgress>? progress,
        ScanOptions options)
    {
        var result = new ScanResult();
        var workerCount = Math.Clamp(options.MaxDegreeOfParallelism, 1, 64);
        var states = new WorkerState[workerCount];
        for (var i = 0; i < workerCount; i++)
            states[i] = new WorkerState();

        var dirsDone = 0;
        var filesDone = new int[1];
        var pending = new int[1] { 1 };
        var progressLock = new object();

        using var queue = new BlockingCollection<string>(new ConcurrentQueue<string>());
        queue.Add(root);

        var workers = new Task[workerCount];
        for (var i = 0; i < workerCount; i++)
        {
            var state = states[i];
            workers[i] = Task.Run(() =>
            {
                try
                {
                    foreach (var dir in queue.GetConsumingEnumerable(cancellationToken))
                    {
                        try
                        {
                            ProcessDirectory(dir, state, options, queue, pending, filesDone, cancellationToken);
                        }
                        finally
                        {
                            var done = Interlocked.Increment(ref dirsDone);
                            if (done % ProgressReportInterval == 0)
                            {
                                lock (progressLock)
                                {
                                    progress?.Report(new ScanProgress(
                                        Volatile.Read(ref dirsDone),
                                        Volatile.Read(ref filesDone[0])));
                                }
                            }

                            if (Interlocked.Decrement(ref pending[0]) == 0)
                                CompleteQueue(queue);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // Cancelación: se conserva lo escaneado hasta ahora.
                }
                catch (InvalidOperationException)
                {
                    // La cola se cerró mientras se intentaba agregar.
                }
            }, CancellationToken.None);
        }

        try
        {
            Task.WaitAll(workers);
        }
        catch (AggregateException)
        {
        }

        result.Cancelled = cancellationToken.IsCancellationRequested;
        MergeInto(result, states, options);

        progress?.Report(new ScanProgress(result.DirectoriesScanned, result.FilesScanned));
        result.Drive = GetDriveSpace(root);
        return result;
    }

    private static void CompleteQueue(BlockingCollection<string> queue)
    {
        try
        {
            queue.CompleteAdding();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static void ProcessDirectory(
        string dir,
        WorkerState state,
        ScanOptions options,
        BlockingCollection<string> queue,
        int[] pending,
        int[] filesDone,
        CancellationToken cancellationToken)
    {
        long total = 0;
        try
        {
            // EnumerateFileSystemInfos reutiliza los datos de la enumeración del SO:
            // evita un stat extra por archivo/carpeta (era el gran costo del escaneo).
            foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                if (entry is DirectoryInfo)
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;

                    Interlocked.Increment(ref pending[0]);
                    state.Parent[entry.FullName] = dir;
                    queue.Add(entry.FullName);
                }
                else if (entry is FileInfo file)
                {
                    long size = file.Length;
                    total += size;
                    state.Files++;
                    state.TotalBytes += size;
                    Interlocked.Increment(ref filesDone[0]);

                    var extension = file.Extension.ToLowerInvariant();
                    var key = string.IsNullOrEmpty(extension) ? FileTypeCategories.NoExtension : extension;
                    if (state.Extensions.TryGetValue(key, out var accumulator))
                    {
                        accumulator.Size += size;
                        accumulator.Count++;
                        state.Extensions[key] = accumulator;
                    }
                    else
                    {
                        state.Extensions[key] = new ExtensionAccumulator { Size = size, Count = 1 };
                    }

                    if (options.TopFileCount > 0 && size >= options.MinFileSizeBytes)
                    {
                        state.Heap.Enqueue(new FileEntry(file.FullName, size, file.LastWriteTimeUtc), size);
                        if (state.Heap.Count > options.TopFileCount)
                            state.Heap.Dequeue();
                    }

                    if (state.DatabaseFiles.Count < MaxDatabaseFiles && DbArtifacts.IsDatabaseExtension(extension))
                        state.DatabaseFiles.Add(new FileEntry(file.FullName, size, file.LastWriteTimeUtc));

                    if (size >= ArchiveInspector.MinInterestingSize &&
                        state.ArchiveFiles.Count < MaxArchiveFiles &&
                        ArchiveInspector.IsArchiveExtension(extension))
                        state.ArchiveFiles.Add(new FileEntry(file.FullName, size, file.LastWriteTimeUtc));
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            state.Inaccessible++;
            return;
        }

        state.Dirs++;
        state.OwnBytes[dir] = total;
    }

    private static void MergeInto(ScanResult result, WorkerState[] states, ScanOptions options)
    {
        var ownBytes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var parent = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var extensions = new Dictionary<string, ExtensionAccumulator>(StringComparer.OrdinalIgnoreCase);
        var databaseFiles = new List<FileEntry>();
        var archiveFiles = new List<FileEntry>();
        var topFiles = new List<FileEntry>();

        foreach (var state in states)
        {
            result.InaccessibleCount += state.Inaccessible;
            result.DirectoriesScanned += state.Dirs;
            result.FilesScanned += state.Files;
            result.TotalBytes += state.TotalBytes;

            foreach (var pair in state.OwnBytes)
                ownBytes[pair.Key] = pair.Value;
            foreach (var pair in state.Parent)
                parent[pair.Key] = pair.Value;

            foreach (var pair in state.Extensions)
            {
                if (extensions.TryGetValue(pair.Key, out var accumulator))
                {
                    accumulator.Size += pair.Value.Size;
                    accumulator.Count += pair.Value.Count;
                    extensions[pair.Key] = accumulator;
                }
                else
                {
                    extensions[pair.Key] = pair.Value;
                }
            }

            if (databaseFiles.Count < MaxDatabaseFiles)
            {
                var room = MaxDatabaseFiles - databaseFiles.Count;
                databaseFiles.AddRange(state.DatabaseFiles.Take(room));
            }

            if (archiveFiles.Count < MaxArchiveFiles)
            {
                var room = MaxArchiveFiles - archiveFiles.Count;
                archiveFiles.AddRange(state.ArchiveFiles.Take(room));
            }

            while (state.Heap.Count > 0)
                topFiles.Add(state.Heap.Dequeue());
        }

        // Tamaños recursivos: se arranca con los bytes propios y se sube al padre,
        // procesando de rutas más largas (hijas) a más cortas (padres).
        var recursive = new Dictionary<string, long>(ownBytes, StringComparer.OrdinalIgnoreCase);
        var directories = ownBytes.Keys.ToArray();
        Array.Sort(directories, (a, b) => b.Length.CompareTo(a.Length));
        foreach (var dir in directories)
        {
            if (parent.TryGetValue(dir, out var parentPath) && recursive.ContainsKey(parentPath))
                recursive[parentPath] += recursive[dir];
        }

        foreach (var pair in recursive)
            result.SizeMap[pair.Key] = pair.Value;

        topFiles.Sort((a, b) => b.Size.CompareTo(a.Size));
        result.LargestFiles = topFiles.Take(options.TopFileCount).ToList();
        result.DatabaseFiles = databaseFiles;
        result.ArchiveFiles = archiveFiles;

        result.Extensions = extensions
            .Select(pair => new ExtensionStat(
                pair.Key,
                FileTypeCategories.Categorize(pair.Key),
                pair.Value.Size,
                pair.Value.Count))
            .OrderByDescending(e => e.TotalSize)
            .ToList();
    }

    private sealed class WorkerState
    {
        public readonly Dictionary<string, long> OwnBytes = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Parent = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, ExtensionAccumulator> Extensions = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<FileEntry> DatabaseFiles = new();
        public readonly List<FileEntry> ArchiveFiles = new();
        public readonly PriorityQueue<FileEntry, long> Heap = new();
        public long TotalBytes;
        public int Files;
        public int Dirs;
        public int Inaccessible;
    }
}
