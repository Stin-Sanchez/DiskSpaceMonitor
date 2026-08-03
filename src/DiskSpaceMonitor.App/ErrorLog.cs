using System.IO;

namespace DiskSpaceMonitor.App;

internal static class ErrorLog
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DiskSpaceMonitor", "error.log");

    public static void Write(string context, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{context}] {ex}{Environment.NewLine}");
        }
        catch
        {
            // ponytail: el logger nunca debe tumbar la app que intenta proteger.
        }
    }
}
