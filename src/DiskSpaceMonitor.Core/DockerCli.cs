using System.Text.Json;

namespace DiskSpaceMonitor.Core;

public sealed record DockerContainer(string Name, string Image, string Status, bool IsRunning)
{
    public bool IsSqlServer => Image.Contains("mssql/server", StringComparison.OrdinalIgnoreCase);
}

public static class DockerContainerParser
{
    public static List<DockerContainer> Parse(string output)
    {
        var list = new List<DockerContainer>();
        foreach (var raw in output.Replace("\r", string.Empty).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
                continue;

            var parts = line.Split('|');
            if (parts.Length < 4)
                continue;

            var name = parts[0].Trim();
            var image = parts[1].Trim();
            var status = parts[2].Trim();
            var state = parts[3].Trim();
            if (name.Length == 0)
                continue;

            list.Add(new DockerContainer(
                name,
                image,
                status,
                state.Equals("running", StringComparison.OrdinalIgnoreCase)));
        }
        return list;
    }
}

/// <summary>
/// Envoltorio sobre Docker. Prefiere <c>docker.exe</c>; si no existe en Windows
/// (Docker instalado dentro de WSL), reutiliza una distro WSL que ya esté corriendo.
/// </summary>
public static class DockerCli
{
    private static readonly string[] VersionArgs = { "--version" };
    private static readonly string[] DiskUsageArgs = { "system", "df" };
    private static readonly string[] VolumesArgs = { "system", "df", "-v" };
    private static readonly string[] PruneArgs = { "system", "prune", "-f" };
    private static readonly string[] PsAllArgs = { "ps", "-a", "--format", "{{.Names}}|{{.Image}}|{{.Status}}|{{.State}}" };

    public static bool IsAvailable() => Resolve(VersionArgs, 10000).ExitCode == 0;

    /// <summary>Uso de disco de Docker (solo lectura).</summary>
    public static ProcessResult DiskUsage() => Resolve(DiskUsageArgs, 30000);

    /// <summary>Lista todos los contenedores (corriendo y detenidos).</summary>
    public static List<DockerContainer> ListContainers()
    {
        var result = Resolve(PsAllArgs, 30000);
        return result.Success ? DockerContainerParser.Parse(result.StandardOutput) : new List<DockerContainer>();
    }

    public static ProcessResult StartContainer(string name)
    {
        var result = Resolve(new[] { "start", name }, 120000, allowWakeWsl: true);
        if (result.Success && !HasWindowsDockerOnPath())
        {
            var distro = WslCli.ListDistros().FirstOrDefault(d => d.IsRunning)
                ?? WslCli.ListDistros().FirstOrDefault(d => d.IsDefault);
            WslCli.EnsureKeepAlive(distro?.Name);
        }
        return result;
    }

    public static ProcessResult StopContainer(string name) =>
        Resolve(new[] { "stop", name }, 60000, allowWakeWsl: true);

    public static ProcessResult Exec(string containerName, IReadOnlyList<string> commandArgs, int timeoutMs = 120000)
    {
        var args = new List<string> { "exec", containerName };
        args.AddRange(commandArgs);
        return Resolve(args, timeoutMs, allowWakeWsl: true);
    }

    public static Dictionary<string, string> InspectEnv(string containerName)
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var result = Resolve(new[] { "inspect", containerName, "--format", "{{json .Config.Env}}" }, 15000, allowWakeWsl: true);
        if (!result.Success || string.IsNullOrWhiteSpace(result.StandardOutput))
            return env;

        try
        {
            var items = JsonSerializer.Deserialize<string[]>(result.StandardOutput.Trim());
            if (items is null)
                return env;

            foreach (var item in items)
            {
                var idx = item.IndexOf('=');
                if (idx <= 0)
                    continue;
                env[item[..idx]] = item[(idx + 1)..];
            }
        }
        catch (JsonException)
        {
        }
        return env;
    }

    /// <summary>Volúmenes con su tamaño (para ver cuál se come el disco).</summary>
    public static List<DockerVolume> Volumes()
    {
        var result = Resolve(VolumesArgs, 30000);
        return result.Success ? DockerVolumeParser.Parse(result.StandardOutput) : new List<DockerVolume>();
    }

    /// <summary>Elimina un volumen SIN uso. No usar sobre volúmenes con LINKS &gt; 0.</summary>
    public static ProcessResult RemoveVolume(string name) =>
        Resolve(new[] { "volume", "rm", name }, 60000, allowWakeWsl: true);

    /// <summary>
    /// Libera contenedores detenidos, imágenes colgantes, redes sin usar y caché de build.
    /// NO toca volúmenes: eso podría borrar datos de bases de datos.
    /// </summary>
    public static ProcessResult PruneUnused() => Resolve(PruneArgs, 600000, allowWakeWsl: true);

    public static string[] BuildWslDockerArgs(string? distroName, IReadOnlyList<string> dockerArgs)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(distroName))
        {
            list.Add("-d");
            list.Add(distroName);
        }
        list.Add("-e");
        list.Add("docker");
        list.AddRange(dockerArgs);
        return list.ToArray();
    }

    public static bool HasWindowsDockerOnPath()
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (File.Exists(Path.Combine(dir.Trim(), "docker.exe")))
                    return true;
            }
            catch
            {
            }
        }
        return false;
    }

    private static ProcessResult Resolve(IReadOnlyList<string> arguments, int timeoutMs, bool allowWakeWsl = false)
    {
        if (HasWindowsDockerOnPath())
        {
            var direct = ProcessRunner.Run("docker.exe", arguments, timeoutMs);
            if (direct.ExitCode != -1)
                return direct;
        }

        var distros = WslCli.ListDistros();
        var distro = distros.FirstOrDefault(d => d.IsRunning);
        if (distro is null && allowWakeWsl)
            distro = distros.FirstOrDefault(d => d.IsDefault) ?? distros.FirstOrDefault();

        if (distro is not null)
            return ProcessRunner.Run("wsl.exe", BuildWslDockerArgs(distro.Name, arguments), timeoutMs);

        // Si wsl --list falló transitoriamente durante una acción explícita del usuario,
        // intentamos directo con la distro predeterminada antes de rendirnos.
        if (allowWakeWsl)
            return ProcessRunner.Run("wsl.exe", BuildWslDockerArgs(null, arguments), timeoutMs);

        return new ProcessResult(-1, string.Empty, "No se encontró Docker en Windows ni una distro WSL activa.");
    }
}
