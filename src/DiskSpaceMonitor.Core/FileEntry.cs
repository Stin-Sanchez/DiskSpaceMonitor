namespace DiskSpaceMonitor.Core;

/// <summary>Un archivo individual detectado durante el escaneo.</summary>
public sealed record FileEntry(string Path, long Size, DateTime LastWriteTimeUtc)
{
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>Extensión en minúsculas incluyendo el punto (".vhdx"), o "" si no tiene.</summary>
    public string Extension => System.IO.Path.GetExtension(Path).ToLowerInvariant();
}
