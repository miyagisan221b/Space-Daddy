using System.Runtime.InteropServices;

namespace SpaceDaddy.App;

/// <summary>Windows' own way to move something to the Recycle Bin, without any of its windows. Needs a thread of the kind windows run on.</summary>
internal static class FileOperation
{
    private const uint AllowUndo = 0x0040;
    private const uint NoWindows = 0x0004 | 0x0010 | 0x0200 | 0x0400;
    private const uint RecycleOnDelete = 0x00080000;

    /// <summary>Check <see cref="BinLimit"/> first. Windows deletes something too big for good, and gives no sign of it here.</summary>
    /// <returns>False when Windows says it can't go in the bin, such as when a path inside is too long. Then it's left alone.</returns>
    public static bool Recycle(string path, CancellationToken cancel)
    {
        var itemType = typeof(IShellItem).GUID;
        if (SHCreateItemFromParsingName(path, 0, ref itemType, out var item) != 0) return true;
        var operation = (IFileOperation)new FileOperationClass();
        try
        {
            var watcher = new Watcher(cancel);
            Marshal.ThrowExceptionForHR(operation.SetOperationFlags(AllowUndo | NoWindows | RecycleOnDelete));
            Marshal.ThrowExceptionForHR(operation.DeleteItem(item, watcher));
            Marshal.ThrowExceptionForHR(operation.Advise(watcher, out var cookie));
            // What it returns doesn't say much. The caller looks at whether the thing is still there.
            _ = operation.PerformOperations();
            _ = operation.Unadvise(cookie);
            return !watcher.WouldBeForGood;
        }
        finally
        {
            Marshal.FinalReleaseComObject(operation);
            Marshal.FinalReleaseComObject(item);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, ref Guid type, out IShellItem item);

    private sealed class Watcher(CancellationToken cancel) : IFileOperationProgressSink
    {
        private const int Ok = 0;
        private const int Abort = unchecked((int)0x80004004);
        private const uint RecycleIfPossible = 0x80;

        public bool WouldBeForGood { get; private set; }

        private int GoOn => cancel.IsCancellationRequested ? Abort : Ok;

        // Windows leaves this mark off for most things it can't recycle. Going on would delete them for good without a word.
        public int PreDeleteItem(uint flags, IShellItem item)
        {
            if ((flags & RecycleIfPossible) != 0) return GoOn;
            WouldBeForGood = true;
            return Abort;
        }

        public int UpdateProgress(uint total, uint soFar) => GoOn;

        public int StartOperations() => Ok;
        public int FinishOperations(int result) => Ok;
        public int PreRenameItem(uint flags, IShellItem item, string name) => Ok;
        public int PostRenameItem(uint flags, IShellItem item, string name, int result, IShellItem made) => Ok;
        public int PreMoveItem(uint flags, IShellItem item, IShellItem to, string name) => Ok;
        public int PostMoveItem(uint flags, IShellItem item, IShellItem to, string name, int result, IShellItem made) => Ok;
        public int PreCopyItem(uint flags, IShellItem item, IShellItem to, string name) => Ok;
        public int PostCopyItem(uint flags, IShellItem item, IShellItem to, string name, int result, IShellItem made) => Ok;
        public int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem made) => Ok;
        public int PreNewItem(uint flags, IShellItem to, string name) => Ok;
        public int PostNewItem(uint flags, IShellItem to, string name, string template, uint attributes, int result, IShellItem made) => Ok;
        public int ResetTimer() => Ok;
        public int PauseTimer() => Ok;
        public int ResumeTimer() => Ok;
    }

    [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
    private class FileOperationClass;

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem;

    // The order matters: Windows finds each of these by its place in the list.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        [PreserveSig] int Advise(IFileOperationProgressSink sink, out uint cookie);
        [PreserveSig] int Unadvise(uint cookie);
        [PreserveSig] int SetOperationFlags(uint flags);
        [PreserveSig] int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        [PreserveSig] int SetProgressDialog(nint dialog);
        [PreserveSig] int SetProperties(nint properties);
        [PreserveSig] int SetOwnerWindow(nint window);
        [PreserveSig] int ApplyPropertiesToItem(IShellItem item);
        [PreserveSig] int ApplyPropertiesToItems(nint items);
        [PreserveSig] int RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink? sink);
        [PreserveSig] int RenameItems(nint items, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int MoveItem(IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
        [PreserveSig] int MoveItems(nint items, IShellItem to);
        [PreserveSig] int CopyItem(IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
        [PreserveSig] int CopyItems(nint items, IShellItem to);
        [PreserveSig] int DeleteItem(IShellItem item, IFileOperationProgressSink? sink);
        [PreserveSig] int DeleteItems(nint items);
        [PreserveSig] int NewItem(IShellItem to, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, IFileOperationProgressSink? sink);
        [PreserveSig] int PerformOperations();
        [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int PostRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, IShellItem made);
        [PreserveSig] int PreMoveItem(uint flags, IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int PostMoveItem(uint flags, IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, IShellItem made);
        [PreserveSig] int PreCopyItem(uint flags, IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int PostCopyItem(uint flags, IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, IShellItem made);
        [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
        [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem made);
        [PreserveSig] int PreNewItem(uint flags, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int PostNewItem(uint flags, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string template, uint attributes, int result, IShellItem made);
        [PreserveSig] int UpdateProgress(uint total, uint soFar);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
}
