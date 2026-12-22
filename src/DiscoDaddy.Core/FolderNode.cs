namespace DiscoDaddy.Core;

public sealed record BigFile(string Name, long Bytes)
{
    public const long Smallest = 20L * 1024 * 1024;
}

public sealed class FolderNode(string name, FolderNode? parent)
{
    public string Name { get; } = name;
    public FolderNode? Parent { get; private set; } = parent;
    public FolderNode[] Children { get; internal set; } = [];
    public BigFile[] BigFiles { get; internal set; } = [];
    public long OwnBytes { get; internal set; }
    public long TotalBytes { get; internal set; }
    public long FileCount { get; internal set; }
    public bool Unreadable { get; internal set; }

    public string Path => Parent is null ? Name : System.IO.Path.Join(Parent.Path, Name);

    /// <summary>The folder at this path, or the nearest one above it that is known.</summary>
    public FolderNode Nearest(string path)
    {
        var node = this;
        var top = Path;
        if (!path.StartsWith(top, StringComparison.OrdinalIgnoreCase)) return node;
        foreach (var part in path[top.Length..].Split(System.IO.Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            if (node.Children.FirstOrDefault(c => c.Name.Equals(part, StringComparison.OrdinalIgnoreCase)) is not { } child) break;
            node = child;
        }
        return node;
    }

    public IEnumerable<FolderNode> Everything() => Children.SelectMany(c => c.Everything()).Prepend(this);

    public void Remove(FolderNode child)
    {
        if (!Children.Contains(child)) return;
        Children = [.. Children.Where(c => c != child)];
        Grow(-child.TotalBytes);
    }

    public void Remove(BigFile file)
    {
        if (!BigFiles.Contains(file)) return;
        BigFiles = [.. BigFiles.Where(f => f != file)];
        Grow(-file.Bytes);
    }

    /// <summary>Takes over the contents of a newer scan of this same folder.</summary>
    public void Update(FolderNode fresh)
    {
        Children = fresh.Children;
        foreach (var child in Children) child.Parent = this;
        BigFiles = fresh.BigFiles;
        Grow(fresh.TotalBytes - TotalBytes);
    }

    private void Grow(long bytes)
    {
        for (var node = this; node is not null; node = node.Parent) node.TotalBytes += bytes;
    }

    internal void AddUp()
    {
        TotalBytes = OwnBytes;
        foreach (var child in Children)
        {
            child.AddUp();
            TotalBytes += child.TotalBytes;
            FileCount += child.FileCount;
        }
    }
}
