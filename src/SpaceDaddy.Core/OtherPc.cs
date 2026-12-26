using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SpaceDaddy.Core;

/// <summary>How big a drive on another PC is, and how much of it is free.</summary>
public sealed record OtherDrive(string Root, long Total, long Free);

/// <summary>
/// Drives on Linux PCs, read over SSH. It only ever looks.
/// Paths are written like network paths, so the rest of the app can treat them as any other: \\attic-pc\:data\films is /data/films on attic-pc.
/// Windows doesn't allow the colon in a shared folder's name, so these can't be mistaken for one.
/// </summary>
public static partial class OtherPc
{
    private const string Start = @"\\";
    private const char Slash = ':';
    // Linux allows this in a name, but here it would split the name in two.
    private const char Backslash = '\\';
    private const char StandIn = '\uFF3C';

    // Something a PC's start-up script prints can come before this.
    private const string Hello = "SPACE";
    private const string Done = "E";
    private const long BlockSize = 512;
    private const int ProgressEveryFiles = 50_000;
    private static readonly TimeSpan LongestLook = TimeSpan.FromSeconds(30);

    // Kept in memory, borrowed from another PC, or read-only copies of something else.
    private static readonly string[] NotDrives = ["tmpfs", "devtmpfs", "efivarfs", "overlay", "squashfs", "erofs", "iso9660", "nfs", "nfs4", "cifs", "smb3", "fuse.sshfs", "fuse.portal", "fuse.snapfuse"];

    public static bool Is(string? path) => path is not null && path.StartsWith(Start, StringComparison.Ordinal) && path.IndexOf(Backslash, Start.Length) is > 0 and var end && end + 1 < path.Length && path[end + 1] == Slash;

    /// <summary>The PC's name, as SSH knows it.</summary>
    public static string NameOf(string path) => path[Start.Length..path.IndexOf(Backslash, Start.Length)];

    /// <summary>The path as that PC would write it.</summary>
    public static string PathThere(string path)
    {
        var parts = path[(path.IndexOf(Backslash, Start.Length) + 1)..].Split(Backslash);
        var top = parts[0].Replace(Slash, '/');
        return parts.Length == 1 ? top : $"{top.TrimEnd('/')}/{string.Join('/', parts.Skip(1)).Replace(StandIn, Backslash)}";
    }

    /// <summary>Null when the name or folder can't be written this way.</summary>
    public static string? RootFor(string pc, string folder) =>
        IsName(pc) && folder.StartsWith('/') && folder.AsSpan(1).IndexOfAny(Path.GetInvalidFileNameChars().Where(c => c != '/').ToArray()) < 0 ? $"{Start}{pc}{Backslash}{folder.Replace('/', Slash)}" : null;

    /// <summary>The same root, checked. Null when it isn't one.</summary>
    public static string? Tidied(string root) => Is(root) && root.Count(c => c == Backslash) == 3 ? RootFor(NameOf(root), PathThere(root)) : null;

    /// <summary>A plain name or address, with a user in front if needed. Anything else could be taken for one of SSH's own options.</summary>
    public static bool IsName(string pc) => Name().IsMatch(pc);

    /// <summary>The drives in that PC.</summary>
    /// <exception cref="OtherPcException">It can't be reached, or doesn't answer the way it should.</exception>
    public static async Task<IReadOnlyList<OtherDrive>> DrivesAsync(string pc, CancellationToken cancel = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(LongestLook);
        try
        {
            var command = $"LC_ALL=C df -B1 --output=size,used,avail,target {string.Join(' ', NotDrives.Select(t => "-x " + t))} 2>/dev/null";
            var said = await Ssh.AskAsync(pc, command, (answer, stop) => new StreamReader(answer).ReadToEndAsync(stop), limit.Token).ConfigureAwait(false);
            var drives = ReadDrives(pc, said);
            return drives.Count > 0 ? drives : throw OtherPcException.NotLinux(pc);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw OtherPcException.NoAnswer(pc);
        }
    }

