using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class DbArtifactsTests
{
    [Theory]
    [InlineData(".bak", true)]
    [InlineData("bak", true)]
    [InlineData(".mdf", true)]
    [InlineData(".sql", true)]
    [InlineData(".txt", false)]
    [InlineData("", false)]
    public void IsDatabaseExtension_DetectsDatabaseFiles(string extension, bool expected)
    {
        Assert.Equal(expected, DbArtifacts.IsDatabaseExtension(extension));
    }

    [Fact]
    public void Classify_BackupIsDeletableCaution()
    {
        var result = DbArtifacts.Classify(@"C:\Users\x\Downloads\prod_2026.bak");
        Assert.Equal(DbArtifactKind.Backup, result.Kind);
        Assert.Equal(DbRisk.Caution, result.Risk);
        Assert.True(result.Deletable);
    }

    [Fact]
    public void Classify_LiveSqlServerDataIsNotDeletable()
    {
        var result = DbArtifacts.Classify(@"C:\Data\mydb.mdf");
        Assert.Equal(DbArtifactKind.SqlServerData, result.Kind);
        Assert.Equal(DbRisk.Dangerous, result.Risk);
        Assert.False(result.Deletable);
    }

    [Fact]
    public void Classify_EmbeddedDatabaseInCacheIsSafe()
    {
        var result = DbArtifacts.Classify(@"C:\Users\x\.cache\some-tool\index.db");
        Assert.Equal(DbRisk.Safe, result.Risk);
        Assert.True(result.Deletable);
    }

    [Fact]
    public void Classify_EmbeddedDatabaseOutsideCacheIsCaution()
    {
        var result = DbArtifacts.Classify(@"D:\Proyectos\app\data.sqlite");
        Assert.Equal(DbRisk.Caution, result.Risk);
        Assert.True(result.Deletable);
    }

    [Fact]
    public void Classify_SqlScriptIsCaution()
    {
        var result = DbArtifacts.Classify(@"D:\db\seed.sql");
        Assert.Equal(DbArtifactKind.SqlScript, result.Kind);
        Assert.Equal(DbRisk.Caution, result.Risk);
    }

    [Fact]
    public void FindExtractedDuplicates_DetectsSiblingAndSubfolderArchives()
    {
        var now = DateTime.UtcNow;
        var dbFiles = new[]
        {
            new FileEntry(@"D:\backups\prod.bak", 1000, now),
            new FileEntry(@"D:\backups\sub\extracted.bak", 2000, now),
            new FileEntry(@"D:\backups\unique.bak", 3000, now),
        };
        var archives = new[]
        {
            new FileEntry(@"D:\backups\prod.rar", 500, now),
            new FileEntry(@"D:\backups\sub.zip", 800, now),
        };

        var dupes = DbArtifacts.FindExtractedDuplicates(dbFiles, archives);

        Assert.Equal(2, dupes.Count);
        Assert.Equal(@"D:\backups\prod.rar", dupes[@"D:\backups\prod.bak"]);
        Assert.Equal(@"D:\backups\sub.zip", dupes[@"D:\backups\sub\extracted.bak"]);
        Assert.False(dupes.ContainsKey(@"D:\backups\unique.bak"));
    }
}

public class DockerContainerAndSqlTests
{
    [Fact]
    public void DockerContainerParser_ParsesRunningAndStoppedAndDetectsSqlServer()
    {
        const string output =
            "sqlserver|mcr.microsoft.com/mssql/server:2025-latest|Up 10 minutes|running\n" +
            "barbershopnexus-test-db-1|postgres:16-alpine|Exited (0) 2 hours ago|exited\n";

        var list = DockerContainerParser.Parse(output);

        Assert.Equal(2, list.Count);
        Assert.True(list[0].IsRunning);
        Assert.True(list[0].IsSqlServer);
        Assert.False(list[1].IsRunning);
        Assert.False(list[1].IsSqlServer);
    }

    [Fact]
    public void SqlDockerMaintenance_ParsesDatabaseSpaceAndBuildsShrinkScript()
    {
        const string output =
            "Proriosa|FULL|6930|19235\n" +
            "Ecuamariscos|SIMPLE|6604|69\n";

        var dbs = SqlDockerMaintenance.ParseDatabaseSpace(output);

        Assert.Equal(2, dbs.Count);
        Assert.Equal("Proriosa", dbs[0].DatabaseName);
        Assert.Equal(6930, dbs[0].DataMb);
        Assert.Equal(19235, dbs[0].LogMb);

        var script = SqlDockerMaintenance.BuildShrinkScript(64);
        Assert.Contains("SET RECOVERY SIMPLE", script);
        Assert.Contains("DBCC SHRINKFILE", script);
        Assert.Contains("> 64", script);
    }

    [Fact]
    public void DockerCli_BuildWslDockerArgs_HandlesNamedAndDefaultDistro()
    {
        Assert.Equal(
            new[] { "-d", "Debian", "-e", "docker", "start", "sqlserver" },
            DockerCli.BuildWslDockerArgs("Debian", new[] { "start", "sqlserver" }));

        Assert.Equal(
            new[] { "-e", "docker", "start", "sqlserver" },
            DockerCli.BuildWslDockerArgs(null, new[] { "start", "sqlserver" }));
    }
}

public class DockerVolumeParserTests
{
    [Fact]
    public void Parse_ReadsVolumesFromRealSection()
    {
        const string output =
            "Images space usage:\n\nREPOSITORY TAG IMAGE ID\nfoo latest abc\n\n" +
            "Local Volumes space usage:\n\n" +
            "VOLUME NAME                                                        LINKS     SIZE\n" +
            "databases_sqlserver_data                                           1         120.9GB\n" +
            "barbershopnexus-test_dbdata                                        1         48.74MB\n" +
            "165899c2e873e9199fd3c001553af73ebe930a77b0344cba81d67638cdfe3b0c   0         0B\n" +
            "\nBuild cache usage: 1.462GB\n";

        var volumes = DockerVolumeParser.Parse(output);

        Assert.Equal(3, volumes.Count);
        Assert.Equal("databases_sqlserver_data", volumes[0].Name);
        Assert.True(volumes[0].InUse);
        Assert.Equal((long)(120.9 * 1024 * 1024 * 1024), volumes[0].SizeBytes);
        Assert.False(volumes[2].InUse);
        Assert.Equal(0, volumes[2].SizeBytes);
    }

    [Theory]
    [InlineData("0B", 0L)]
    [InlineData("234.3kB", 239923L)]
    [InlineData("48.74MB", 51107594L)]
    [InlineData("1GB", 1073741824L)]
    public void ParseSize_ConvertsUnits(string text, long expected)
    {
        Assert.Equal(expected, DockerVolumeParser.ParseSize(text));
    }

    [Fact]
    public void Parse_ReturnsEmptyWhenSectionMissing()
    {
        Assert.Empty(DockerVolumeParser.Parse("Images space usage:\nfoo\n"));
    }
}

public class ScannerDatabaseFilesTests
{
    [Fact]
    public async Task BuildSizeMapAsync_CollectsDatabaseFilesRegardlessOfSize()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "dump.sql"), new byte[10]);
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "backup.bak"), new byte[20]);
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "notes.txt"), new byte[30]);

            var result = await Scanner.BuildSizeMapAsync(root.FullName);

            var names = result.DatabaseFiles.Select(f => f.Name).OrderBy(n => n).ToList();
            Assert.Equal(new[] { "backup.bak", "dump.sql" }, names);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
