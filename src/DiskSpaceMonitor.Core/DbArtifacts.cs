namespace DiskSpaceMonitor.Core;

public enum DbArtifactKind
{
    Backup,
    Dump,
    SqlScript,
    SqlServerData,
    MySqlData,
    MongoData,
    RedisData,
    EmbeddedDatabase,
    Archive,
    Other,
}

public enum DbRisk
{
    /// <summary>Regenerable o descartable sin más (caché de apps).</summary>
    Safe,

    /// <summary>Datos que podés querer: backups, dumps, scripts. Borrar con confirmación.</summary>
    Caution,

    /// <summary>Datos en vivo de un motor (mdf/ldf, ibd, wt...). No borrar a mano.</summary>
    Dangerous,
}

public sealed record DbArtifactClassification(
    DbArtifactKind Kind,
    string KindLabel,
    DbRisk Risk,
    bool Deletable);

/// <summary>Clasifica archivos de bases de datos para saber qué es seguro borrar.</summary>
public static class DbArtifacts
{
    private static readonly HashSet<string> DatabaseExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "mdf", "ldf", "ndf", "bak", "trn", "backup", "dump", "sql", "db", "sqlite", "sqlite3",
        "accdb", "mdb", "ibd", "ibdata", "myi", "myd", "frm", "bson", "wt", "rdb", "aof", "wal", "shm",
    };

    public static bool IsDatabaseExtension(string extension) =>
        DatabaseExtensions.Contains(Normalize(extension));

    /// <summary>Clasificación para un comprimido que contiene archivos de base de datos.</summary>
    public static DbArtifactClassification Archive(int dbFileCount) =>
        new(DbArtifactKind.Archive, $"Comprimido con BD ({dbFileCount})", DbRisk.Caution, true);

    public static DbArtifactClassification Classify(string path)
    {
        var extension = Normalize(Path.GetExtension(path));
        var lower = path.ToLowerInvariant();
        var inDisposableFolder =
            lower.Contains(@"\.cache\") ||
            lower.Contains(@"\cache\") ||
            lower.Contains(@"\node_modules\") ||
            lower.Contains(@"\temp\") ||
            lower.Contains(@"\tmp\");

        return extension switch
        {
            "bak" or "trn" or "backup" => new(DbArtifactKind.Backup, "Backup", DbRisk.Caution, true),
            "dump" => new(DbArtifactKind.Dump, "Volcado (dump)", DbRisk.Caution, true),
            "sql" => new(DbArtifactKind.SqlScript, "Script SQL", DbRisk.Caution, true),
            "mdf" or "ldf" or "ndf" => new(DbArtifactKind.SqlServerData, "Datos SQL Server", DbRisk.Dangerous, false),
            "ibd" or "ibdata" or "myi" or "myd" or "frm" => new(DbArtifactKind.MySqlData, "Datos MySQL", DbRisk.Dangerous, false),
            "bson" or "wt" => new(DbArtifactKind.MongoData, "Datos MongoDB", DbRisk.Dangerous, false),
            "rdb" or "aof" => new(DbArtifactKind.RedisData, "Datos Redis", DbRisk.Dangerous, false),
            "wal" or "shm" => new(DbArtifactKind.EmbeddedDatabase, "WAL (SQLite)", DbRisk.Dangerous, false),
            "db" or "sqlite" or "sqlite3" or "accdb" or "mdb" => inDisposableFolder
                ? new(DbArtifactKind.EmbeddedDatabase, "Base embebida (caché)", DbRisk.Safe, true)
                : new(DbArtifactKind.EmbeddedDatabase, "Base embebida", DbRisk.Caution, true),
            _ => new(DbArtifactKind.Other, "Otro", DbRisk.Caution, true),
        };
    }

    private static string Normalize(string extension)
    {
        if (string.IsNullOrEmpty(extension))
            return string.Empty;
        return extension.TrimStart('.').ToLowerInvariant();
    }

    /// <summary>
    /// Detecta backups/dumps extraídos que tienen un archivo comprimido (.rar/.zip/.7z) con el mismo nombre
    /// en la misma carpeta o en su carpeta padre.
    /// </summary>
    public static Dictionary<string, string> FindExtractedDuplicates(
        IEnumerable<FileEntry> dbFiles,
        IEnumerable<FileEntry> archiveFiles)
    {
        var archivesByDirAndStem = new Dictionary<(string Dir, string Stem), string>(new DirStemComparer());
        foreach (var archive in archiveFiles)
        {
            var dir = Path.GetDirectoryName(archive.Path);
            var stem = Path.GetFileNameWithoutExtension(archive.Path);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(stem))
                continue;
            archivesByDirAndStem.TryAdd((dir, stem), archive.Path);
        }

        var duplicates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (archivesByDirAndStem.Count == 0)
            return duplicates;

        foreach (var db in dbFiles)
        {
            var dir = Path.GetDirectoryName(db.Path);
            var stem = Path.GetFileNameWithoutExtension(db.Path);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(stem))
                continue;

            // Caso 1: foo.bak al lado de foo.rar en la misma carpeta.
            if (archivesByDirAndStem.TryGetValue((dir, stem), out var sameDirArchive))
            {
                duplicates[db.Path] = sameDirArchive;
                continue;
            }

            // Caso 2: foo\foo.bak (o foo\bar.bak) con foo.rar en la carpeta padre.
            var parent = Path.GetDirectoryName(dir);
            var folderName = Path.GetFileName(dir);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(folderName) &&
                archivesByDirAndStem.TryGetValue((parent, folderName), out var parentArchive))
            {
                duplicates[db.Path] = parentArchive;
            }
        }

        return duplicates;
    }

    private sealed class DirStemComparer : IEqualityComparer<(string Dir, string Stem)>
    {
        public bool Equals((string Dir, string Stem) x, (string Dir, string Stem) y) =>
            string.Equals(x.Dir, y.Dir, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Stem, y.Stem, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Dir, string Stem) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Dir),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Stem));
    }
}
