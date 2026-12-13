using System.Diagnostics;

namespace DiskSpaceMonitor.Core;

public sealed record WslDistro(string Name, string State, int Version, bool IsDefault)
{
    public bool IsRunning => State.Equals("Running", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Envoltorio mínimo sobre el CLI de WSL.</summary>
public static class WslCli
{
    public static bool IsAvailable()
    {
        var result = ProcessRunner.Run("wsl.exe", new[] { "--list", "--quiet" }, 10000);
        return result.ExitCode >= 0;
    }

    public static List<WslDistro> ListDistros()
    {
        var result = ProcessRunner.Run("wsl.exe", new[] { "--list", "--verbose" }, 15000);
        return result.Success ? ParseDistroList(result.StandardOutput) : new List<WslDistro>();
    }

    public static ProcessResult Shutdown() =>
        ProcessRunner.Run("wsl.exe", new[] { "--shutdown" }, 60000);

    public static ProcessResult SetSparse(string distroName, bool sparse) =>
        ProcessRunner.Run("wsl.exe", BuildSetSparseArgs(distroName, sparse), 120000);

    public static string[] BuildSetSparseArgs(string distroName, bool sparse) =>
        sparse
            ? new[] { "--manage", distroName, "--set-sparse", "true", "--allow-unsafe" }
            : new[] { "--manage", distroName, "--set-sparse", "false" };

    public static ProcessResult Wake(string? distroName = null)
    {
        var result = ProcessRunner.Run("wsl.exe", BuildWakeArgs(distroName), 60000);
        if (result.Success)
            EnsureKeepAlive(distroName);
        return result;
    }

    public static string[] BuildWakeArgs(string? distroName = null) =>
        string.IsNullOrWhiteSpace(distroName)
            ? new[] { "-e", "true" }
            : new[] { "-d", distroName, "-e", "true" };

    public static string[] BuildKeepAliveArgs(string? distroName = null)
    {
        const string cmd = "flock -n /tmp/dsm-keepalive.lock sleep infinity";
        return string.IsNullOrWhiteSpace(distroName)
            ? new[] { "-e", "sh", "-c", cmd }
            : new[] { "-d", distroName, "-e", "sh", "-c", cmd };
    }

    /// <summary>
    /// Mantiene un proceso mínimo (flock + sleep infinity) en WSL para que Windows no apague
    /// la distribución ni los contenedores Docker a los ~15s de inactividad de consola.
    /// Se cierra automáticamente con <c>wsl --shutdown</c>.
    /// </summary>
    public static void EnsureKeepAlive(string? distroName = null)
    {
        try
        {
            var startInfo = new ProcessStartInfo("wsl.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var arg in BuildKeepAliveArgs(distroName))
                startInfo.ArgumentList.Add(arg);

            using var process = Process.Start(startInfo);
        }
        catch
        {
        }
    }

    /// <summary>Parsea la salida de <c>wsl --list --verbose</c> (columnas NAME/STATE/VERSION).</summary>
    public static List<WslDistro> ParseDistroList(string output)
    {
        var distros = new List<WslDistro>();
        foreach (var rawLine in output.Replace("\r", string.Empty).Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;
            if (line.StartsWith("NAME", StringComparison.OrdinalIgnoreCase))
                continue;

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var index = 0;
            var isDefault = false;
            if (parts[0] == "*")
            {
                isDefault = true;
                index = 1;
            }

            if (parts.Length < index + 2)
                continue;

            var version = 0;
            if (parts.Length > index + 2)
                int.TryParse(parts[index + 2], out version);

            distros.Add(new WslDistro(parts[index], parts[index + 1], version, isDefault));
        }
        return distros;
    }
}
