using System.Windows.Media;
using DiskSpaceMonitor.Core;

namespace DiskSpaceMonitor.App;

/// <summary>Ícono y color por categoría de archivo (solo presentación).</summary>
internal static class CategoryVisuals
{
    private static readonly Dictionary<string, string> IconPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        [FileTypeCategories.VirtualDisks] =
            "M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z M12 9.5a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5z",
        [FileTypeCategories.Databases] =
            "M4 6c0-1.66 3.58-3 8-3s8 1.34 8 3-3.58 3-8 3-8-1.34-8-3z M4 6v12c0 1.66 3.58 3 8 3s8-1.34 8-3V6 M4 12c0 1.66 3.58 3 8 3s8-1.34 8-3",
        [FileTypeCategories.Video] = "M4 5h16v14H4z M10 9l5 3-5 3z",
        [FileTypeCategories.Images] =
            "M4 5h16v14H4z M8.5 10a1.5 1.5 0 1 0 0-3 1.5 1.5 0 0 0 0 3z M4 16l4-4 3 3 3-3 6 6",
        [FileTypeCategories.Audio] =
            "M9 17V6l10-2v11 M9 17a3 3 0 1 1-6 0 3 3 0 0 1 6 0z M19 15a3 3 0 1 1-6 0 3 3 0 0 1 6 0z",
        [FileTypeCategories.Archives] = "M4 8l8-4 8 4v8l-8 4-8-4z M4 8l8 4 8-4 M12 12v8",
        [FileTypeCategories.Logs] = "M6 3h9l3 3v15H6z M15 3v3h3 M9 10h6 M9 14h6 M9 18h4",
        [FileTypeCategories.Code] = "M9 8l-4 4 4 4 M15 8l4 4-4 4",
        [FileTypeCategories.Documents] = "M7 3h7l4 4v14H7z M14 3v4h4 M10 12h5 M10 16h5",
        [FileTypeCategories.Binaries] =
            "M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z M12 4v2 M12 18v2 M4 12h2 M18 12h2 M6.3 6.3l1.4 1.4 M16.3 16.3l1.4 1.4 M17.7 6.3l-1.4 1.4 M7.7 16.3l-1.4 1.4",
        [FileTypeCategories.Other] = "M3 6h6l2 2h9a1 1 0 0 1 1 1v9a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1z",
    };

    private static readonly Dictionary<string, string> ColorHex = new(StringComparer.OrdinalIgnoreCase)
    {
        [FileTypeCategories.VirtualDisks] = "#5B8CFF",
        [FileTypeCategories.Databases] = "#3DD68C",
        [FileTypeCategories.Video] = "#FF6B6B",
        [FileTypeCategories.Images] = "#FFB454",
        [FileTypeCategories.Audio] = "#C77DFF",
        [FileTypeCategories.Archives] = "#4CC9F0",
        [FileTypeCategories.Logs] = "#98A2B8",
        [FileTypeCategories.Code] = "#F72585",
        [FileTypeCategories.Documents] = "#7BD8D3",
        [FileTypeCategories.Binaries] = "#AAB2C0",
        [FileTypeCategories.Other] = "#8D99AE",
    };

    private static readonly Dictionary<string, Geometry> GeometryCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, Brush> BrushCache = new(StringComparer.OrdinalIgnoreCase);

    public static Brush RiskSafe { get; } = CreateFrozen("#3DD68C");
    public static Brush RiskCaution { get; } = CreateFrozen("#FFB454");
    public static Brush RiskDanger { get; } = CreateFrozen("#FF6B6B");

    /// <summary>Icono vectorial de la categoría (sin emojis, como pide la guía de UI).</summary>
    public static Geometry IconGeometry(string category)
    {
        if (GeometryCache.TryGetValue(category, out var cached))
            return cached;

        var data = IconPaths.TryGetValue(category, out var path) ? path : IconPaths[FileTypeCategories.Other];
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        GeometryCache[category] = geometry;
        return geometry;
    }

    public static Brush Color(string category)
    {
        if (BrushCache.TryGetValue(category, out var brush))
            return brush;

        var hex = ColorHex.TryGetValue(category, out var value) ? value : "#8D99AE";
        var created = CreateFrozen(hex);
        BrushCache[category] = created;
        return created;
    }

    private static Brush CreateFrozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
