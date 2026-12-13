using System.IO.Compression;
using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class ArchiveInspectorTests
{
    [Theory]
    [InlineData(".rar", true)]
    [InlineData("RAR", true)]
    [InlineData(".zip", true)]
    [InlineData(".7z", true)]
    [InlineData(".bak", false)]
    [InlineData("", false)]
    public void IsArchiveExtension_DetectsArchives(string extension, bool expected)
    {
        Assert.Equal(expected, ArchiveInspector.IsArchiveExtension(extension));
    }

    [Fact]
    public void Inspect_ZipWithDatabase_ReturnsHit()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var zip = Path.Combine(dir.FullName, "backups.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var stream = archive.CreateEntry("db/backup.bak").Open())
                    stream.Write(new byte[2048]);
                using (var other = archive.CreateEntry("readme.txt").Open())
                    other.Write(new byte[10]);
            }

            var hit = ArchiveInspector.Inspect(zip, unrarPath: null);

            Assert.NotNull(hit);
            Assert.Equal(1, hit!.DbFileCount);
            Assert.Equal(2048, hit.DbUncompressedBytes);
            Assert.Contains("backup.bak", hit.DbNames[0]);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Inspect_ZipWithoutDatabase_ReturnsNull()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var zip = Path.Combine(dir.FullName, "docs.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var stream = archive.CreateEntry("readme.txt").Open())
                    stream.Write(new byte[10]);
            }

            Assert.Null(ArchiveInspector.Inspect(zip, unrarPath: null));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ParseUnRarList_ReadsPositionalBlocks()
    {
        const string output =
            "UNRAR 7.13 x64 freeware      Copyright (c) 1993-2025 Alexander Roshal\r\n" +
            "\r\n" +
            "Archivo: C:\\x.rar\r\n" +
            "Detalles: RAR 5\r\n" +
            "\r\n" +
            "      Nombre: a.bak\r\n" +
            "        Tipo: Fichero\r\n" +
            "      Tama\u00f1o: 12345\r\n" +
            "Tama\u00f1o comprimido: 100\r\n" +
            "\r\n" +
            "      Nombre: readme.txt\r\n" +
            "        Tipo: Fichero\r\n" +
            "      Tama\u00f1o: 10\r\n";

        var entries = ArchiveInspector.ParseUnRarList(output);

        Assert.Equal(2, entries.Count);
        Assert.Equal("a.bak", entries[0].Name);
        Assert.Equal(12345, entries[0].Size);
        Assert.Equal("readme.txt", entries[1].Name);
        Assert.Equal(10, entries[1].Size);
    }

    [Fact]
    public async Task Scanner_CollectsLargeArchivesOnly()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var archive = Path.Combine(root.FullName, "backup.rar");
            await File.WriteAllBytesAsync(archive, new byte[ArchiveInspector.MinInterestingSize + 1024]);
            var small = Path.Combine(root.FullName, "small.zip");
            await File.WriteAllBytesAsync(small, new byte[1024]);

            var result = await Scanner.BuildSizeMapAsync(root.FullName);
            var names = result.ArchiveFiles.Select(f => f.Name).ToList();

            Assert.Contains("backup.rar", names);
            Assert.DoesNotContain("small.zip", names);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
