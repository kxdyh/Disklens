using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DiskLens.App.Services.SafeCleanup;

internal enum CustomCleanupStatus { Ready, Missing, TypeChanged, Unavailable }

internal sealed record CustomCleanupCheck(CustomCleanupEntry Entry, CustomCleanupStatus Status, CleanupFileStamp Stamp = default,
    IReadOnlyDictionary<string, CleanupFileStamp>? Contents = null, long Bytes = 0)
{
    internal string Path => Entry.Path;
    internal string Volume => Path[..3];
}

internal readonly record struct CustomCleanupRemoval(CleanupOutcome Outcome, long Bytes = 0, bool Affected = false);

internal static class CustomCleanupTarget
{
    internal static CustomCleanupCheck Inspect(CustomCleanupEntry entry, CancellationToken token)
    {
        if (!IsSupportedVolume(entry.Path[..3])) return new(entry, CustomCleanupStatus.Unavailable);
        using var parent = CleanupDirectoryLease.TryOpen(entry.Path[..3], Path.GetDirectoryName(entry.Path)!, out var outcome);
        if (parent is null)
            return new(entry, outcome == CleanupOutcome.Changed ? CustomCleanupStatus.Missing : CustomCleanupStatus.Unavailable);

        try
        {
            var isDirectory = File.GetAttributes(entry.Path).HasFlag(FileAttributes.Directory);
            if (entry.IsDirectory != isDirectory) return new(entry, CustomCleanupStatus.TypeChanged);
            if (!isDirectory)
            {
                using var file = CleanupFileAccess.OpenFile(entry.Path, null);
                return CleanupFileAccess.TryReadStamp(file, out var stamp)
                    ? new(entry, CustomCleanupStatus.Ready, stamp, Bytes: stamp.Bytes)
                    : new(entry, CustomCleanupStatus.Unavailable);
            }

            var contents = new Dictionary<string, CleanupFileStamp>(StringComparer.Ordinal);
            if (!InspectDirectory(entry.Path, contents, token, depth: 0, out var directory))
                return new(entry, CustomCleanupStatus.Unavailable);
            contents.Remove(entry.Path);
            return new(entry, CustomCleanupStatus.Ready, directory, contents, contents.Values.Sum(file => file.Bytes));
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(entry, CustomCleanupStatus.Missing);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new(entry, CustomCleanupStatus.Unavailable);
        }
    }

    private static bool InspectDirectory(string path, Dictionary<string, CleanupFileStamp> entries, CancellationToken token,
        int depth, out CleanupFileStamp directory)
    {
        token.ThrowIfCancellationRequested();
        using var handle = CleanupFileAccess.OpenDirectory(path);
        if (!CleanupFileAccess.TryReadStamp(handle, out directory, isDirectory: true)) return false;
        if (depth >= 128) return false;
        entries.Add(path, directory);
        foreach (var child in Directory.EnumerateFileSystemEntries(path))
        {
            token.ThrowIfCancellationRequested();
            if (File.GetAttributes(child).HasFlag(FileAttributes.Directory))
            {
                if (!InspectDirectory(child, entries, token, depth + 1, out _)) return false;
            }
            else
            {
                using var file = CleanupFileAccess.OpenFile(child, null);
                if (!CleanupFileAccess.TryReadStamp(file, out var stamp)) return false;
                entries.Add(child, stamp);
            }
        }
        return CleanupFileAccess.TryReadStamp(handle, out var after, isDirectory: true) && after == directory;
    }

