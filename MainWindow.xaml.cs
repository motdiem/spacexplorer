using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SpaceExplorer.Controls;
using SpaceExplorer.Models;
using SpaceExplorer.Services;

namespace SpaceExplorer;

public partial class MainWindow : Window
{
    private readonly FileSystemScanner _scanner = new();
    private CancellationTokenSource? _cts;
    private FileSystemNode? _rootNode;
    private FileSystemNode? _currentNode;
    private bool _isScanning;

    // Breadcrumb stack: list of nodes from root to current
    private readonly List<FileSystemNode> _breadcrumb = new();

    public MainWindow()
    {
        InitializeComponent();
        _scanner.Progress += OnScanProgress;
    }

    // ── UI Event Handlers ─────────────────────────────────────────────────────

    private void PathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) StartScan();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        // Use FolderBrowserDialog via WinForms interop
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Select folder to scan",
            SelectedPath = PathBox.Text,
            ShowNewFolderButton = false
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            PathBox.Text = dlg.SelectedPath;
            StartScan();
        }
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => StartScan();

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        SetScanningState(false);
        SetStatus("Scan cancelled.");
    }

    private void Up_Click(object sender, RoutedEventArgs e) => NavigateUp();

    private void TreeMap_DrillDown(object sender, FileSystemNode node)
    {
        if (node.IsDirectory && node.Children.Count > 0)
            NavigateTo(node);
    }

    private void TreeMap_Hovered(object sender, FileSystemNode node)
    {
        SetStatus($"{node.FullPath}   ({node.DisplaySize}{(node.IsDirectory ? $",  {node.FileCount:N0} files" : "")})");
    }

    private void TreeMap_RightClicked(object sender, FileSystemNode node)
    {
        ShowContextMenu(node);
    }

    // ── Scanning ──────────────────────────────────────────────────────────────

    private async void StartScan()
    {
        string path = PathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!Directory.Exists(path))
        {
            MessageBox.Show($"Path not found:\n{path}", "SpaceExplorer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Cancel any running scan
        _cts?.Cancel();
        _cts = new CancellationTokenSource();

        SetScanningState(true);
        SetStatus("Scanning…");

        _rootNode = null;
        _currentNode = null;
        _breadcrumb.Clear();
        TreeMap.RootNode = null;
        TreeMap.CurrentNode = null;
        UpdateBreadcrumb();
        UpdateDriveInfo(path);

        var sw = Stopwatch.StartNew();
        try
        {
            var node = await _scanner.ScanAsync(path, _cts.Token);
            sw.Stop();

            _rootNode = node;
            _breadcrumb.Add(node);
            _currentNode = node;

            TreeMap.RootNode = node;
            TreeMap.CurrentNode = node;
            UpdateBreadcrumb();
            UpdateDriveInfo(path);

            SetStatus($"Scan complete in {sw.Elapsed.TotalSeconds:F1}s  —  {node.FileCount:N0} files,  {node.DisplaySize}");
        }
        catch (OperationCanceledException)
        {
            SetStatus("Scan cancelled.");
        }
        catch (Exception ex)
        {
            SetStatus($"Error: {ex.Message}");
            MessageBox.Show(ex.Message, "Scan Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetScanningState(false);
        }
    }

    // ── Progress callback (raised on scanner threads → marshal to UI) ─────────

    private void OnScanProgress(object? sender, ScanProgress p)
    {
        Dispatcher.InvokeAsync(() =>
        {
            SetStatus($"Scanning…  {p.FilesScanned:N0} files  ·  {FileSystemNode.FormatSize(p.BytesScanned)}  ·  {TruncatePath(p.CurrentPath, 60)}");
        });
    }

    // ── Navigation ────────────────────────────────────────────────────────────

    private void NavigateTo(FileSystemNode node)
    {
        // If node is already in the breadcrumb, pop back to it
        int idx = _breadcrumb.IndexOf(node);
        if (idx >= 0)
        {
            _breadcrumb.RemoveRange(idx + 1, _breadcrumb.Count - idx - 1);
        }
        else
        {
            _breadcrumb.Add(node);
        }

        _currentNode = node;
        TreeMap.CurrentNode = node;
        UpdateBreadcrumb();
    }

    private void NavigateUp()
    {
        if (_breadcrumb.Count <= 1) return;
        _breadcrumb.RemoveAt(_breadcrumb.Count - 1);
        _currentNode = _breadcrumb[_breadcrumb.Count - 1];
        TreeMap.CurrentNode = _currentNode;
        UpdateBreadcrumb();
    }

    private void UpdateBreadcrumb()
    {
        BreadcrumbPanel.Children.Clear();
        UpButton.IsEnabled = _breadcrumb.Count > 1;
        FileCountLabel.Text = _currentNode != null ? $"{_currentNode.FileCount:N0} files" : string.Empty;

        for (int i = 0; i < _breadcrumb.Count; i++)
        {
            var node = _breadcrumb[i];
            bool isLast = i == _breadcrumb.Count - 1;
            int capturedIndex = i;

            var btn = new Button
            {
                Style = (Style)FindResource("BreadcrumbButton"),
                Content = node.Name,
                FontWeight = isLast ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = isLast
                    ? (Brush)FindResource("FgPrimary")
                    : (Brush)FindResource("FgMuted"),
            };

            btn.Click += (_, _) =>
            {
                // Trim breadcrumb to this position
                _breadcrumb.RemoveRange(capturedIndex + 1, _breadcrumb.Count - capturedIndex - 1);
                _currentNode = _breadcrumb[capturedIndex];
                TreeMap.CurrentNode = _currentNode;
                UpdateBreadcrumb();
            };

            BreadcrumbPanel.Children.Add(btn);

            if (!isLast)
            {
                BreadcrumbPanel.Children.Add(new TextBlock
                {
                    Text = " › ",
                    Foreground = (Brush)FindResource("FgMuted"),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
        }
    }

    // ── Context menu ─────────────────────────────────────────────────────────

    private void ShowContextMenu(FileSystemNode node)
    {
        var menu = new ContextMenu();

        // Open in Explorer
        var openItem = new MenuItem { Header = "Open in Explorer" };
        openItem.Click += (_, _) => OpenInExplorer(node);
        menu.Items.Add(openItem);

        // Properties
        var propsItem = new MenuItem { Header = "Properties" };
        propsItem.Click += (_, _) => ShowProperties(node);
        menu.Items.Add(propsItem);

        menu.Items.Add(new Separator());

        // Copy path
        var copyItem = new MenuItem { Header = "Copy Path" };
        copyItem.Click += (_, _) => Clipboard.SetText(node.FullPath);
        menu.Items.Add(copyItem);

        // Web search
        if (node.IsDirectory)
        {
            var searchItem = new MenuItem { Header = "Search: What is this folder for?" };
            searchItem.Click += (_, _) =>
            {
                string query = Uri.EscapeDataString($"What is the folder \"{node.FullPath}\" for, and is it safe to delete?");
                Process.Start(new ProcessStartInfo($"https://www.google.com/search?q={query}") { UseShellExecute = true });
            };
            menu.Items.Add(searchItem);
        }

        menu.Items.Add(new Separator());

        // Delete
        var deleteItem = new MenuItem
        {
            Header = $"Delete {(node.IsDirectory ? "Folder" : "File")}…",
            Foreground = (Brush)FindResource("Danger"),
        };
        deleteItem.Click += (_, _) => DeleteNode(node);
        menu.Items.Add(deleteItem);

        menu.IsOpen = true;
    }

    private void OpenInExplorer(FileSystemNode node)
    {
        try
        {
            string arg = node.IsDirectory ? node.FullPath : $"/select,\"{node.FullPath}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", arg) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "SpaceExplorer", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ShowProperties(FileSystemNode node)
    {
        ShowFileProperties(node.FullPath);
    }

    private void DeleteNode(FileSystemNode node)
    {
        string kind = node.IsDirectory ? "folder" : "file";
        var result = MessageBox.Show(
            $"Send this {kind} to the Recycle Bin?\n\n{node.FullPath}\n\nSize: {node.DisplaySize}",
            "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        if (result != MessageBoxResult.Yes) return;

        try
        {
            if (node.IsDirectory)
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                    node.FullPath,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                    node.FullPath,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

            SetStatus($"Deleted: {node.FullPath}");

            // Rescan to reflect changes
            if (_rootNode != null)
                StartScan();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not delete:\n{ex.Message}", "SpaceExplorer", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ── Drive info ────────────────────────────────────────────────────────────

    private void UpdateDriveInfo(string path)
    {
        try
        {
            string? root = Path.GetPathRoot(path);
            if (root != null)
            {
                var info = new DriveInfo(root);
                if (info.IsReady)
                {
                    long total = info.TotalSize;
                    long free  = info.AvailableFreeSpace;
                    long used  = total - free;

                    UsedLabel.Text  = $"Used: {FileSystemNode.FormatSize(used)}";
                    FreeLabel.Text  = $"Free: {FileSystemNode.FormatSize(free)}";
                    TotalLabel.Text = $"Total: {FileSystemNode.FormatSize(total)}";
                    return;
                }
            }
        }
        catch { /* fallback */ }

        UsedLabel.Text = FreeLabel.Text = TotalLabel.Text = "—";
    }

    // ── UI helpers ────────────────────────────────────────────────────────────

    private void SetScanningState(bool scanning)
    {
        _isScanning = scanning;
        ScanButton.IsEnabled   = !scanning;
        CancelButton.IsEnabled = scanning;
        PathBox.IsEnabled      = !scanning;
        ProgressBar.Visibility = scanning ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetStatus(string text) => StatusLabel.Text = text;

    private static string TruncatePath(string path, int maxLen)
    {
        if (path.Length <= maxLen) return path;
        return "…" + path[^(maxLen - 1)..];
    }

    // ── Shell integration ─────────────────────────────────────────────────────

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHObjectProperties(IntPtr hwnd, uint shopObjectType, string pszObjectName, string? pszPropertyPage);
    private const uint SHOP_FILEPATH = 0x2;

    private void ShowFileProperties(string path)
    {
        try
        {
            SHObjectProperties(new System.Windows.Interop.WindowInteropHelper(this).Handle, SHOP_FILEPATH, path, null);
        }
        catch
        {
            // Fallback: open parent in Explorer
            OpenInExplorer(new FileSystemNode(Path.GetFileName(path) ?? path, path, false, null, 0));
        }
    }
}
