namespace DiscoDaddy.Core;

public sealed class FolderNode(string name, FolderNode? parent)
{
    public string Name { get; } = name;
    public FolderNode? Parent { get; } = parent;
    public FolderNode[] Children { get; internal set; } = [];
    public long OwnBytes { get; internal set; }
    public long TotalBytes { get; internal set; }
    public long FileCount { get; internal set; }
    public bool Unreadable { get; internal set; }

    public string Path => Parent is null ? Name : System.IO.Path.Join(Parent.Path, Name);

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
