namespace DiskSpaceMonitor.Core;

public class TempCategory
{
    public required string Name { get; init; }
    public required List<string> Paths { get; init; }
    public bool DefaultChecked { get; init; } = true;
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
        var localAppData = Get("LOCALAPPDATA")
            ?? (environment == null ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : null);

        var windowsTempPaths = new List<string> { Path.Combine(windir, "Temp") };
        if (!string.IsNullOrEmpty(temp))
            windowsTempPaths.Insert(0, temp);

        var categories = new List<TempCategory>
        {
            new() { Name = "Temp de Windows/usuario", Paths = windowsTempPaths },
            new() { Name = "Caché de Windows Update", Paths = new List<string> { Path.Combine(windir, "SoftwareDistribution", "Download") } },
        };

        if (!string.IsNullOrEmpty(localAppData))
        {
            categories.Add(new TempCategory
            {
                Name = "Crash dumps de aplicaciones",
                Paths = new List<string> { Path.Combine(localAppData, "CrashDumps") },
            });

            categories.Add(new TempCategory
            {
                Name = "Cachés dev (npm / NuGet HTTP)",
                Paths = new List<string>
                {
                    Path.Combine(localAppData, "npm-cache"),
                    Path.Combine(localAppData, "NuGet", "v3-cache"),
                    Path.Combine(localAppData, "NuGet", "plugins-cache"),
                    Path.Combine(localAppData, "Temp", "NuGetScratch"),
                },
            });

            categories.Add(new TempCategory
            {
                Name = "Cachés de navegadores (Chrome / Brave)",
                DefaultChecked = false,
                Paths = new List<string>
                {
                    Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data", "Default", "Cache"),
                    Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data", "Default", "Code Cache"),
                    Path.Combine(localAppData, "Google", "Chrome", "User Data", "Default", "Cache"),
                    Path.Combine(localAppData, "Google", "Chrome", "User Data", "Default", "Code Cache"),
                },
            });
        }

        return categories;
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

            try
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(path))
                {
                    try
                    {
                        // Silencioso: los archivos en uso se cuentan como fallidos y se omiten,
                        // sin abrir el modal "File In Use" de Microsoft.VisualBasic.FileIO.
                        if (SilentRecycle.Delete(entry))
                            deleted++;
                        else
                            failed++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        failed++;
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                failed++;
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
