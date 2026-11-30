using System.Runtime.InteropServices;
using static DiskLens.App.Services.NativeRecycleInterop;

namespace DiskLens.App.Services.SafeCleanup;

// RecycleItem has no permanent-delete fallback. Keep the ordinary Explorer
// DeleteItem flow, including its fallback confirmation, for manual recycling.
internal sealed class WindowsCleanupRecycler : IDisposable
{
    private static readonly Guid RecycleBinFolder = new("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
    private static readonly Guid TransferHandler = new("D5E346A1-F753-4932-B403-4574800E2498");
    private static readonly Guid TransferSourceId = typeof(ITransferSource).GUID;
    private IShellItem? _recycleBin;

    internal static CleanupRecycleBinSummary? QueryRecycleBin()
    {
        var summary = new RecycleBinInfo { Size = Marshal.SizeOf<RecycleBinInfo>() };
        return SHQueryRecycleBin(null, ref summary) == 0 ? new(summary.Items, summary.Bytes) : null;
    }

    internal CleanupOutcome Recycle(string path, Func<bool> stillMatches)
    {
        IShellItem? item = null;
        IShellItem? parent = null;
        IShellItem? recycled = null;
        ITransferSource? source = null;
        var transfer = IntPtr.Zero;
        try
        {
            if (_recycleBin is null && SHGetKnownFolderItem(RecycleBinFolder, 0, IntPtr.Zero, ShellItemInterfaceId, out _recycleBin) < 0)
                return CleanupOutcome.Unavailable;
            if (_recycleBin is null) return CleanupOutcome.Unavailable;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ShellItemInterfaceId, out item) < 0
                || item.GetParent(out parent) < 0) return CleanupOutcome.Unavailable;
            if (parent.BindToHandler(IntPtr.Zero, TransferHandler, TransferSourceId, out transfer) < 0)
                return CleanupOutcome.Unavailable;
            source = (ITransferSource)Marshal.GetObjectForIUnknown(transfer);

            if (!stillMatches()) return CleanupOutcome.Changed;
            var status = source.RecycleItem(item, _recycleBin, 0, out recycled);
            return status switch
            {
                UserCancelled or EngineCancelled or Abort => CleanupOutcome.Cancelled,
                RecycleForceNuke or RecycleSizeTooBig or RecyclePathTooLong or RecycleBinNotFound or UserIgnored
                    => CleanupOutcome.CannotRecycle,
                0 or CopyEngineYes or DontProcessChildren or AlreadyDone when recycled is not null
                    && CleanupFileAccess.IsMissing(path) => CleanupOutcome.Processed,
                _ => CleanupOutcome.Failed,
            };
        }
        catch (COMException) { return CleanupOutcome.Failed; }
        finally
        {
            Release(recycled);
            Release(source);
            if (transfer != IntPtr.Zero) Marshal.Release(transfer);
            Release(parent);
            Release(item);
        }
    }

    public void Dispose()
    {
        Release(_recycleBin);
        _recycleBin = null;
    }

    private static void Release(object? value)
    {
        if (value is not null) Marshal.ReleaseComObject(value);
    }

    [DllImport("shell32.dll", PreserveSig = true)]
    private static extern int SHGetKnownFolderItem(in Guid folder, uint flags, IntPtr token,
        in Guid interfaceId, [MarshalAs(UnmanagedType.Interface)] out IShellItem? item);

    [StructLayout(LayoutKind.Sequential)]
    private struct RecycleBinInfo
    {
        public int Size;
        public long Bytes;
        public long Items;
    }

    [DllImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHQueryRecycleBin(string? path, ref RecycleBinInfo summary);

    [ComImport, Guid("00ADB003-BDE9-45C6-8E29-D09F9353E108"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITransferSource
    {
        [PreserveSig] int Advise(IntPtr sink, out uint cookie);
        [PreserveSig] int Unadvise(uint cookie);
        [PreserveSig] int SetProperties(IntPtr properties);
        [PreserveSig] int OpenItem(IShellItem item, uint flags, in Guid id, out IntPtr handle);
        [PreserveSig] int MoveItem(IShellItem item, IShellItem destination,
            [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out IShellItem moved);
        [PreserveSig] int RecycleItem(IShellItem item, IShellItem destination, uint flags, out IShellItem? recycled);
    }
}
