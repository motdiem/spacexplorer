using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using SpaceExplorer.Models;

namespace SpaceExplorer.Services;

public record ScanProgress(string CurrentPath, long FilesScanned, long BytesScanned);

public class FileSystemScanner
{
    private static readonly HashSet<string> SkippedFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin",
        "System Volume Information",
        "$WINDOWS.~BT",
        "$WINDOWS.~WS",
        "Recovery",
    };

    public event EventHandler<ScanProgress>? Progress;

    private long _filesScanned;
    private long _bytesScanned;

    public async Task<FileSystemNode> ScanAsync(string rootPath, CancellationToken ct)
    {
        _filesScanned = 0;
        _bytesScanned = 0;

        string name = rootPath.Length <= 3 ? rootPath : Path.GetFileName(rootPath);
        if (string.IsNullOrEmpty(name)) name = rootPath;
        var root = new FileSystemNode(name, rootPath, isDirectory: true, parent: null, lastModifiedTicks: 0);

        // ── Flat work-queue scanner ───────────────────────────────────────────
        // Using a Channel avoids the semaphore-in-recursive-async deadlock:
        // each worker synchronously enumerates one directory and enqueues
        // subdirs for other workers — no task holds a slot while waiting for children.
        // ─────────────────────────────────────────────────────────────────────
        var channel = Channel.CreateUnbounded<FileSystemNode>(
            new UnboundedChannelOptions { SingleWriter = false, SingleReader = false });

        channel.Writer.TryWrite(root);
        long pending = 1; // number of nodes not yet fully processed

        int numWorkers = Math.Clamp(Environment.ProcessorCount, 2, 8);
        var workers = new Task[numWorkers];

        for (int w = 0; w < numWorkers; w++)
        {
            workers[w] = Task.Run(async () =>
            {
                while (await channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
                {
                    while (channel.Reader.TryRead(out var node))
                    {
                        ProcessDirectory(node, channel, ref pending, ct);

                        if (Interlocked.Decrement(ref pending) == 0)
                            channel.Writer.Complete(); // no more work will be enqueued
                    }
                }
            }, ct);
        }

        await Task.WhenAll(workers).ConfigureAwait(false);

        // Bottom-up size/count rollup (tree is fully built, single-threaded pass)
        ComputeSizes(root);
        return root;
    }

    // ── Per-node processing (runs on a thread-pool thread) ────────────────────

    private void ProcessDirectory(
        FileSystemNode node,
        Channel<FileSystemNode> channel,
        ref long pending,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        Win32FindData[] entries;
        try { entries = NativeEnumerate(node.FullPath); }
        catch { return; } // access denied or path vanished

        foreach (var entry in entries)
        {
            bool isDir = (entry.dwFileAttributes & FileAttributes.Directory) != 0;
            bool isReparse = (entry.dwFileAttributes & FileAttributes.ReparsePoint) != 0;
            string childPath = node.FullPath.TrimEnd('\\') + '\\' + entry.cFileName;

            if (isDir)
            {
                if (isReparse) continue;
                if (SkippedFolderNames.Contains(entry.cFileName)) continue;

                var child = new FileSystemNode(entry.cFileName, childPath,
                    isDirectory: true, node, lastModifiedTicks: 0);

                // Increment BEFORE writing so pending never drops to 0 prematurely
                Interlocked.Increment(ref pending);
                node.Children.Add(child);
                channel.Writer.TryWrite(child);
            }
            else
            {
                long size = ((long)entry.nFileSizeHigh << 32) | entry.nFileSizeLow;
                var child = new FileSystemNode(entry.cFileName, childPath,
                    isDirectory: false, node, entry.ftLastWriteTime.ToTicks());
                child.Size = size;
                child.FileCount = 1;
                node.Children.Add(child);

                Interlocked.Add(ref _bytesScanned, size);
                long fc = Interlocked.Increment(ref _filesScanned);
                if (fc % 2000 == 0)
                    Progress?.Invoke(this, new ScanProgress(node.FullPath, fc, Interlocked.Read(ref _bytesScanned)));
            }
        }
    }

    // ── Bottom-up size rollup ─────────────────────────────────────────────────

    private static void ComputeSizes(FileSystemNode node)
    {
        if (!node.IsDirectory) return;

        long size = 0, count = 0;
        foreach (var child in node.Children)
        {
            if (child.IsDirectory) ComputeSizes(child);
            size  += child.Size;
            count += child.FileCount;
        }
        node.Size      = size;
        node.FileCount = count;
    }

    // ── Fast native directory enumeration ────────────────────────────────────

    private static Win32FindData[] NativeEnumerate(string directory)
    {
        var results = new List<Win32FindData>(64);
        string searchPath = directory.TrimEnd('\\', '/') + "\\*";

        IntPtr handle = FindFirstFileEx(
            searchPath,
            FindExInfoLevel.Basic,
            out Win32FindData data,
            FindExSearchOp.NameMatch,
            IntPtr.Zero,
            FindExAdditionalFlags.LargeFetch);

        if (handle == INVALID_HANDLE_VALUE)
        {
            int err = Marshal.GetLastWin32Error();
            if (err is ERROR_ACCESS_DENIED or ERROR_PATH_NOT_FOUND or ERROR_FILE_NOT_FOUND)
                return Array.Empty<Win32FindData>();
            throw new IOException($"FindFirstFileEx failed on '{directory}' (Win32 error {err})");
        }

        try
        {
            do
            {
                if (data.cFileName is "." or "..") continue;
                results.Add(data);
            }
            while (FindNextFile(handle, out data));
        }
        finally
        {
            FindClose(handle);
        }

        return results.ToArray();
    }

    // ── P/Invoke ──────────────────────────────────────────────────────────────

    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);
    private const int ERROR_ACCESS_DENIED  = 5;
    private const int ERROR_PATH_NOT_FOUND = 3;
    private const int ERROR_FILE_NOT_FOUND = 2;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstFileEx(
        string lpFileName, FindExInfoLevel fInfoLevelId,
        out Win32FindData lpFindFileData, FindExSearchOp fSearchOp,
        IntPtr lpSearchFilter, FindExAdditionalFlags dwAdditionalFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool FindNextFile(IntPtr hFindFile, out Win32FindData lpFindFileData);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FindClose(IntPtr hFindFile);

    private enum FindExInfoLevel { Standard = 0, Basic = 1 }
    private enum FindExSearchOp  { NameMatch = 0 }

    [Flags]
    private enum FindExAdditionalFlags { None = 0, CaseSensitive = 1, LargeFetch = 2 }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct Win32FindData
    {
        public FileAttributes dwFileAttributes;
        public FileTime ftCreationTime;
        public FileTime ftLastAccessTime;
        public FileTime ftLastWriteTime;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint dwReserved0;
        public uint dwReserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string cFileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
        public string cAlternateFileName;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FileTime
    {
        public uint Low;
        public uint High;
        public long ToTicks() => ((long)High << 32) | Low;
    }
}
