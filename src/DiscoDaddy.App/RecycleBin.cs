using System.Runtime.InteropServices;

namespace DiscoDaddy.App;

public static class RecycleBin
{
    private const uint Delete = 3;
    // Undoable, no per-file questions, but do warn if Windows would delete for good because an item is too big for the bin.
    private const ushort Flags = 0x0040 | 0x0010 | 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public nint Window;
        public uint Action;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public nint NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BinInfo
    {
        public int StructSize;
        public long Bytes;
        public long Items;
    }

    public static void Send(nint window, IEnumerable<string> folders)
    {
        var operation = new FileOperation { Window = window, Action = Delete, From = string.Join('\0', folders) + "\0\0", Flags = Flags };
        _ = SHFileOperation(ref operation);
    }

    public static long Size()
    {
        var info = new BinInfo { StructSize = Marshal.SizeOf<BinInfo>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? info.Bytes : 0;
    }

    /// <summary>Windows asks its own "are you sure" first.</summary>
    public static void Empty(nint window) => _ = SHEmptyRecycleBin(window, null, 0);

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref FileOperation operation);

    [DllImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? root, ref BinInfo info);

    [DllImport("shell32.dll", EntryPoint = "SHEmptyRecycleBinW", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(nint window, string? root, uint flags);
}
