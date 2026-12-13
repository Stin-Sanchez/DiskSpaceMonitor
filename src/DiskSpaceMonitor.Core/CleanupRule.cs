using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiskSpaceMonitor.Core;

public enum CleanupAction
{
    /// <summary>Recuperable: manda a la Papelera.</summary>
    RecycleBin,

    /// <summary>Definitivo: libera al instante.</summary>
    Permanent,
}

/// <summary>Regla de limpieza declarativa, editable en el JSON.</summary>
public sealed class CleanupRule
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary>Carpeta raíz. Acepta variables de entorno, p. ej. <c>%TEMP%</c>.</summary>
    public string Path { get; set; } = "";

    /// <summary>Patrón glob, p. ej. <c>*.bak</c> o <c>*</c>.</summary>
    public string Pattern { get; set; } = "*";

    /// <summary>Si es false, solo mira el primer nivel de la carpeta.</summary>
    public bool Recursive { get; set; } = true;

    /// <summary>Si es true, borra las entradas de primer nivel (archivos y carpetas), no archivos sueltos.</summary>
    public bool IncludeDirectories { get; set; }

    /// <summary>Borra solo lo más viejo que estos días. 0 = cualquier fecha.</summary>
    public int MinAgeDays { get; set; }

    /// <summary>Ignora elementos menores a este tamaño. 0 = cualquier tamaño.</summary>
    public long MinSizeBytes { get; set; }

    public CleanupAction Action { get; set; } = CleanupAction.RecycleBin;
    public bool RequiresAdmin { get; set; }
    public bool Enabled { get; set; } = true;
}

public static class CleanupRuleStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultFilePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DiskSpaceMonitor", "cleanup-rules.json");

    public static List<CleanupRule> Load(string path)
    {
        if (!File.Exists(path))
            return DefaultRules();

        try
        {
            var json = File.ReadAllText(path);
            var rules = JsonSerializer.Deserialize<List<CleanupRule>>(json, JsonOptions);
            return rules is { Count: > 0 } ? rules : DefaultRules();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return DefaultRules();
        }
    }

    public static void Save(string path, IEnumerable<CleanupRule> rules)
    {
        var directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, JsonSerializer.Serialize(rules.ToList(), JsonOptions));
    }

    /// <summary>Crea el archivo con las reglas por defecto si todavía no existe.</summary>
    public static void EnsureFile(string path)
    {
        if (!File.Exists(path))
            Save(path, DefaultRules());
    }

    /// <summary>Agrega las reglas recomendadas que aún no existan (por nombre) sin pisar las actuales.</summary>
    public static int MergeMissingDefaults(string path)
    {
        var current = Load(path);
        var existingNames = new HashSet<string>(current.Select(r => r.Name), StringComparer.OrdinalIgnoreCase);
        var added = 0;

        foreach (var rule in DefaultRules())
        {
            if (existingNames.Add(rule.Name))
            {
                current.Add(rule);
                added++;
            }
        }

        if (added > 0 || !File.Exists(path))
            Save(path, current);

        return added;
    }

    public static string ExpandPath(string path) => Environment.ExpandEnvironmentVariables(path);

    public static List<CleanupRule> DefaultRules() => new()
    {
        new CleanupRule
        {
            Name = "Temp de usuario",
            Description = "Archivos y carpetas temporales del usuario.",
            Path = "%TEMP%", Pattern = "*", Recursive = true, IncludeDirectories = true,
            MinAgeDays = 1, Action = CleanupAction.RecycleBin,
        },
        new CleanupRule
        {
            Name = "Temp de Windows",
            Description = "Temporales del sistema (requiere administrador).",
            Path = @"%WINDIR%\Temp", Pattern = "*", Recursive = true, IncludeDirectories = true,
            MinAgeDays = 1, Action = CleanupAction.RecycleBin, RequiresAdmin = true,
        },
        new CleanupRule
        {
            Name = "Caché de Windows Update",
            Description = "Descargas de actualizaciones ya instaladas.",
            Path = @"%WINDIR%\SoftwareDistribution\Download", Pattern = "*", Recursive = true,
            IncludeDirectories = true, Action = CleanupAction.RecycleBin, RequiresAdmin = true,
        },
        new CleanupRule
        {
            Name = "Crash dumps de apps (.dmp)",
            Description = "Volcados de fallos de Visual Studio y otras aplicaciones.",
            Path = @"%LOCALAPPDATA%\CrashDumps", Pattern = "*.dmp", Recursive = true,
            MinAgeDays = 0, Action = CleanupAction.RecycleBin,
        },
        new CleanupRule
        {
            Name = "Caché npm (>14 días)",
            Description = "Paquetes descargados por npm que no se tocan hace más de 14 días.",
            Path = @"%LOCALAPPDATA%\npm-cache", Pattern = "*", Recursive = true, IncludeDirectories = true,
            MinAgeDays = 14, Action = CleanupAction.RecycleBin,
        },
        new CleanupRule
        {
            Name = "Caché HTTP de NuGet (>14 días)",
            Description = "Caché HTTP de NuGet regenerable al restaurar.",
            Path = @"%LOCALAPPDATA%\NuGet\v3-cache", Pattern = "*", Recursive = true, IncludeDirectories = true,
            MinAgeDays = 14, Action = CleanupAction.RecycleBin,
        },
        new CleanupRule
        {
            Name = "Binarios .old de CLIs",
            Description = "Sobras de actualizaciones de herramientas en .local\\bin.",
            Path = @"%USERPROFILE%\.local\bin", Pattern = "*.old*", Recursive = false,
            MinAgeDays = 0, Action = CleanupAction.RecycleBin,
        },
        new CleanupRule
        {
            Name = "Instaladores viejos de LM Studio",
            Description = "Actualizaciones descargadas en caché de LM Studio.",
            Path = @"%LOCALAPPDATA%\lm-studio-updater", Pattern = "*", Recursive = true, IncludeDirectories = true,
            MinAgeDays = 14, Action = CleanupAction.RecycleBin,
        },
        new CleanupRule
        {
            Name = "Backups .bak viejos",
            Description = "Backups de base de datos de más de 30 días.",
            Path = @"%USERPROFILE%\Downloads", Pattern = "*.bak", Recursive = true,
            MinAgeDays = 30, Action = CleanupAction.Permanent,
        },
        new CleanupRule
        {
            Name = "Volcados .dump viejos",
            Description = "Volcados de base de datos de más de 30 días.",
            Path = @"%USERPROFILE%\Downloads", Pattern = "*.dump", Recursive = true,
            MinAgeDays = 30, Action = CleanupAction.Permanent,
        },
    };
}
