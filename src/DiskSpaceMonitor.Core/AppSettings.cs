using System.Text.Json;

namespace DiskSpaceMonitor.Core;

/// <summary>Preferencias de la app (se guardan en settings.json).</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Si el usuario ya vio y descartó el aviso de permisos de administrador.</summary>
    public bool AdminNoticeShown { get; set; }

    /// <summary>Si al cerrar la ventana (X) la app pasa a la bandeja del sistema en vez de salir.</summary>
    public bool MinimizeToTrayOnClose { get; set; } = true;

    public static string DefaultFilePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DiskSpaceMonitor", "settings.json");

    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new AppSettings();
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    public static void Save(string path, AppSettings settings)
    {
        var directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOptions));
    }
}
