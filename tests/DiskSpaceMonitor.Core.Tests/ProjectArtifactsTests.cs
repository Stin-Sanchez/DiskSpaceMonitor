using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class ProjectArtifactsTests
{
    [Fact]
    public void Scan_FindsVerifiedProjectArtifactsAndIgnoresUnsafeBins()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            // Proyecto Node válido
            var nodeProj = root.CreateSubdirectory("web-app");
            File.WriteAllText(Path.Combine(nodeProj.FullName, "package.json"), "{}");
            var nm = nodeProj.CreateSubdirectory("node_modules");
            File.WriteAllBytes(Path.Combine(nm.FullName, "pkg.js"), new byte[1200]);

            // Proyecto .NET válido
            var netProj = root.CreateSubdirectory("api-net");
            File.WriteAllText(Path.Combine(netProj.FullName, "Api.csproj"), "<Project />");
            var bin = netProj.CreateSubdirectory("bin");
            File.WriteAllBytes(Path.Combine(bin.FullName, "Api.dll"), new byte[800]);

            // Carpeta "bin" genérica sin .csproj -> NO debe tocarse
            var randomTools = root.CreateSubdirectory("tools");
            var unsafeBin = randomTools.CreateSubdirectory("bin");
            File.WriteAllBytes(Path.Combine(unsafeBin.FullName, "tool.exe"), new byte[500]);

            var found = ProjectArtifactScanner.Scan(root.FullName);

            Assert.Equal(2, found.Count);
            Assert.Contains(found, a => a.Path == nm.FullName && a.SizeBytes == 1200 && a.Kind == "Node (node_modules)");
            Assert.Contains(found, a => a.Path == bin.FullName && a.SizeBytes == 800 && a.Kind == ".NET (bin)");
            Assert.DoesNotContain(found, a => a.Path == unsafeBin.FullName);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void SystemMemory_CaptureReturnsPositiveTotalPhysicalMemory()
    {
        var snapshot = SystemMemory.Capture();
        Assert.True(snapshot.TotalPhysicalBytes > 0);
        Assert.True(snapshot.AvailablePhysicalBytes >= 0);

        var withProcs = SystemMemory.Capture(includeTopProcesses: true, topCount: 3);
        Assert.NotEmpty(withProcs.TopProcesses);
        Assert.True(withProcs.TopProcesses.Count <= 3);
        Assert.True(withProcs.NonWslUsedBytes >= 0);
    }
}
