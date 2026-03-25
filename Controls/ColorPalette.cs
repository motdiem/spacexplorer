using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace SpaceExplorer.Controls;

/// <summary>
/// Assigns stable, visually distinct colors to top-level folders.
/// Files are tinted based on their extension category.
/// </summary>
public static class ColorPalette
{
    // Base hues (degrees) for top-level directories — visually distinct
    private static readonly double[] BaseHues = new double[]
    {
        210, 30, 130, 350, 270, 60, 170, 310,
        90, 0, 240, 150, 45, 200, 290, 15
    };

    // Extension → category index (0-based)
    private static readonly Dictionary<string, int> ExtensionCategory = new(StringComparer.OrdinalIgnoreCase)
    {
        // Video
        { ".mp4", 0 }, { ".mkv", 0 }, { ".avi", 0 }, { ".mov", 0 }, { ".wmv", 0 }, { ".flv", 0 }, { ".m4v", 0 }, { ".webm", 0 },
        // Audio
        { ".mp3", 1 }, { ".flac", 1 }, { ".wav", 1 }, { ".aac", 1 }, { ".ogg", 1 }, { ".wma", 1 }, { ".m4a", 1 },
        // Images
        { ".jpg", 2 }, { ".jpeg", 2 }, { ".png", 2 }, { ".gif", 2 }, { ".bmp", 2 }, { ".tiff", 2 }, { ".webp", 2 }, { ".heic", 2 }, { ".raw", 2 },
        // Documents
        { ".pdf", 3 }, { ".doc", 3 }, { ".docx", 3 }, { ".xls", 3 }, { ".xlsx", 3 }, { ".ppt", 3 }, { ".pptx", 3 }, { ".txt", 3 }, { ".odt", 3 },
        // Archives
        { ".zip", 4 }, { ".rar", 4 }, { ".7z", 4 }, { ".tar", 4 }, { ".gz", 4 }, { ".bz2", 4 }, { ".xz", 4 }, { ".iso", 4 },
        // Code / Dev
        { ".cs", 5 }, { ".js", 5 }, { ".ts", 5 }, { ".py", 5 }, { ".cpp", 5 }, { ".c", 5 }, { ".h", 5 }, { ".java", 5 },
        { ".go", 5 }, { ".rs", 5 }, { ".rb", 5 }, { ".php", 5 }, { ".html", 5 }, { ".css", 5 }, { ".json", 5 }, { ".xml", 5 }, { ".sql", 5 },
        // Executables / System
        { ".exe", 6 }, { ".dll", 6 }, { ".sys", 6 }, { ".msi", 6 }, { ".bin", 6 }, { ".apk", 6 },
        // Databases / Large data
        { ".db", 7 }, { ".sqlite", 7 }, { ".mdf", 7 }, { ".bak", 7 }, { ".vhd", 7 }, { ".vmdk", 7 },
    };

    // Category hues (when viewing by extension, not by parent folder)
    private static readonly (double Hue, double Sat, double Light)[] CategoryColors = new (double, double, double)[]
    {
        (220, 0.65, 0.40), // Video   → blue
        (160, 0.60, 0.38), // Audio   → teal
        (90,  0.55, 0.40), // Images  → green
        (35,  0.70, 0.42), // Docs    → orange
        (280, 0.55, 0.38), // Archives→ purple
        (55,  0.65, 0.40), // Code    → yellow-green
        (0,   0.65, 0.38), // Exe     → red
        (195, 0.55, 0.38), // DB      → cyan
    };

    /// <summary>
    /// Color for a top-level directory entry (stable by index).
    /// </summary>
    public static Color DirectoryColor(int topLevelIndex, int depth)
    {
        double hue = BaseHues[topLevelIndex % BaseHues.Length];
        double sat = 0.60 - depth * 0.05;
        double light = 0.35 + depth * 0.04;
        sat = Math.Clamp(sat, 0.20, 0.75);
        light = Math.Clamp(light, 0.22, 0.60);
        return HslToColor(hue, sat, light);
    }

    /// <summary>
    /// Color for a file node, tinted by extension category.
    /// </summary>
    public static Color FileColor(string extension, int topLevelIndex)
    {
        if (ExtensionCategory.TryGetValue(extension, out int cat))
        {
            var (h, s, l) = CategoryColors[cat];
            return HslToColor(h, s, l);
        }
        // Unknown extension: use a muted version of the parent folder hue
        double hue = BaseHues[topLevelIndex % BaseHues.Length];
        return HslToColor(hue, 0.30, 0.40);
    }

    /// <summary>Brighten a color for hover highlight.</summary>
    public static Color Highlight(Color c, double factor = 1.3)
    {
        return Color.FromRgb(
            (byte)Math.Min(255, c.R * factor),
            (byte)Math.Min(255, c.G * factor),
            (byte)Math.Min(255, c.B * factor));
    }

    /// <summary>HSL → RGB conversion.</summary>
    public static Color HslToColor(double hDeg, double s, double l)
    {
        double h = hDeg / 360.0;
        double r, g, b;
        if (s == 0)
        {
            r = g = b = l;
        }
        else
        {
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            double p = 2 * l - q;
            r = HueToRgb(p, q, h + 1.0 / 3);
            g = HueToRgb(p, q, h);
            b = HueToRgb(p, q, h - 1.0 / 3);
        }
        return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }

    private static double HueToRgb(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6) return p + (q - p) * 6 * t;
        if (t < 1.0 / 2) return q;
        if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
        return p;
    }
}
