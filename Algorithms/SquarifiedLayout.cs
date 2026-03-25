using System;
using System.Collections.Generic;
using System.Windows;
using SpaceExplorer.Models;

namespace SpaceExplorer.Algorithms;

public readonly record struct LayoutRect(Rect Bounds, FileSystemNode Node, int Depth);

public static class SquarifiedLayout
{
    private const double MinDisplayArea = 4.0; // pixels² — skip cells too small to see

    /// <summary>
    /// Compute a squarified treemap layout for the given nodes within <paramref name="bounds"/>.
    /// </summary>
    public static List<LayoutRect> Compute(IReadOnlyList<FileSystemNode> nodes, Rect bounds, int depth = 0)
    {
        var result = new List<LayoutRect>(nodes.Count * 2);
        if (nodes.Count == 0 || bounds.Width < 2 || bounds.Height < 2) return result;

        long totalSize = 0;
        foreach (var n in nodes) totalSize += n.Size;
        if (totalSize == 0) return result;

        double totalArea = bounds.Width * bounds.Height;

        // Build normalized area array (sorted descending — required for squarified)
        var items = new List<(FileSystemNode Node, double Area)>(nodes.Count);
        foreach (var n in nodes)
        {
            if (n.Size <= 0) continue;
            double area = (double)n.Size / totalSize * totalArea;
            if (area >= MinDisplayArea)
                items.Add((n, area));
        }

        if (items.Count == 0) return result;

        items.Sort((a, b) => b.Area.CompareTo(a.Area));

        SquarifyRecurse(items, 0, items.Count, bounds, depth, result);
        return result;
    }

    private static void SquarifyRecurse(
        List<(FileSystemNode Node, double Area)> items,
        int start, int end,
        Rect bounds,
        int depth,
        List<LayoutRect> result)
    {
        if (start >= end) return;
        if (bounds.Width < 1 || bounds.Height < 1) return;

        if (end - start == 1)
        {
            result.Add(new LayoutRect(Deflate(bounds), items[start].Node, depth));
            return;
        }

        double shortSide = Math.Min(bounds.Width, bounds.Height);

        // Find the split point that minimises worst aspect ratio
        int rowEnd = start + 1;
        double rowArea = items[start].Area;
        double worst = ComputeWorst(rowArea, items[start].Area, items[start].Area, shortSide);

        for (int i = start + 1; i < end; i++)
        {
            double newArea = rowArea + items[i].Area;
            double newMin = Math.Min(items[i].Area, rowArea > 0 ? items[i].Area : items[start].Area);
            // Re-scan the current row to get accurate min/max
            double rMin = double.MaxValue, rMax = 0;
            for (int j = start; j <= i; j++)
            {
                rMin = Math.Min(rMin, items[j].Area);
                rMax = Math.Max(rMax, items[j].Area);
            }

            double newWorst = ComputeWorst(newArea, rMin, rMax, shortSide);
            if (newWorst <= worst)
            {
                worst = newWorst;
                rowArea = newArea;
                rowEnd = i + 1;
            }
            else
            {
                break; // adding more items only makes it worse
            }
        }

        // Layout the committed row
        bool horizontal = bounds.Width >= bounds.Height;
        double rowExtent = rowArea / shortSide; // size of the strip along the long dimension

        double pos = horizontal ? bounds.Y : bounds.X;
        for (int i = start; i < rowEnd; i++)
        {
            double itemExtent = items[i].Area / rowExtent; // size of item along the short dimension

            Rect cell = horizontal
                ? new Rect(bounds.X, pos, rowExtent, itemExtent)
                : new Rect(pos, bounds.Y, itemExtent, rowExtent);

            result.Add(new LayoutRect(Deflate(cell), items[i].Node, depth));
            pos += itemExtent;
        }

        // Recurse on remaining space
        Rect remaining = horizontal
            ? new Rect(bounds.X + rowExtent, bounds.Y, Math.Max(0, bounds.Width - rowExtent), bounds.Height)
            : new Rect(bounds.X, bounds.Y + rowExtent, bounds.Width, Math.Max(0, bounds.Height - rowExtent));

        SquarifyRecurse(items, rowEnd, end, remaining, depth, result);
    }

    /// <summary>
    /// Worst-case aspect ratio for a strip: max(s²·maxItem/A², A²/(s²·minItem))
    /// </summary>
    private static double ComputeWorst(double rowArea, double minItem, double maxItem, double shortSide)
    {
        if (rowArea <= 0 || shortSide <= 0) return double.MaxValue;
        double s2 = shortSide * shortSide;
        double a2 = rowArea * rowArea;
        return Math.Max(s2 * maxItem / a2, a2 / (s2 * minItem));
    }

    /// <summary>Inset a rect by 1 pixel for visual gap between cells.</summary>
    private static Rect Deflate(Rect r)
    {
        const double gap = 1.0;
        double w = Math.Max(1, r.Width - gap);
        double h = Math.Max(1, r.Height - gap);
        return new Rect(r.X + gap * 0.5, r.Y + gap * 0.5, w, h);
    }
}
