namespace DiskSpaceMonitor.Core;

/// <summary>Clasifica extensiones en categorías legibles para el usuario.</summary>
public static class FileTypeCategories
{
    /// <summary>Clave usada para archivos sin extensión (Docker/WSL generan muchos: "data", "log", etc.).</summary>
    public const string NoExtension = "(sin extensión)";

    public const string VirtualDisks = "Discos virtuales (WSL/Docker)";
    public const string Databases = "Bases de datos";
    public const string Video = "Vídeo";
    public const string Images = "Imágenes";
    public const string Audio = "Audio";
    public const string Archives = "Comprimidos";
    public const string Logs = "Logs y volcados";
    public const string Code = "Código y dependencias";
    public const string Documents = "Documentos";
    public const string Binaries = "Binarios y sistema";
    public const string Other = "Otros";

    /// <summary>Orden de presentación sugerido (de lo que más suele llenar el disco hacia abajo).</summary>
    public static readonly IReadOnlyList<string> All = new[]
    {
        VirtualDisks, Databases, Video, Images, Audio, Archives, Logs, Code, Documents, Binaries, Other,
    };

    private static readonly HashSet<string> DatabaseExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "mdf", "ldf", "ndf", "bak", "trn", "db", "sqlite", "sqlite3", "ibd", "frm", "myi", "myd",
        "wal", "shm", "rdb", "aof", "bson", "wt", "sql", "dbf", "accdb", "mdb", "ibdata",
    };

    private static readonly HashSet<string> VirtualDiskExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "vhdx", "vhd", "avhdx", "avhd", "vmdk", "qcow2", "vdi",
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp4", "mkv", "avi", "mov", "wmv", "flv", "webm", "m4v", "mpg", "mpeg", "ts", "vob",
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "png", "gif", "bmp", "tif", "tiff", "webp", "raw", "heic", "cr2", "nef", "svg", "ico",
    };

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp3", "wav", "flac", "aac", "ogg", "m4a", "wma", "opus",
    };

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "zip", "rar", "7z", "tar", "gz", "bz2", "xz", "iso", "tgz",
    };

    private static readonly HashSet<string> LogExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "log", "etl", "dmp", "mdmp", "trace", "evtx", "diagsession",
    };

    private static readonly HashSet<string> CodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "js", "ts", "map", "py", "java", "class", "jar", "cs", "cpp", "c", "h", "go", "rs", "rb",
        "php", "json", "xml", "yml", "yaml", "html", "css", "node", "lock", "nupkg", "whl", "gem", "wasm",
    };

    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "csv", "txt", "md", "rtf", "odt", "epub",
    };

    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "dll", "msi", "sys", "so", "cab", "bin", "dat", "pack", "idx", "obj", "pdb", "lib",
        "a", "drv", "ocx", "com", "scr", "efi",
    };

    public static string Categorize(string extension)
    {
        var ext = Normalize(extension);
        if (ext.Length == 0)
            return Other;

        if (VirtualDiskExtensions.Contains(ext)) return VirtualDisks;
        if (DatabaseExtensions.Contains(ext)) return Databases;
        if (VideoExtensions.Contains(ext)) return Video;
        if (ImageExtensions.Contains(ext)) return Images;
        if (AudioExtensions.Contains(ext)) return Audio;
        if (ArchiveExtensions.Contains(ext)) return Archives;
        if (LogExtensions.Contains(ext)) return Logs;
        if (CodeExtensions.Contains(ext)) return Code;
        if (DocumentExtensions.Contains(ext)) return Documents;
        if (BinaryExtensions.Contains(ext)) return Binaries;
        return Other;
    }

    /// <summary>Quita el punto inicial y pasa a minúsculas. <see cref="NoExtension"/> se mapea a "".</summary>
    public static string Normalize(string extension)
    {
        if (string.IsNullOrEmpty(extension) || extension == NoExtension)
            return string.Empty;
        return extension.TrimStart('.').ToLowerInvariant();
    }
}
