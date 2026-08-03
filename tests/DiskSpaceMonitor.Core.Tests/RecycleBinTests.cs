using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class RecycleBinTests
{
    [Fact]
    public void GetSize_ReturnsNonNegativeValue()
    {
        Assert.True(RecycleBin.GetSize() >= 0);
    }
}
