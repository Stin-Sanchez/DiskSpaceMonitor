using System.Globalization;

namespace DiskSpaceMonitor.Core;

public sealed record SqlDatabaseSpace(
    string DatabaseName,
    string RecoveryModel,
    long DataMb,
    long LogMb);

public sealed record SqlShrinkOutcome(
    bool Success,
    long LogMbBefore,
    long LogMbAfter,
    string Message);

/// <summary>
/// Inspecciona y reduce logs (.ldf) de SQL Server corriendo en un contenedor Docker.
/// </summary>
public static class SqlDockerMaintenance
{
    public const string InspectQuery =
        "SET NOCOUNT ON; " +
        "SELECT d.name, d.recovery_model_desc, " +
        "CAST(ISNULL(SUM(CASE WHEN mf.type = 0 THEN mf.size * 8.0 / 1024 END), 0) AS BIGINT), " +
        "CAST(ISNULL(SUM(CASE WHEN mf.type = 1 THEN mf.size * 8.0 / 1024 END), 0) AS BIGINT) " +
        "FROM sys.databases d " +
        "JOIN sys.master_files mf ON d.database_id = mf.database_id " +
        "WHERE d.database_id > 4 AND d.state = 0 " +
        "GROUP BY d.name, d.recovery_model_desc " +
        "ORDER BY SUM(CASE WHEN mf.type = 1 THEN mf.size ELSE 0 END) DESC;";

    public static string BuildShrinkScript(int targetLogMb = 64) =>
        "SET NOCOUNT ON; " +
        "DECLARE @db sysname, @log sysname, @cmd nvarchar(max); " +
        "DECLARE cur CURSOR LOCAL FAST_FORWARD FOR " +
        "SELECT d.name, mf.name FROM sys.databases d " +
        "JOIN sys.master_files mf ON d.database_id = mf.database_id " +
        $"WHERE d.database_id > 4 AND d.state = 0 AND mf.type = 1 AND mf.size * 8 / 1024 > {targetLogMb}; " +
        "OPEN cur; FETCH NEXT FROM cur INTO @db, @log; " +
        "WHILE @@FETCH_STATUS = 0 BEGIN " +
        "SET @cmd = N'ALTER DATABASE ' + QUOTENAME(@db) + N' SET RECOVERY SIMPLE WITH NO_WAIT;'; EXEC(@cmd); " +
        $"SET @cmd = N'USE ' + QUOTENAME(@db) + N'; DBCC SHRINKFILE (' + CHAR(39) + REPLACE(@log, CHAR(39), CHAR(39)+CHAR(39)) + CHAR(39) + N', {targetLogMb}) WITH NO_INFOMSGS;'; EXEC(@cmd); " +
        "FETCH NEXT FROM cur INTO @db, @log; END; " +
        "CLOSE cur; DEALLOCATE cur;";

    public static List<SqlDatabaseSpace> ParseDatabaseSpace(string output)
    {
        var list = new List<SqlDatabaseSpace>();
        foreach (var raw in output.Replace("\r", string.Empty).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
                continue;

            var parts = line.Split('|');
            if (parts.Length < 4)
                continue;

            if (!long.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var dataMb))
                continue;
            if (!long.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var logMb))
                continue;

            list.Add(new SqlDatabaseSpace(parts[0].Trim(), parts[1].Trim(), dataMb, logMb));
        }
        return list;
    }

    public static (bool Ok, List<SqlDatabaseSpace> Databases, string Error) InspectDatabases(string containerName)
    {
        var password = ResolveSaPassword(containerName);
        if (string.IsNullOrEmpty(password))
            return (false, new List<SqlDatabaseSpace>(), "No se encontró MSSQL_SA_PASSWORD / SA_PASSWORD en el contenedor.");

        var sqlcmd = FindSqlCmdPath(containerName);
        if (sqlcmd is null)
            return (false, new List<SqlDatabaseSpace>(), "No se encontró sqlcmd dentro del contenedor.");

        var result = DockerCli.Exec(
            containerName,
            new[] { sqlcmd, "-S", "localhost", "-U", "sa", "-P", password, "-C", "-h", "-1", "-W", "-s", "|", "-Q", InspectQuery },
            30000);

        if (!result.Success)
        {
            var err = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
            return (false, new List<SqlDatabaseSpace>(), err.Trim());
        }

        return (true, ParseDatabaseSpace(result.StandardOutput), string.Empty);
    }

    public static SqlShrinkOutcome ShrinkLogs(string containerName, int targetLogMb = 64)
    {
        var (okBefore, beforeDbs, errBefore) = InspectDatabases(containerName);
        if (!okBefore)
            return new SqlShrinkOutcome(false, 0, 0, errBefore);

        var beforeMb = beforeDbs.Sum(d => d.LogMb);
        var password = ResolveSaPassword(containerName);
        var sqlcmd = FindSqlCmdPath(containerName);
        if (string.IsNullOrEmpty(password) || sqlcmd is null)
            return new SqlShrinkOutcome(false, beforeMb, beforeMb, "Falta sqlcmd o clave SA.");

        var shrink = DockerCli.Exec(
            containerName,
            new[] { sqlcmd, "-S", "localhost", "-U", "sa", "-P", password, "-C", "-Q", BuildShrinkScript(targetLogMb) },
            300000);

        if (!shrink.Success)
        {
            var err = string.IsNullOrWhiteSpace(shrink.StandardError) ? shrink.StandardOutput : shrink.StandardError;
            return new SqlShrinkOutcome(false, beforeMb, beforeMb, err.Trim());
        }

        var (okAfter, afterDbs, _) = InspectDatabases(containerName);
        var afterMb = okAfter ? afterDbs.Sum(d => d.LogMb) : beforeMb;
        return new SqlShrinkOutcome(true, beforeMb, afterMb, "Logs encogidos.");
    }

    private static string? ResolveSaPassword(string containerName)
    {
        var env = DockerCli.InspectEnv(containerName);
        if (env.TryGetValue("MSSQL_SA_PASSWORD", out var p1) && !string.IsNullOrEmpty(p1))
            return p1;
        if (env.TryGetValue("SA_PASSWORD", out var p2) && !string.IsNullOrEmpty(p2))
            return p2;
        return null;
    }

    private static string? FindSqlCmdPath(string containerName)
    {
        var probe = DockerCli.Exec(
            containerName,
            new[] { "sh", "-c", "if [ -x /opt/mssql-tools18/bin/sqlcmd ]; then echo /opt/mssql-tools18/bin/sqlcmd; elif [ -x /opt/mssql-tools/bin/sqlcmd ]; then echo /opt/mssql-tools/bin/sqlcmd; fi" },
            10000);
        var path = probe.StandardOutput.Trim();
        return probe.Success && !string.IsNullOrEmpty(path) ? path : null;
    }
}
