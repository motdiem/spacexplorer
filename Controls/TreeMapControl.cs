using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SpaceExplorer.Algorithms;
using SpaceExplorer.Models;

namespace SpaceExplorer.Controls;

/// <summary>
/// Custom WPF control that renders a squarified treemap.
/// Handles hover, click (drill-down), and right-click (context menu).
/// </summary>
public sealed class TreeMapControl : FrameworkElement
{
    // ── Dependency Properties ─────────────────────────────────────────────────

    public static readonly DependencyProperty RootNodeProperty =
        DependencyProperty.Register(nameof(RootNode), typeof(FileSystemNode), typeof(TreeMapControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnRootChanged));

    public static readonly DependencyProperty CurrentNodeProperty =
        DependencyProperty.Register(nameof(CurrentNode), typeof(FileSystemNode), typeof(TreeMapControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnCurrentChanged));

    public FileSystemNode? RootNode
    {
        get => (FileSystemNode?)GetValue(RootNodeProperty);
        set => SetValue(RootNodeProperty, value);
    }

    public FileSystemNode? CurrentNode
    {
        get => (FileSystemNode?)GetValue(CurrentNodeProperty);
        set => SetValue(CurrentNodeProperty, value);
    }

    // ── Events ────────────────────────────────────────────────────────────────

    public event EventHandler<FileSystemNode>? NodeDrillDown;
    public event EventHandler<FileSystemNode>? NodeHovered;
    public event EventHandler<FileSystemNode>? NodeRightClicked;

    // ── Internal state ────────────────────────────────────────────────────────

    private List<LayoutRect> _layout = new();
    private FileSystemNode? _hoveredNode;
    private readonly System.Windows.Controls.ToolTip _tooltip = new();

    // Map each node to its root-level ancestor index (for color)
    private Dictionary<FileSystemNode, int> _topLevelIndex = new();

    // Pre-built brush cache — reused across renders
    private readonly Dictionary<Color, SolidColorBrush> _brushCache = new();

    // Reused pens
    private readonly System.Windows.Media.Pen _borderPen;

    // Text typefaces
    private readonly Typeface _typeface     = new("Segoe UI");
    private readonly Typeface _typefaceBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    // ── Ctor ──────────────────────────────────────────────────────────────────

    public TreeMapControl()
    {
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        _borderPen = new System.Windows.Media.Pen(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), 0.5);
        _borderPen.Freeze();

        ToolTip = _tooltip;
        ToolTipService.SetShowDuration(this, 30000);
        ToolTipService.SetInitialShowDelay(this, 400);

