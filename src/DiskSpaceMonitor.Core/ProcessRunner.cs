using System.Diagnostics;
using System.Text;

namespace DiskSpaceMonitor.Core;

public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Success => ExitCode == 0;
}

/// <summary>
/// Ejecuta procesos externos capturando salida. Soporta la salida UTF-16 LE de <c>wsl.exe</c>,
/// que no es UTF-8 y rompería una lectura normal.
/// </summary>
public static class ProcessRunner
{
    public static ProcessResult Run(string fileName, string arguments, int timeoutMs = 30000)
    {
        var startInfo = CreateStartInfo(fileName);
        startInfo.Arguments = arguments;
        return Execute(startInfo, timeoutMs);
    }

    /// <summary>
    /// Variante con argumentos ya separados. Evita problemas de quoting: <c>wsl.exe</c> no
    /// quita las comillas de <c>-d "Debian"</c> y termina buscando un distro inexistente.
    /// </summary>
    public static ProcessResult Run(string fileName, IReadOnlyList<string> arguments, int timeoutMs = 30000)
    {
        var startInfo = CreateStartInfo(fileName);
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        return Execute(startInfo, timeoutMs);
    }

    private static ProcessStartInfo CreateStartInfo(string fileName) => new(fileName)
    {
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        CreateNoWindow = true,
    };

    private static ProcessResult Execute(ProcessStartInfo startInfo, int timeoutMs)
    {
        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
                return new ProcessResult(-1, string.Empty, "No se pudo iniciar el proceso.");

            using var outputBuffer = new MemoryStream();
            using var errorBuffer = new MemoryStream();
            var outputTask = process.StandardOutput.BaseStream.CopyToAsync(outputBuffer);
            var errorTask = process.StandardError.BaseStream.CopyToAsync(errorBuffer);

            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ya terminó */ }
                return new ProcessResult(-1, string.Empty, "Tiempo de espera agotado.");
            }

            outputTask.GetAwaiter().GetResult();
            errorTask.GetAwaiter().GetResult();

            return new ProcessResult(
                process.ExitCode,
                Decode(outputBuffer.ToArray()),
                Decode(errorBuffer.ToArray()));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new ProcessResult(-1, string.Empty, ex.Message);
        }
    }

    public static string Decode(byte[] bytes)
    {
        if (bytes.Length == 0)
            return string.Empty;

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        // Heurística: los bytes nulos en posiciones impares delatan UTF-16 LE (wsl.exe).
        var nulls = 0;
        for (var i = 1; i < bytes.Length && i < 512; i += 2)
            if (bytes[i] == 0)
                nulls++;
        if (nulls > 8)
            return Encoding.Unicode.GetString(bytes);

        return Encoding.UTF8.GetString(bytes);
    }
}