    internal static IReadOnlyList<OtherDrive> ReadDrives(string pc, string said) =>
        [.. DriveLine().Matches(said).Select(m => (Used: Number(m, 2), Free: Number(m, 3), Folder: m.Groups[4].Value.TrimEnd('\r')))
            .Where(d => d.Used + d.Free > 0 && d.Folder != "/boot" && !d.Folder.StartsWith("/boot/"))
            // Linux keeps some space for itself that nobody can use, so the size it gives is more than these two.
            .Select(d => RootFor(pc, d.Folder) is { } root ? new OtherDrive(root, d.Used + d.Free, d.Free) : null)
            .OfType<OtherDrive>().OrderBy(d => d.Root, StringComparer.Ordinal)];

    private static long Number(Match match, int group) => long.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

    /// <summary>Reads a whole drive. The other PC does the looking and sends back names and sizes.</summary>
    /// <exception cref="OtherPcException">It can't be reached, or stopped answering part-way.</exception>
    public static Task<FolderNode> ScanAsync(string root, IProgress<ScanProgress>? progress = null, CancellationToken cancel = default)
    {
        // Each line starts with how deep it is, so whole paths don't have to be sent. Files with several names say which file they are.
        const string wanted = @"-type d -printf 'D%d/%f\0' -o -type f -links +1 -printf 'H%d/%b/%i/%f\0' -o -type f -printf 'F%d/%b/%f\0'";
        var command = $@"printf '{Hello}\0'; LC_ALL=C find {Quoted(PathThere(root))} -xdev {wanted} 2>/dev/null; printf '{Done}\0'";
        return Task.Run(() => Ssh.AskAsync(NameOf(root), command, (answer, stop) => ReadListAsync(root, answer, progress, stop), cancel), cancel);
    }

    /// <summary>Runs a script the same way whichever shell that PC normally uses.</summary>
    internal static string InPlainShell(string script) => $"sh -c {Quoted(script.ReplaceLineEndings("\n"))}";

    private static string Quoted(string path) => $"'{path.Replace("'", @"'\''")}'";

    /// <summary>Turns what the other PC sends into folders.</summary>
    internal static async Task<FolderNode> ReadListAsync(string root, Stream answer, IProgress<ScanProgress>? progress, CancellationToken cancel)
    {
        var list = new ListReader(root, progress);
        var buffer = new byte[256 * 1024];
        var held = 0;
        while (true)
        {
            if (held == buffer.Length) Array.Resize(ref buffer, 2 * buffer.Length);
            var got = await answer.ReadAsync(buffer.AsMemory(held), cancel).ConfigureAwait(false);
            if (got == 0) break;
            held += got;
            var used = 0;
            while (buffer.AsSpan(used, held - used).IndexOf((byte)0) is >= 0 and var length)
            {
                list.Take(buffer.AsSpan(used, length));
                used += length + 1;
            }
            buffer.AsSpan(used, held - used).CopyTo(buffer);
            held -= used;
        }
        return list.Finish() ?? throw new OtherPcException($"{NameOf(root)} stopped answering part-way, so nothing was changed. Try again.");
    }

    private sealed class ListReader(string root, IProgress<ScanProgress>? progress)
    {
        private sealed record Open(FolderNode Folder, List<FolderNode> Children, List<BigFile> BigFiles);

        private readonly List<Open> _trail = [];
        // Files with several names, so each only counts once.
        private readonly HashSet<long> _seen = [];
        private readonly long[] _kinds = new long[Kinds.Count];
        private FolderNode? _top;
        private bool _hasStarted;
        private bool _isDone;
        private long _files;
        private long _bytes;

