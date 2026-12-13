using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class SilentRecycleTests
{
    [Fact]
    public void Delete_MovesFileToRecycleBin()
    {
        var tmp = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(tmp.FullName, "a.tmp");
            File.WriteAllBytes(file, Array.Empty<byte>());

            Assert.True(SilentRecycle.Delete(file));
            Assert.False(File.Exists(file));
        }
        finally
        {
            tmp.Delete(recursive: true);
        }
    }

    [Fact]
    public void Delete_ReturnsFalseForLockedFileWithoutThrowing()
    {
        var tmp = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(tmp.FullName, "locked.tmp");
            File.WriteAllBytes(file, new byte[16]);

            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                // En uso: devuelve false (se omite) en vez de abrir "File In Use".
                Assert.False(SilentRecycle.Delete(file));
                Assert.True(File.Exists(file));
            }
        }
        finally
        {
            tmp.Delete(recursive: true);
        }
    }

    [Fact]
    public void Delete_ReturnsFalseForMissingPath()
    {
        Assert.False(SilentRecycle.Delete(Path.Combine(Path.GetTempPath(), $"nope-{Guid.NewGuid():N}.tmp")));
    }
}

public class PermanentDeleteTests
{
    [Fact]
    public void Delete_RemovesFile()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(root.FullName, "x.tmp");
            File.WriteAllBytes(file, new byte[4]);

            Assert.True(PermanentDelete.Delete(file));
            Assert.False(File.Exists(file));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Delete_RemovesDirectoryRecursively()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var dir = root.CreateSubdirectory("sub");
            File.WriteAllBytes(Path.Combine(dir.FullName, "a.tmp"), new byte[4]);

            Assert.True(PermanentDelete.Delete(dir.FullName));
            Assert.False(Directory.Exists(dir.FullName));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Delete_ReturnsFalseForMissingPath()
    {
        Assert.False(PermanentDelete.Delete(Path.Combine(Path.GetTempPath(), $"nope-{Guid.NewGuid():N}")));
    }
}