        MouseMove            += OnMouseMove;
        MouseLeave           += OnMouseLeave;
        MouseLeftButtonDown  += OnLeftClick;
        MouseRightButtonDown += OnRightClick;
    }

    // ── Layout triggers ───────────────────────────────────────────────────────

    private static void OnRootChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctrl = (TreeMapControl)d;
        ctrl.BuildTopLevelIndex();
        ctrl.RebuildLayout();
    }

    private static void OnCurrentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((TreeMapControl)d).RebuildLayout();

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        RebuildLayout();
    }

    private void BuildTopLevelIndex()
    {
        _topLevelIndex.Clear();
        _brushCache.Clear();
        var root = RootNode;
        if (root == null) return;
        int i = 0;
        foreach (var child in root.Children)
            AssignIndex(child, i++);
    }

    private void AssignIndex(FileSystemNode node, int index)
    {
        _topLevelIndex[node] = index;
        if (node.IsDirectory)
            foreach (var child in node.Children)
                AssignIndex(child, index);
    }

    private void RebuildLayout()
    {
        _hoveredNode = null;
        var node = CurrentNode ?? RootNode;
        if (node == null || ActualWidth < 4 || ActualHeight < 4)
        {
            _layout = new List<LayoutRect>();
            InvalidateVisual();
            return;
        }

        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        _layout = SquarifiedLayout.Compute(node.Children, bounds);
        InvalidateVisual();
    }

    // ── Rendering ─────────────────────────────────────────────────────────────

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(15, 15, 18)), null, bounds);

        if (_layout.Count == 0)
        {
            DrawEmptyMessage(dc, bounds);
            return;
        }

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        foreach (var item in _layout)
        {
            if (item.Bounds.Width < 1 || item.Bounds.Height < 1) continue;

            bool isHovered = item.Node == _hoveredNode;
            Color baseColor = GetColor(item.Node);
            Color drawColor = isHovered ? ColorPalette.Highlight(baseColor, 1.45) : baseColor;

            dc.DrawRectangle(GetBrush(drawColor), _borderPen, item.Bounds);
            DrawLabel(dc, item, isHovered, dpi);
        }
    }

    private void DrawLabel(DrawingContext dc, LayoutRect item, bool isHovered, double dpi)
    {
        var r = item.Bounds;
        if (r.Width < 24 || r.Height < 14) return;

        string name = item.Node.Name;
        string size = item.Node.DisplaySize;

        bool showSize = r.Width > 60 && r.Height > 28;

        double fontSize = Math.Clamp(Math.Min(r.Height * 0.22, r.Width * 0.12), 9, 14);
        if (isHovered) fontSize = Math.Min(fontSize * 1.1, 15);

        var tf = isHovered ? _typefaceBold : _typeface;

        var nameText = new FormattedText(
            name,
            System.Globalization.CultureInfo.CurrentCulture,
            WpfFlowDirection.LeftToRight,
            tf, fontSize,
            Brushes.White, dpi);

        nameText.MaxTextWidth = r.Width - 4;
        nameText.MaxLineCount = 1;
        nameText.Trimming = TextTrimming.CharacterEllipsis;

        double textY = showSize
            ? r.Y + r.Height * 0.5 - fontSize * 1.1
            : r.Y + (r.Height - nameText.Height) * 0.5;

        // Shadow
        dc.PushOpacity(0.4);
        dc.DrawText(nameText, new Point(r.X + 3, textY + 1));
        dc.Pop();
        dc.DrawText(nameText, new Point(r.X + 2, textY));

        if (showSize)
        {
            double sizeFontSize = Math.Max(fontSize * 0.85, 8);
            var sizeText = new FormattedText(
                size,
                System.Globalization.CultureInfo.CurrentCulture,
                WpfFlowDirection.LeftToRight,
                _typeface, sizeFontSize,
                new SolidColorBrush(Color.FromArgb(200, 210, 210, 210)),
                dpi);

            sizeText.MaxTextWidth = r.Width - 4;
            sizeText.MaxLineCount = 1;
            sizeText.Trimming = TextTrimming.CharacterEllipsis;

            dc.DrawText(sizeText, new Point(r.X + 2, textY + fontSize * 1.25));
        }
    }

    private void DrawEmptyMessage(DrawingContext dc, Rect bounds)
    {
        var msg = new FormattedText(
            "Select a drive or folder and click Scan",
            System.Globalization.CultureInfo.CurrentCulture,
            WpfFlowDirection.LeftToRight,
            _typeface, 16,
            new SolidColorBrush(Color.FromRgb(100, 100, 110)),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

        dc.DrawText(msg, new Point(
            bounds.Width / 2 - msg.Width / 2,
            bounds.Height / 2 - msg.Height / 2));
    }

    // ── Color helpers ─────────────────────────────────────────────────────────

    private Color GetColor(FileSystemNode node)
    {
        _topLevelIndex.TryGetValue(node, out int idx);
        if (node.IsDirectory)
            return ColorPalette.DirectoryColor(idx, 0);
        string ext = Path.GetExtension(node.Name);
        return ColorPalette.FileColor(ext, idx);
    }

    private SolidColorBrush GetBrush(Color c)
    {
        if (!_brushCache.TryGetValue(c, out var brush))
        {
            brush = new SolidColorBrush(c);
            brush.Freeze();
            _brushCache[c] = brush;
        }
        return brush;
    }

    // ── Hit testing ───────────────────────────────────────────────────────────

    private FileSystemNode? HitTest(Point p)
    {
        for (int i = _layout.Count - 1; i >= 0; i--)
        {
            if (_layout[i].Bounds.Contains(p))
                return _layout[i].Node;
        }
        return null;
    }

    // ── Mouse handlers ────────────────────────────────────────────────────────

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        var hit = HitTest(pos);

        if (hit != _hoveredNode)
        {
            _hoveredNode = hit;
            InvalidateVisual();

            if (hit != null)
            {
                NodeHovered?.Invoke(this, hit);
                UpdateTooltip(hit);
            }
        }
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (_hoveredNode != null)
        {
            _hoveredNode = null;
            InvalidateVisual();
        }
    }

    private void OnLeftClick(object sender, MouseButtonEventArgs e)
    {
        var hit = HitTest(e.GetPosition(this));
        if (hit is { IsDirectory: true })
            NodeDrillDown?.Invoke(this, hit);
    }

    private void OnRightClick(object sender, MouseButtonEventArgs e)
    {
        var hit = HitTest(e.GetPosition(this));
        if (hit != null)
            NodeRightClicked?.Invoke(this, hit);
    }

    private void UpdateTooltip(FileSystemNode node)
    {
        string kind = node.IsDirectory ? "Folder" : "File";
        string extra = node.IsDirectory
            ? $"\nFiles: {node.FileCount:N0}"
            : $"\nModified: {node.LastModified:yyyy-MM-dd HH:mm}";
        _tooltip.Background  = new SolidColorBrush(Color.FromRgb(245, 245, 248));
        _tooltip.BorderBrush = new SolidColorBrush(Color.FromRgb(180, 180, 190));
        _tooltip.Padding     = new Thickness(8, 6, 8, 6);
        // Use an explicit TextBlock so the global light-foreground style doesn't apply
        _tooltip.Content = new System.Windows.Controls.TextBlock
        {
            Text       = $"{node.Name}\n{kind}  ·  {node.DisplaySize}{extra}\n{node.FullPath}",
            Foreground = new SolidColorBrush(Color.FromRgb(20, 20, 25)),
            FontSize   = 12,
            FontFamily = new FontFamily("Segoe UI"),
        };
    }
}