        public void Take(ReadOnlySpan<byte> line)
        {
            if (!_hasStarted)
            {
                _hasStarted = line.EndsWith(Encoding.ASCII.GetBytes(Hello));
                return;
            }
            if (line.SequenceEqual(Encoding.ASCII.GetBytes(Done)))
            {
                _isDone = true;
                return;
            }
            if (line.IsEmpty) return;
            var kind = line[0];
            line = line[1..];
            var depth = (int)NextNumber(ref line);
            if (kind == 'D') TakeFolder(depth, line);
            else if (kind is (byte)'F' or (byte)'H') TakeFile(depth, NextNumber(ref line) * BlockSize, kind == 'H' ? NextNumber(ref line) : null, line);
        }

        /// <summary>Null when the list was cut short.</summary>
        public FolderNode? Finish()
        {
            if (!_isDone || _top is null) return null;
            CloseTo(0);
            _top.AddUp();
            _top.Kinds = Enumerable.Range(0, Kinds.Count).ToDictionary(Kinds.NameOf, kind => _kinds[kind]);
            return _top;
        }

        private void TakeFolder(int depth, ReadOnlySpan<byte> name)
        {
            CloseTo(depth);
            // Its parent is always listed first, unless the list makes no sense.
            if (depth != _trail.Count) return;
            var parent = depth == 0 ? null : _trail[^1];
            var folder = new FolderNode(parent is null ? root : NameFrom(name), parent?.Folder);
            parent?.Children.Add(folder);
            _top ??= folder;
            _trail.Add(new(folder, [], []));
        }

        private void TakeFile(int depth, long bytes, long? id, ReadOnlySpan<byte> name)
        {
            CloseTo(depth);
            if (depth == 0 || depth != _trail.Count) return;
            if (id is { } one && !_seen.Add(one)) bytes = 0;
            var home = _trail[^1];
            home.Folder.OwnBytes += bytes;
            home.Folder.FileCount++;
            if (bytes >= BigFile.Smallest) home.BigFiles.Add(new(NameFrom(name), bytes));
            if (bytes > 0) _kinds[KindOf(name)] += bytes;
            _files++;
            _bytes += bytes;
            if (_files % ProgressEveryFiles == 0) progress?.Report(new(_files, _bytes));
        }

        // Folders come before what's in them, so anything this deep or deeper is finished.
        private void CloseTo(int depth)
        {
            while (_trail.Count > depth)
            {
                var (folder, children, bigFiles) = _trail[^1];
                folder.Children = [.. children];
                folder.BigFiles = [.. bigFiles];
                _trail.RemoveAt(_trail.Count - 1);
            }
        }

        private long NextNumber(ref ReadOnlySpan<byte> line)
        {
            var end = line.IndexOf((byte)'/');
            if (end < 0 || !long.TryParse(line[..end], NumberStyles.None, CultureInfo.InvariantCulture, out var number)) throw new OtherPcException($"{NameOf(root)} sent something that makes no sense, so nothing was changed.");
            line = line[(end + 1)..];
            return number;
        }

        private static string NameFrom(ReadOnlySpan<byte> name) => Encoding.UTF8.GetString(name).Replace(Backslash, StandIn);

        // Without making a string for each of the millions of files there can be.
        private static int KindOf(ReadOnlySpan<byte> name)
        {
            var letters = ArrayPool<char>.Shared.Rent(name.Length);
            try
            {
                return Kinds.IndexOf(letters.AsSpan(0, Encoding.UTF8.GetChars(name, letters)));
            }
            finally
            {
                ArrayPool<char>.Shared.Return(letters);
            }
        }
    }

    [GeneratedRegex(@"\A(?:[A-Za-z0-9_][A-Za-z0-9._-]*@)?[A-Za-z0-9][A-Za-z0-9._-]*\z")]
    private static partial Regex Name();

    [GeneratedRegex(@"^ *(\d+) +(\d+) +(\d+) (/.*)$", RegexOptions.Multiline)]
    private static partial Regex DriveLine();
}
