using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class ByteFormatterTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1024L * 1024 * 3, "3.0 MB")]
    public void BytesToHuman_FormatsCorrectly(long size, string expected)
    {
        Assert.Equal(expected, ByteFormatter.BytesToHuman(size));
    }
}
