namespace DiskSpaceMonitor.Core;

/// <summary>Capacidad de una unidad en el momento de la consulta.</summary>
public sealed record DriveSpace(string Name, long TotalBytes, long FreeBytes)
{
    public long UsedBytes => TotalBytes - FreeBytes;

    public double UsedRatio => TotalBytes <= 0 ? 0 : (double)UsedBytes / TotalBytes;
}
