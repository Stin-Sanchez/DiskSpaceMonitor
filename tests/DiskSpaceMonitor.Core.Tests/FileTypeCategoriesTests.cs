using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class FileTypeCategoriesTests
{
    [Theory]
    [InlineData(".vhdx", FileTypeCategories.VirtualDisks)]
    [InlineData("VHDX", FileTypeCategories.VirtualDisks)]
    [InlineData(".mdf", FileTypeCategories.Databases)]
    [InlineData(".ldf", FileTypeCategories.Databases)]
    [InlineData(".ibd", FileTypeCategories.Databases)]
    [InlineData(".mp4", FileTypeCategories.Video)]
    [InlineData(".png", FileTypeCategories.Images)]
    [InlineData(".mp3", FileTypeCategories.Audio)]
    [InlineData(".zip", FileTypeCategories.Archives)]
    [InlineData(".log", FileTypeCategories.Logs)]
    [InlineData(".cs", FileTypeCategories.Code)]
    [InlineData(".pdf", FileTypeCategories.Documents)]
    [InlineData(".exe", FileTypeCategories.Binaries)]
    [InlineData(".unknownext", FileTypeCategories.Other)]
    [InlineData("", FileTypeCategories.Other)]
    [InlineData(FileTypeCategories.NoExtension, FileTypeCategories.Other)]
    public void Categorize_MapsExtensions(string extension, string expected)
    {
        Assert.Equal(expected, FileTypeCategories.Categorize(extension));
    }
}
