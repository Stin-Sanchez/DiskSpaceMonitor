using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class GetTempCategoriesTests
{
    [Fact]
    public void ResolvesFromEnvironmentOverride()
    {
        var env = new Dictionary<string, string?>
        {
            ["TEMP"] = "C:\\Users\\test\\AppData\\Local\\Temp",
            ["WINDIR"] = "C:\\Windows",
        };

        var categories = Cleaner.GetTempCategories(env);

        Assert.Contains(categories, c => c.Name == "Temp de Windows/usuario");
        Assert.Contains(categories, c => c.Name == "Caché de Windows Update");

        var windowsTemp = categories.Single(c => c.Name == "Temp de Windows/usuario");
        Assert.Contains("C:\\Users\\test\\AppData\\Local\\Temp", windowsTemp.Paths);
        Assert.Contains("C:\\Windows\\Temp", windowsTemp.Paths);

        var updateCache = categories.Single(c => c.Name == "Caché de Windows Update");
        Assert.Contains("C:\\Windows\\SoftwareDistribution\\Download", updateCache.Paths);
    }

    [Fact]
    public void IncludesDevAndBrowserCategoriesWhenLocalAppDataPresent()
    {
        var env = new Dictionary<string, string?>
        {
            ["TEMP"] = @"C:\Users\test\AppData\Local\Temp",
            ["WINDIR"] = @"C:\Windows",
            ["LOCALAPPDATA"] = @"C:\Users\test\AppData\Local",
        };

        var categories = Cleaner.GetTempCategories(env);

        var crash = categories.Single(c => c.Name == "Crash dumps de aplicaciones");
        Assert.True(crash.DefaultChecked);
        Assert.Contains(@"C:\Users\test\AppData\Local\CrashDumps", crash.Paths);

        var dev = categories.Single(c => c.Name == "Cachés dev (npm / NuGet HTTP)");
        Assert.True(dev.DefaultChecked);
        Assert.Contains(@"C:\Users\test\AppData\Local\npm-cache", dev.Paths);

        var browsers = categories.Single(c => c.Name == "Cachés de navegadores (Chrome / Brave)");
        Assert.False(browsers.DefaultChecked);
    }
}

public class CategorySizeTests
{
    [Fact]
    public void SumsKnownFiles()
    {
        var tmp = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(tmp.FullName, "a.tmp"), new byte[200]);
            var sub = tmp.CreateSubdirectory("sub");
            File.WriteAllBytes(Path.Combine(sub.FullName, "b.tmp"), new byte[300]);

            var category = new TempCategory { Name = "test", Paths = new List<string> { tmp.FullName } };
            Assert.Equal(500, Cleaner.CategorySize(category));
        }
        finally
        {
            tmp.Delete(recursive: true);
        }
    }

    [Fact]
    public void IgnoresMissingPaths()
    {
        var category = new TempCategory { Name = "test", Paths = new List<string> { "C:\\definitely\\not\\real\\path" } };
        Assert.Equal(0, Cleaner.CategorySize(category));
    }
}

public class DeleteCategoryTests
{
    [Fact]
    public void MovesFilesToTrash()
    {
        var tmp = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(tmp.FullName, "a.tmp"), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(tmp.FullName, "b.tmp"), Array.Empty<byte>());

            var category = new TempCategory { Name = "test", Paths = new List<string> { tmp.FullName } };
            var (deleted, failed) = Cleaner.DeleteCategory(category);

            Assert.Equal(2, deleted);
            Assert.Equal(0, failed);
            Assert.Empty(Directory.EnumerateFileSystemEntries(tmp.FullName));
        }
        finally
        {
            tmp.Delete(recursive: true);
        }
    }
}
