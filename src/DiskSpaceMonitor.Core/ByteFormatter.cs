namespace DiskSpaceMonitor.Core;

public static class ByteFormatter
{
    public static string BytesToHuman(long size)
    {
        double value = size;
        foreach (var unit in new[] { "B", "KB", "MB", "GB", "TB" })
        {
            if (value < 1024)
                return unit == "B" ? $"{value:0} {unit}" : $"{value:0.0} {unit}";
            value /= 1024;
        }
        return $"{value:0.0} PB";
    }
}
