using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DiskLens.App.Services.SafeCleanup;

internal readonly record struct CleanupFileStamp(uint Volume, ulong FileId, long Bytes,
    long Created, long Modified, long Changed, FileAttributes Attributes);

internal static class CleanupFileAccess
{
    private const uint ReadAttributes = 0x80;
    private const uint ListDirectory = 0x01;
    private const uint DeleteAccess = 0x10000;
    private const uint OpenExisting = 3;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint OpenNoRecall = 0x00100000;
    private const uint BackupSemantics = 0x02000000;
    private const int FileBasicInfoClass = 0;
    private const int FileDispositionInfo = 4;
    private const FileAttributes ExcludedAttributes = FileAttributes.ReparsePoint | FileAttributes.Offline
        | FileAttributes.System | FileAttributes.ReadOnly | FileAttributes.Encrypted;

    internal static SafeFileHandle OpenDirectory(string path, bool shareDelete = false) =>
        CreateFile(path, ListDirectory | ReadAttributes, FileShare.Read | FileShare.Write
            | (shareDelete ? FileShare.Delete : FileShare.None), IntPtr.Zero, OpenExisting,
            BackupSemantics | OpenReparsePoint | OpenNoRecall, IntPtr.Zero);

    internal static SafeFileHandle OpenDirectoryForRemoval(string path, CleanupMode mode) =>
        CreateFile(path, ReadAttributes | DeleteAccess,
            mode == CleanupMode.Recycle ? FileShare.Read | FileShare.Delete : FileShare.None,
            IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint | OpenNoRecall, IntPtr.Zero);

    internal static bool IsPlainDirectory(SafeFileHandle handle) =>
        !handle.IsInvalid && GetFileInformationByHandle(handle, out var data)
        && (data.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline))
            == FileAttributes.Directory;

    internal static SafeFileHandle OpenFile(string path, CleanupMode? mode) =>
        CreateFile(path, ReadAttributes | (mode.HasValue ? DeleteAccess : 0u),
            mode switch
            {
                CleanupMode.Recycle => FileShare.Delete,
                CleanupMode.DeletePermanently => FileShare.None,
                _ => FileShare.ReadWrite | FileShare.Delete,
            }, IntPtr.Zero, OpenExisting, OpenReparsePoint | OpenNoRecall, IntPtr.Zero);

    internal static bool TryReadStamp(SafeFileHandle handle, out CleanupFileStamp stamp, bool isDirectory = false)
    {
        stamp = default;
        var excluded = isDirectory ? ExcludedAttributes & ~FileAttributes.ReadOnly : ExcludedAttributes;
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var file)
            || (file.Attributes & excluded) != 0
            || ((file.Attributes & FileAttributes.Directory) != 0) != isDirectory
            || (!isDirectory && file.LinkCount != 1)
            || !GetFileInformationByHandleEx(handle, FileBasicInfoClass, out var times,
                (uint)Marshal.SizeOf<BasicFileInformation>()))
            return false;

        var identity = Combine(file.IndexHigh, file.IndexLow);
        if (identity == 0) return false;
        stamp = new(file.VolumeSerial, identity, isDirectory ? 0 : (long)Combine(file.SizeHigh, file.SizeLow),
            times.Created, times.Modified, times.Changed, file.Attributes);
        return stamp.Bytes >= 0 && stamp.Created > 0 && stamp.Modified > 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicFileInformation
    {
        public long Created, Accessed, Modified, Changed;
        public FileAttributes Attributes;
    }

    // Called on the same file handle that passed the final identity checks.
    // Windows removes the file on close, with no second lookup by name.
    internal static bool DeleteOnClose(SafeFileHandle file) =>
        SetFileInformationByHandle(file, FileDispositionInfo, new FileDisposition { DeleteFile = 1 }, 1);

    internal static bool IsMissing(string path)
    {
        try { _ = File.GetAttributes(path); return false; }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static ulong Combine(uint high, uint low) => ((ulong)high << 32) | low;

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public FileAttributes Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Modified;
        public uint VolumeSerial;
        public uint SizeHigh, SizeLow;
        public uint LinkCount;
        public uint IndexHigh, IndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileDisposition { public byte DeleteFile; }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation data);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int informationClass,
        out BasicFileInformation information, uint bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass,
        in FileDisposition information, uint bytes);
}

// Hold the parent chain while accessing a candidate, so its directories
// cannot be renamed between checking a path and opening its file.
internal sealed class CleanupDirectoryLease : IDisposable
{
    private readonly List<SafeFileHandle> _directories = [];

    private CleanupDirectoryLease() { }

    internal static CleanupDirectoryLease? TryOpen(string volume, string directory, out CleanupOutcome failure)
    {
        failure = CleanupOutcome.Unavailable;
        if (!directory.StartsWith(volume, StringComparison.OrdinalIgnoreCase)) return null;
        var lease = new CleanupDirectoryLease();
        var path = volume;
        if (!lease.Add(path, out failure)) return null;
        foreach (var component in directory[volume.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            path = Path.Combine(path, component);
            if (lease.Add(path, out failure)) continue;
            lease.Dispose();
            return null;
        }
        return lease;
    }

    private bool Add(string path, out CleanupOutcome failure)
    {
        var handle = CleanupFileAccess.OpenDirectory(path);
        if (handle.IsInvalid)
        {
            failure = Marshal.GetLastWin32Error() is 2 or 3 ? CleanupOutcome.Changed : CleanupOutcome.Unavailable;
            handle.Dispose();
            return false;
        }
        if (!CleanupFileAccess.IsPlainDirectory(handle))
        {
            failure = CleanupOutcome.Unavailable;
            handle.Dispose();
            return false;
        }
        _directories.Add(handle);
        failure = CleanupOutcome.Processed;
        return true;
    }

    public void Dispose()
    {
        for (var index = _directories.Count - 1; index >= 0; index--) _directories[index].Dispose();
        _directories.Clear();
    }
}
