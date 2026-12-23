namespace SpaceDaddy.Core;

public sealed record BigFile(string Name, long Bytes)
{
    public const long Smallest = 20L * 1024 * 1024;
}

public sealed class FolderNode(string name, FolderNode? parent)
{
    private const double NearlyAll = 0.98;

    public string Name { get; } = name;
    public FolderNode? Parent { get; private set; } = parent;
    public FolderNode[] Children { get; internal set; } = [];
    public BigFile[] BigFiles { get; internal set; } = [];
    public long OwnBytes { get; internal set; }
    public long TotalBytes { get; internal set; }
    public long FileCount { get; internal set; }
    public bool Unreadable { get; internal set; }

    /// <summary>How much of each kind of file there is. Only on the top folder of a fresh scan.</summary>
    public Dictionary<string, long>? Kinds { get; internal set; }

    public string Path => Parent is null ? Name : System.IO.Path.Join(Parent.Path, Name);

    // The one subfolder that holds nearly everything here, when there is one. Steam's "common" is the classic case.
    // A drive never counts as a wrapper: its top folders are how people find their way.
    private FolderNode? Wrapped => Parent is null || TotalBytes <= 0 ? null
        : Children.FirstOrDefault(c => c.TotalBytes >= NearlyAll * TotalBytes && (c.Children.Length > 0 || c.BigFiles.Length > 0));

    /// <summary>This folder, or the first one inside it that isn't just a wrapper around another.</summary>
    public FolderNode Contents
    {
        get
        {
            var node = this;
            while (node.Wrapped is { } inner) node = inner;
            return node;
        }
    }

    /// <summary>The folder people see for this one: itself, or the outermost wrapper around it.</summary>
    public FolderNode Outer
    {
        get
        {
            var node = this;
            while (node.Parent is { } parent && parent.Wrapped == node) node = parent;
            return node;
        }
    }

    public bool HasInside => Children.Length > 0 || BigFiles.Length > 0;

    /// <summary>The next folder up that people see.</summary>
    public FolderNode? Above => Outer.Parent?.Outer;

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

    /// <summary>Undoes Remove. Does nothing if something with that name is already here.</summary>
    public void Return(FolderNode child)
    {
        if (Children.Any(c => c.Name.Equals(child.Name, StringComparison.OrdinalIgnoreCase))) return;
        Children = [.. Children, child];
        child.Parent = this;
        Grow(child.TotalBytes);
    }

    /// <inheritdoc cref="Return(FolderNode)"/>
    public void Return(BigFile file)
    {
        if (BigFiles.Any(f => f.Name.Equals(file.Name, StringComparison.OrdinalIgnoreCase))) return;
        BigFiles = [.. BigFiles, file];
        Grow(file.Bytes);
    }

    /// <summary>Takes over the contents of a newer scan of this same folder.</summary>
    public void Update(FolderNode fresh)
    {
        Children = fresh.Children;
        foreach (var child in Children) child.Parent = this;
        BigFiles = fresh.BigFiles;
        Grow(fresh.TotalBytes - TotalBytes);
    }

    /// <summary>Takes in a newer look at this one folder. The folders already known here keep their own totals.</summary>
    /// <returns>True when a folder or big file here arrived, left or changed.</returns>
    public bool Freshen(Glance glance)
    {
        var known = Children.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kept = Children.Where(c => glance.Folders.Contains(c.Name)).ToList();
        var others = glance.Fresh.Children.Where(c => !known.Contains(c.Name)).ToList();
        var added = others.Where(c => c.TotalBytes >= Snapshot.SmallestFolder).ToList();
        var total = glance.Fresh.OwnBytes + others.Sum(c => c.TotalBytes) + kept.Sum(c => c.TotalBytes);
        var isDifferent = kept.Count != Children.Length || added.Count > 0 || !BigFiles.ToHashSet().SetEquals(glance.Fresh.BigFiles);

        foreach (var child in added) child.Parent = this;
        Children = [.. kept, .. added];
        BigFiles = glance.Fresh.BigFiles;
        Grow(total - TotalBytes);
        return isDifferent;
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
