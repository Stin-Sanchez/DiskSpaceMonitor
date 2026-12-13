using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class WslCliParseTests
{
    [Fact]
    public void ParseDistroList_ReadsNameStateVersionAndDefault()
    {
        const string output =
            "  NAME            STATE           VERSION\r\n" +
            "* Ubuntu-22.04    Running         2\r\n" +
            "  docker-desktop  Stopped         2\r\n";

        var distros = WslCli.ParseDistroList(output);

        Assert.Equal(2, distros.Count);
        var ubuntu = distros[0];
        Assert.Equal("Ubuntu-22.04", ubuntu.Name);
        Assert.Equal("Running", ubuntu.State);
        Assert.True(ubuntu.IsDefault);
        Assert.True(ubuntu.IsRunning);
        Assert.Equal(2, ubuntu.Version);

        var docker = distros[1];
        Assert.Equal("docker-desktop", docker.Name);
        Assert.False(docker.IsRunning);
        Assert.False(docker.IsDefault);
    }

    [Fact]
    public void ParseDistroList_IgnoresHeaderAndBlankLines()
    {
        const string output = "\r\n  NAME   STATE   VERSION\r\n\r\n";
        Assert.Empty(WslCli.ParseDistroList(output));
    }
}

public class VirtualDiskDetectorTests
{
    [Fact]
    public void ResolveWslVhdxPath_FindsDirectVhdx()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var vhdx = Path.Combine(root.FullName, "ext4.vhdx");
            File.WriteAllBytes(vhdx, Array.Empty<byte>());

            Assert.Equal(vhdx, VirtualDiskDetector.ResolveWslVhdxPath(root.FullName));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void ResolveWslVhdxPath_FindsNestedLocalState()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var localState = root.CreateSubdirectory("LocalState");
            var vhdx = Path.Combine(localState.FullName, "ext4.vhdx");
            File.WriteAllBytes(vhdx, Array.Empty<byte>());

            Assert.Equal(vhdx, VirtualDiskDetector.ResolveWslVhdxPath(root.FullName));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void ResolveWslVhdxPath_ReturnsNullWhenAbsent()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            Assert.Null(VirtualDiskDetector.ResolveWslVhdxPath(root.FullName));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void ResolveDistroName_UsesRegistryNameWhenPresent()
    {
        Assert.Equal("Ubuntu", VirtualDiskDetector.ResolveDistroName("Ubuntu", @"C:\WSL\whatever"));
    }

    [Theory]
    [InlineData(null, @"C:\WSL\Alpine", "Alpine")]
    [InlineData("", @"D:\WSL\Debian\", "Debian")]
    [InlineData("   ", @"C:\Users\x\LocalState", "LocalState")]
    public void ResolveDistroName_FallsBackToFolderName(string? name, string basePath, string expected)
    {
        Assert.Equal(expected, VirtualDiskDetector.ResolveDistroName(name, basePath));
    }

    [Fact]
    public void FindVirtualDisks_HonorsDepthAndExtensions()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(root.FullName, "a.vhdx"), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(root.FullName, "ignore.txt"), Array.Empty<byte>());
            var sub = root.CreateSubdirectory("sub");
            File.WriteAllBytes(Path.Combine(sub.FullName, "b.vhd"), Array.Empty<byte>());
            var deep = sub.CreateSubdirectory("deep");
            File.WriteAllBytes(Path.Combine(deep.FullName, "c.vhdx"), Array.Empty<byte>());

            var depthTwo = VirtualDiskDetector.FindVirtualDisks(root.FullName, 2).Select(Path.GetFileName).ToList();
            Assert.Contains("a.vhdx", depthTwo);
            Assert.Contains("b.vhd", depthTwo);
            Assert.Contains("c.vhdx", depthTwo);
            Assert.DoesNotContain("ignore.txt", depthTwo);

            var depthZero = VirtualDiskDetector.FindVirtualDisks(root.FullName, 0).Select(Path.GetFileName).ToList();
            Assert.Equal(new[] { "a.vhdx" }, depthZero);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}

public class VirtualDiskCompactorTests
{
    [Fact]
    public void BuildDiskpartScript_SelectsAttachesCompactAndDetaches()
    {
        var script = VirtualDiskCompactor.BuildDiskpartScript(@"C:\WSL\Ubuntu\ext4.vhdx");

        Assert.Contains("select vdisk file=\"C:\\WSL\\Ubuntu\\ext4.vhdx\"", script);
        Assert.Contains("attach vdisk readonly", script);
        Assert.Contains("compact vdisk", script);
        Assert.Contains("detach vdisk", script);
    }

    [Fact]
    public void IsSparse_ReturnsFalseForNormalOrMissingFile()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(dir.FullName, "normal.vhdx");
            File.WriteAllBytes(file, Array.Empty<byte>());

            Assert.False(VirtualDiskCompactor.IsSparse(file));
            Assert.False(VirtualDiskCompactor.IsSparse(Path.Combine(dir.FullName, "missing.vhdx")));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}

public class WslSparseArgsTests
{
    [Fact]
    public void BuildSetSparseArgs_UsesAllowUnsafeWhenEnabling()
    {
        var enable = WslCli.BuildSetSparseArgs("Debian", true);
        Assert.Equal(new[] { "--manage", "Debian", "--set-sparse", "true", "--allow-unsafe" }, enable);

        var disable = WslCli.BuildSetSparseArgs("Debian", false);
        Assert.Equal(new[] { "--manage", "Debian", "--set-sparse", "false" }, disable);
    }

    [Fact]
    public void BuildWakeArgs_IncludesDistroWhenProvided()
    {
        Assert.Equal(new[] { "-d", "Debian", "-e", "true" }, WslCli.BuildWakeArgs("Debian"));
        Assert.Equal(new[] { "-e", "true" }, WslCli.BuildWakeArgs(null));
    }

    [Fact]
    public void BuildKeepAliveArgs_UsesFlockLock()
    {
        var named = WslCli.BuildKeepAliveArgs("Debian");
        Assert.Equal("-d", named[0]);
        Assert.Equal("Debian", named[1]);
        Assert.Contains("flock -n", named[^1]);

        var def = WslCli.BuildKeepAliveArgs(null);
        Assert.Equal("-e", def[0]);
        Assert.Contains("flock -n", def[^1]);
    }

    [Fact]
    public void FindEmulatorDisks_DetectsLdPlayerVmdk()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var vms = root.CreateSubdirectory("LDPlayer").CreateSubdirectory("LDPlayer9").CreateSubdirectory("vms");
            var vmdk = Path.Combine(vms.FullName, "system.vmdk");
            File.WriteAllBytes(vmdk, Array.Empty<byte>());

            var found = VirtualDiskDetector.FindEmulatorDisks(
                new[] { root.FullName },
                string.Empty,
                string.Empty).ToList();

            Assert.Contains(vmdk, found);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