    internal static CustomCleanupRemoval Remove(CustomCleanupCheck expected, CleanupMode mode, WindowsCleanupRecycler? recycler,
        CancellationToken token)
    {
        using var parent = CleanupDirectoryLease.TryOpen(expected.Volume, Path.GetDirectoryName(expected.Path)!, out var failure);
        if (parent is null) return new(failure);
        CustomCleanupCheck current;
        try { current = Inspect(expected.Entry, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return new(CleanupOutcome.Cancelled); }
        if (!Matches(expected, current)) return new(CleanupOutcome.Changed);
        if (token.IsCancellationRequested) return new(CleanupOutcome.Cancelled);

        if (recycler is not null)
        {
            using var handle = OpenForRemoval(current.Path, current.Entry.IsDirectory, mode);
            if (handle.IsInvalid) return new(OpenFailure());
            if (!CleanupFileAccess.TryReadStamp(handle, out var stamp, current.Entry.IsDirectory) || stamp != current.Stamp)
                return new(CleanupOutcome.Changed);
            var outcome = recycler.Recycle(current.Path, () =>
            {
                using var named = current.Entry.IsDirectory ? CleanupFileAccess.OpenDirectory(current.Path, shareDelete: true)
                    : CleanupFileAccess.OpenFile(current.Path, null);
                return CleanupFileAccess.TryReadStamp(named, out var verified, current.Entry.IsDirectory) && verified == stamp;
            });
            return outcome == CleanupOutcome.Processed ? new(outcome, current.Bytes, Affected: true) : new(outcome);
        }

        long removedBytes = 0;
        var affected = false;
        if (current.Contents is not null)
        {
            // Delete only inspected files, then remove directories if still empty.
            // An entry added during cleanup therefore keeps its parent in place.
            foreach (var (path, stamp) in current.Contents.OrderByDescending(entry => entry.Key.Length))
            {
                if (token.IsCancellationRequested) return new(CleanupOutcome.Cancelled, removedBytes, affected);
                var outcome = Delete(current.Volume, path, stamp);
                if (outcome != CleanupOutcome.Processed) return new(outcome, removedBytes, affected);
                removedBytes += stamp.Bytes;
                affected = true;
            }
        }
        if (token.IsCancellationRequested) return new(CleanupOutcome.Cancelled, removedBytes, affected);
        var rootOutcome = Delete(current.Volume, current.Path, current.Stamp);
        return rootOutcome == CleanupOutcome.Processed ? new(rootOutcome, current.Bytes, Affected: true)
            : new(rootOutcome, removedBytes, affected);
    }

    private static bool Matches(CustomCleanupCheck expected, CustomCleanupCheck current) =>
        current.Status == CustomCleanupStatus.Ready && current.Stamp == expected.Stamp
        && (expected.Contents is null || current.Contents is not null && current.Contents.Count == expected.Contents.Count
            && expected.Contents.All(entry => current.Contents.TryGetValue(entry.Key, out var stamp) && stamp == entry.Value));

    private static CleanupOutcome Delete(string volume, string path, CleanupFileStamp expected)
    {
        using var parent = CleanupDirectoryLease.TryOpen(volume, Path.GetDirectoryName(path)!, out var failure);
        if (parent is null) return failure;
        var isDirectory = expected.Attributes.HasFlag(FileAttributes.Directory);
        using var handle = OpenForRemoval(path, isDirectory, CleanupMode.DeletePermanently);
        if (handle.IsInvalid) return OpenFailure();
        if (!CleanupFileAccess.TryReadStamp(handle, out var current, isDirectory)
            || (isDirectory ? current.Volume != expected.Volume || current.FileId != expected.FileId || current.Created != expected.Created
                : current != expected))
            return CleanupOutcome.Changed;
        if (!CleanupFileAccess.DeleteOnClose(handle)) return CleanupOutcome.Failed;
        handle.Dispose();
        return CleanupFileAccess.IsMissing(path) ? CleanupOutcome.Processed : CleanupOutcome.Failed;
    }

    private static SafeFileHandle OpenForRemoval(string path, bool isDirectory, CleanupMode mode) => isDirectory
        ? CleanupFileAccess.OpenDirectoryForRemoval(path, mode) : CleanupFileAccess.OpenFile(path, mode);

    private static CleanupOutcome OpenFailure() => Marshal.GetLastWin32Error() switch
    {
        2 or 3 => CleanupOutcome.Changed,
        32 or 33 => CleanupOutcome.InUse,
        _ => CleanupOutcome.Unavailable,
    };

    internal static bool IsSupportedVolume(string volume)
    {
        try
        {
            var drive = new DriveInfo(volume);
            return drive.IsReady && drive.DriveType is DriveType.Fixed or DriveType.Removable
                && drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }
}
