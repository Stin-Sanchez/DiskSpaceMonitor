using System.Globalization;
using System.Text.RegularExpressions;

namespace DiskSpaceMonitor.Core;

public sealed record DockerVolume(string Name, int Links, long SizeBytes)
{
    public bool InUse => Links > 0;
}

/// <summary>Parsea la sección de volúmenes de <c>docker system df -v</c>.</summary>
public static class DockerVolumeParser
{
    private static readonly Regex RowPattern = new(@"^(\S+)\s+(\d+)\s+(\S+)\s*$", RegexOptions.Compiled);
    private static readonly Regex SizePattern = new(@"^([0-9.]+)\s*([A-Za-z]*)$", RegexOptions.Compiled);

    public static List<DockerVolume> Parse(string output)
    {
        var volumes = new List<DockerVolume>();
        var inVolumesSection = false;
        var headerSeen = false;

        foreach (var rawLine in output.Replace("\r", string.Empty).Split('\n'))
        {
            var line = rawLine.TrimEnd();

            if (line.StartsWith("Local Volumes space usage", StringComparison.OrdinalIgnoreCase))
            {
                inVolumesSection = true;
                continue;
            }
            if (!inVolumesSection)
                continue;

            if (line.Trim().Length == 0)
            {
                if (headerSeen)
                    break;
                continue;
            }

            if (!headerSeen)
            {
                if (line.TrimStart().StartsWith("VOLUME NAME", StringComparison.OrdinalIgnoreCase))
                    headerSeen = true;
                continue;
            }

            var match = RowPattern.Match(line);
            if (match.Success)
            {
                volumes.Add(new DockerVolume(
                    match.Groups[1].Value,
                    int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                    ParseSize(match.Groups[3].Value)));
            }
        }

        return volumes;
    }

    public static long ParseSize(string text)
    {
        var match = SizePattern.Match(text.Trim());
        if (!match.Success)
            return 0;
        if (!double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return 0;

        var factor = match.Groups[2].Value.ToUpperInvariant() switch
        {
            "" or "B" => 1d,
            "KB" or "KIB" => 1024d,
            "MB" or "MIB" => 1024d * 1024,
            "GB" or "GIB" => 1024d * 1024 * 1024,
            "TB" or "TIB" => 1024d * 1024 * 1024 * 1024,
            _ => 1d,
        };

        return (long)(value * factor);
    }
}
