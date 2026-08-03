using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class ScannerListDrivesTests
{
    [Fact]
    public void ListDrives_IncludesSystemDrive()
    {
        // ponytail: DriveInfo can't be faked without a wrapper interface that
        // nothing else needs; this asserts against the real machine instead,
        // which always has a C: drive on Windows.
        var drives = Scanner.ListDrives();
        Assert.Contains(drives, d => d.StartsWith("C", StringComparison.OrdinalIgnoreCase));
    }
}

public class ScannerBuildSizeMapTests
{
    [Fact]
    public async Task BuildSizeMapAsync_AggregatesSizesBottomUp()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var sub = root.CreateSubdirectory("sub");
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "a.txt"), new byte[100]);
            await File.WriteAllBytesAsync(Path.Combine(sub.FullName, "b.txt"), new byte[50]);

            var result = await Scanner.BuildSizeMapAsync(root.FullName);

            Assert.Equal(50, result.SizeMap[sub.FullName]);
            Assert.Equal(150, result.SizeMap[root.FullName]);
            Assert.Equal(0, result.InaccessibleCount);
            Assert.False(result.Cancelled);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task BuildSizeMapAsync_StopsWhenCancelled()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var result = await Scanner.BuildSizeMapAsync(root.FullName, cts.Token);

            Assert.True(result.Cancelled);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task BuildSizeMapAsync_ReportsProgress()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var sub = root.CreateSubdirectory("sub");
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "a.txt"), new byte[10]);
            await File.WriteAllBytesAsync(Path.Combine(sub.FullName, "b.txt"), new byte[10]);

            var progress = new SyncProgress<ScanProgress>();

            await Scanner.BuildSizeMapAsync(root.FullName, progress: progress);

            Assert.NotEmpty(progress.Reports);
            var last = progress.Reports[^1];
            Assert.Equal(2, last.DirectoriesScanned);
            Assert.Equal(2, last.FilesScanned);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private sealed class SyncProgress<T> : IProgress<T>
    {
        public List<T> Reports { get; } = new();
        public void Report(T value) => Reports.Add(value);
    }
}
