namespace DiskSpaceMonitor.Core;

/// <summary>
/// Agregado de espacio ocupado por una extensión (o por archivos sin extensión).
/// <see cref="Extension"/> es la clave cruda: ".vhdx", ".log", o <see cref="FileTypeCategories.NoExtension"/>.
/// </summary>
public sealed record ExtensionStat(string Extension, string Category, long TotalSize, int Count);
