namespace DiskSpaceMonitor.Core;

public class ScanResult
{
    public Dictionary<string, long> SizeMap { get; } = new();
    public int InaccessibleCount { get; set; }
    public bool Cancelled { get; set; }
    public int DirectoriesScanned { get; set; }
    public int FilesScanned { get; set; }
}

public record ScanProgress(int DirectoriesScanned, int FilesScanned);

public static class Scanner
{
    private const int ProgressReportInterval = 25;

    public static List<string> ListDrives()
    {
        return DriveInfo.GetDrives()
            .Where(d => d.IsReady)
            .Select(d => d.Name)
            .ToList();
    }

    public static Task<ScanResult> BuildSizeMapAsync(
        string root,
        CancellationToken cancellationToken = default,
        IProgress<ScanProgress>? progress = null)
    {
        return Task.Run(() =>
        {
            var result = new ScanResult();
            ScanDirectory(root, result, cancellationToken, progress);
            progress?.Report(new ScanProgress(result.DirectoriesScanned, result.FilesScanned));
            return result;
        });
    }

    private static long ScanDirectory(string dir, ScanResult result, CancellationToken cancellationToken, IProgress<ScanProgress>? progress)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            result.Cancelled = true;
            return 0;
        }

        string[] subDirs;
        try
        {
            subDirs = Directory.GetDirectories(dir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            result.InaccessibleCount++;
            return 0;
        }

        result.DirectoriesScanned++;
        if (progress != null && result.DirectoriesScanned % ProgressReportInterval == 0)
            progress.Report(new ScanProgress(result.DirectoriesScanned, result.FilesScanned));

        long total = 0;
        foreach (var sub in subDirs)
        {
            if ((new DirectoryInfo(sub).Attributes & FileAttributes.ReparsePoint) != 0)
                continue;
            total += ScanDirectory(sub, result, cancellationToken, progress);
            if (result.Cancelled)
                break;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                try
                {
                    total += new FileInfo(file).Length;
                    result.FilesScanned++;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    result.InaccessibleCount++;
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            result.InaccessibleCount++;
        }

        result.SizeMap[dir] = total;
        return total;
    }
}
