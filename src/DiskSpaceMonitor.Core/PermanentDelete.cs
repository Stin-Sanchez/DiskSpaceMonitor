namespace DiskSpaceMonitor.Core;

/// <summary>Borrado definitivo (no pasa por la Papelera). No lanza: devuelve false si falla.</summary>
public static class PermanentDelete
{
    public static bool Delete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
                return true;
            }
            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
