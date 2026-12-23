namespace SpaceDaddy.Core;

/// <summary>How big something says it is, which is what the Recycle Bin goes by. The map shows the room it really takes, which can be less.</summary>
public static class Weight
{
    private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = true };

    /// <summary>Stops counting as soon as it knows.</summary>
    public static bool IsOver(string path, long limit, CancellationToken cancel = default)
    {
        var left = limit;
        var exact = Scanner.ExactName + path;
        return Directory.Exists(exact) ? !Fits(new DirectoryInfo(exact)) : File.Exists(exact) && !Fits(new FileInfo(exact));

        bool Fits(FileSystemInfo thing)
        {
            if (cancel.IsCancellationRequested) return true;
            if (thing is FileInfo file) return (left -= file.Length) >= 0;
            if ((thing.Attributes & FileAttributes.ReparsePoint) != 0 && Links.PointsElsewhere(thing.FullName)) return true;
            return ((DirectoryInfo)thing).EnumerateFileSystemInfos("*", Everything).All(Fits);
        }
    }
}
