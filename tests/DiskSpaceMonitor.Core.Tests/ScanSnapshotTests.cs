using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class ScanSnapshotTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsSnapshot()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = ScanSnapshotStore.PathForDrive(@"D:\", dir.FullName);
            var sizeMap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                [@"D:\"] = 100L * 1024 * 1024,
                [@"D:\Backups"] = 60L * 1024 * 1024,
                [@"D:\Small"] = 1024,
            };

            var captured = ScanSnapshotStore.Capture(@"D:\", 100L * 1024 * 1024, sizeMap);
            ScanSnapshotStore.Save(path, captured);
            var loaded = ScanSnapshotStore.Load(path);

            Assert.NotNull(loaded);
            Assert.Equal(@"D:\", loaded!.Root);
            Assert.True(loaded.Folders.ContainsKey(@"D:\Backups"));
            Assert.False(loaded.Folders.ContainsKey(@"D:\Small"));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Compare_PrefersSpecificChildOverAncestorWithSameGrowth()
    {
        var previous = new ScanSnapshot
        {
            CapturedAtUtc = DateTime.UtcNow.AddDays(-1),
            Root = @"D:\",
            Folders = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                [@"D:\SQL"] = 100L * 1024 * 1024,
                [@"D:\SQL\backups"] = 100L * 1024 * 1024,
            },
        };

        var current = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            [@"D:\SQL"] = 300L * 1024 * 1024,
            [@"D:\SQL\backups"] = 300L * 1024 * 1024,
        };

        var growths = ScanSnapshotStore.Compare(previous, current, @"D:\");

        var item = Assert.Single(growths);
        Assert.Equal(@"D:\SQL\backups", item.Path);
        Assert.Equal(200L * 1024 * 1024, item.DeltaBytes);
    }
}
