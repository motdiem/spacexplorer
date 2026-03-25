using System.Collections.Generic;
using System.IO;

namespace SpaceExplorer.Models;

public sealed class FileSystemNode
{
    public string Name { get; }
    public string FullPath { get; }
    public bool IsDirectory { get; }
    public FileSystemNode? Parent { get; }
    public long LastModifiedTicks { get; }

    // Written from scanner thread(s), read from UI thread after scan completes
    public long Size;
    public long FileCount;
    public List<FileSystemNode> Children { get; } = new();

    public FileSystemNode(string name, string fullPath, bool isDirectory, FileSystemNode? parent, long lastModifiedTicks)
    {
        Name = name;
        FullPath = fullPath;
        IsDirectory = isDirectory;
        Parent = parent;
        LastModifiedTicks = lastModifiedTicks;
    }

    public string DisplaySize => FormatSize(Size);
    public System.DateTime LastModified => new System.DateTime(LastModifiedTicks, System.DateTimeKind.Utc).ToLocalTime();

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        if (bytes < 1024L * 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
        return $"{bytes / (1024.0 * 1024 * 1024 * 1024):F2} TB";
    }
}
