using Microsoft.VisualBasic.FileIO;

namespace DiskSpaceMonitor.Core;

public class TempCategory
{
    public required string Name { get; init; }
    public required List<string> Paths { get; init; }
}

public static class Cleaner
{
    public static List<TempCategory> GetTempCategories(IDictionary<string, string?>? environment = null)
    {
        string? Get(string key)
        {
            if (environment != null)
                return environment.TryGetValue(key, out var value) ? value : null;
            return Environment.GetEnvironmentVariable(key);
        }

        var windir = Get("WINDIR") ?? "C:\\Windows";
        var temp = Get("TEMP");

        var windowsTempPaths = new List<string> { Path.Combine(windir, "Temp") };
        if (!string.IsNullOrEmpty(temp))
            windowsTempPaths.Insert(0, temp);

        return new List<TempCategory>
        {
            new() { Name = "Temp de Windows/usuario", Paths = windowsTempPaths },
            new() { Name = "Caché de Windows Update", Paths = new List<string> { Path.Combine(windir, "SoftwareDistribution", "Download") } },
        };
    }

    public static long CategorySize(TempCategory category)
    {
        long total = 0;
        foreach (var path in category.Paths)
        {
            if (Directory.Exists(path))
                total += DirectorySizeSafely(path);
        }
        return total;
    }

    public static (int Deleted, int Failed) DeleteCategory(TempCategory category)
    {
        int deleted = 0;
        int failed = 0;
        foreach (var path in category.Paths)
        {
            if (!Directory.Exists(path))
                continue;

            foreach (var entry in Directory.EnumerateFileSystemEntries(path))
            {
                try
                {
                    if (Directory.Exists(entry))
                        FileSystem.DeleteDirectory(entry, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
                    else
                        FileSystem.DeleteFile(entry, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
                    deleted++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed++;
                }
            }
        }
        return (deleted, failed);
    }

    private static long DirectorySizeSafely(string dir)
    {
        string[] subDirs;
        try
        {
            subDirs = Directory.GetDirectories(dir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return 0;
        }

        long total = 0;
        foreach (var sub in subDirs)
        {
            if ((new DirectoryInfo(sub).Attributes & FileAttributes.ReparsePoint) != 0)
                continue;
            total += DirectorySizeSafely(sub);
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
        }

        return total;
    }
}
