namespace DiskSpaceMonitor.Core;

/// <summary>Ajustes del escaneo. Los valores por defecto sirven para la app.</summary>
public sealed class ScanOptions
{
    /// <summary>Cuántos de los archivos más grandes retener en memoria.</summary>
    public int TopFileCount { get; init; } = 2000;

    /// <summary>Ignorar archivos menores a este tamaño al armar la lista de más grandes (0 = todos).</summary>
    public long MinFileSizeBytes { get; init; }

    /// <summary>Cantidad de hilos de escaneo. 1 = secuencial.</summary>
    public int MaxDegreeOfParallelism { get; init; } = Math.Max(1, Environment.ProcessorCount);

    public static ScanOptions Default { get; } = new();
}
