using System.Runtime.InteropServices;

namespace SpaceDaddy.Core;

public static partial class Links
{
    private const uint NameSurrogateBit = 0x20000000;
    private const int FindDataSize = 592;
    private const int ReparseTagOffset = 36;

    // Junctions, symlinks and mounted volumes point elsewhere. OneDrive folders are reparse points too, but hold real files.
    public static bool PointsElsewhere(string path)
    {
        if (!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return false;

        var data = new byte[FindDataSize];
        var handle = FindFirstFile(path, data);
        if (handle == -1) return true;
        FindClose(handle);
        return (BitConverter.ToUInt32(data, ReparseTagOffset) & NameSurrogateBit) != 0;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "FindFirstFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindFirstFile(string path, [Out] byte[] data);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FindClose(nint handle);
}
