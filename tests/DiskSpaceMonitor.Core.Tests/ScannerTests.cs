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

public class ScannerFileDetailsTests
{
    [Fact]
    public async Task BuildSizeMapAsync_ParallelMatchesSequential()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var a = root.CreateSubdirectory("a");
            var b = a.CreateSubdirectory("b");
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "r.bin"), new byte[10]);
            await File.WriteAllBytesAsync(Path.Combine(a.FullName, "a.bin"), new byte[20]);
            await File.WriteAllBytesAsync(Path.Combine(b.FullName, "b.bin"), new byte[30]);

            var sequential = await Scanner.BuildSizeMapAsync(
                root.FullName, options: new ScanOptions { MaxDegreeOfParallelism = 1 });
            var parallel = await Scanner.BuildSizeMapAsync(
                root.FullName, options: new ScanOptions { MaxDegreeOfParallelism = 8 });

            Assert.Equal(sequential.SizeMap[root.FullName], parallel.SizeMap[root.FullName]);
            Assert.Equal(sequential.SizeMap[a.FullName], parallel.SizeMap[a.FullName]);
            Assert.Equal(sequential.SizeMap[b.FullName], parallel.SizeMap[b.FullName]);

            Assert.Equal(60, parallel.SizeMap[root.FullName]);
            Assert.Equal(50, parallel.SizeMap[a.FullName]);
            Assert.Equal(30, parallel.SizeMap[b.FullName]);
            Assert.Equal(3, parallel.FilesScanned);
            Assert.Equal(3, parallel.DirectoriesScanned);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task BuildSizeMapAsync_CollectsLargestFilesInOrder()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var sub = root.CreateSubdirectory("sub");
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "small.txt"), new byte[100]);
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "big.bin"), new byte[300]);
            await File.WriteAllBytesAsync(Path.Combine(sub.FullName, "mid.bin"), new byte[200]);

            var result = await Scanner.BuildSizeMapAsync(root.FullName, options: new ScanOptions { TopFileCount = 2 });

            Assert.Equal(2, result.LargestFiles.Count);
            Assert.Equal(300, result.LargestFiles[0].Size);
            Assert.Equal(200, result.LargestFiles[1].Size);
            Assert.EndsWith("big.bin", result.LargestFiles[0].Path);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task BuildSizeMapAsync_FiltersByMinimumSize()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "small.bin"), new byte[100]);
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "big.bin"), new byte[5000]);

            var result = await Scanner.BuildSizeMapAsync(
                root.FullName,
                options: new ScanOptions { MinFileSizeBytes = 1000 });

            Assert.Single(result.LargestFiles);
            Assert.Equal(5000, result.LargestFiles[0].Size);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task BuildSizeMapAsync_AggregatesByExtension()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var sub = root.CreateSubdirectory("sub");
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "a.txt"), new byte[100]);
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "b.bin"), new byte[50]);
            await File.WriteAllBytesAsync(Path.Combine(sub.FullName, "c.txt"), new byte[30]);
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "dockerlog"), new byte[20]);

            var result = await Scanner.BuildSizeMapAsync(root.FullName);

            var txt = result.Extensions.Single(e => e.Extension == ".txt");
            Assert.Equal(130, txt.TotalSize);
            Assert.Equal(2, txt.Count);
            Assert.Equal(FileTypeCategories.Documents, txt.Category);

            var noExtension = result.Extensions.Single(e => e.Extension == FileTypeCategories.NoExtension);
            Assert.Equal(20, noExtension.TotalSize);
            Assert.Equal(1, noExtension.Count);

            Assert.Equal(200, result.TotalBytes);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void GetDriveSpace_ReturnsCapacityForTempPath()
    {
        var space = Scanner.GetDriveSpace(Path.GetTempPath());

        Assert.NotNull(space);
        Assert.True(space!.TotalBytes > 0);
        Assert.True(space.FreeBytes >= 0);
        Assert.True(space.UsedBytes >= 0);
    }
}
