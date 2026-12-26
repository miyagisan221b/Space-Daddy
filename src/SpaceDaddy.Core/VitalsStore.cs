using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SpaceDaddy.Core;

/// <summary>How long to keep history for, in days. Forever is 0.</summary>
public sealed record KeepVitals(int MinuteDays = KeepVitals.UsualMinuteDays, int HourDays = KeepVitals.UsualHourDays)
{
    public const int Forever = 0;
    public const int UsualMinuteDays = 30;
    public const int UsualHourDays = 365;
}

/// <summary>
/// Keeps each PC's history as CSV files: a file of minutes for each day, and a file of hours for each month.
/// Both the app and its background recorder write here, so they take turns.
/// </summary>
/// <param name="folder">Can be a folder that's sometimes missing, like one on a USB drive. Then writing throws an IOException.</param>
public sealed class VitalsStore(string folder)
{
    internal const string Header = "time_utc,cpu_average,cpu_peak,gpu_average,gpu_peak,memory_average,memory_peak,memory_total_mb";
    internal const string TimeFormat = "yyyy-MM-dd HH:mm";
    // A PC's name can't have a space in it, so no other PC can end up in this folder.
    private const string ThisPc = "This PC";
    private const string Ending = ".csv";
    private const long MB = 1024 * 1024;
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(10);
    private static readonly Kind Minutes = new("minutes", "yyyy-MM-dd", d => d.AddDays(1));
    private static readonly Kind Hours = new("hours", "yyyy-MM", d => d.AddMonths(1));

    private sealed record Kind(string Folder, string NameFormat, Func<DateTime, DateTime> EndOf);

    private sealed record Piece(string File, DateTime Start, DateTime End);

    public string Folder => folder;

    /// <summary>Adds minutes, in any order. One that's already there is replaced.</summary>
    /// <param name="pc">Empty for this PC.</param>
    /// <exception cref="IOException">The folder can't be written to.</exception>
    public void Add(string pc, IReadOnlyCollection<Stretch> minutes)
    {
        if (minutes.Count == 0) return;
        using var turn = TakeTurn();
        var first = minutes.Min(m => m.Start);
        // The app may have closed before it could add up the last hour it saw.
        var before = Pieces(pc, Minutes).LastOrDefault(p => p.Start <= first) is { } piece ? ReadFile(piece.File).LastOrDefault(m => m.Start < first) : null;
        Write(pc, Minutes, minutes);

        var newest = Pieces(pc, Minutes).Select(p => ReadFile(p.File).LastOrDefault()).OfType<Stretch>().Last().Start;
        var over = minutes.Select(m => m.Start).Concat(before is null ? [] : [before.Start]).Select(Stretch.HourOf).Distinct().Where(h => h < Stretch.HourOf(newest)).ToHashSet();
        Write(pc, Hours, HoursFrom(ReadPieces(pc, Minutes, over).Where(m => over.Contains(Stretch.HourOf(m.Start)))));
    }

    /// <summary>The minutes from one time up to another, oldest first. Missing ones are left out.</summary>
    public IReadOnlyList<Stretch> ReadMinutes(string pc, DateTime from, DateTime to) => Between(pc, Minutes, from, to);

    /// <summary>The hours from one time up to another, oldest first. The latest one may still be going.</summary>
    public IReadOnlyList<Stretch> ReadHours(string pc, DateTime from, DateTime to)
    {
        from = Stretch.HourOf(from);
        var hours = Between(pc, Hours, from, to);
        // The hour that isn't over yet only exists as minutes.
        var since = hours.Count > 0 ? hours[^1].Start.AddHours(1) : from;
        return [.. hours, .. HoursFrom(Between(pc, Minutes, since, to))];
    }

    /// <summary>When this PC's history ends. Null when it has none.</summary>
    public DateTime? Newest(string pc) => Pieces(pc, Minutes).Reverse().Select(p => ReadFile(p.File).LastOrDefault()).OfType<Stretch>().FirstOrDefault()?.Start;

    /// <summary>How much space all of it takes.</summary>
    public long TotalBytes() => AllPieces().Sum(p => new FileInfo(p.File).Length);

    /// <summary>The PCs that have history here. This one is empty.</summary>
    public IReadOnlyList<string> Pcs()
    {
        try
        {
            return Directory.Exists(folder) ? [.. Directory.GetDirectories(folder).Select(d => Path.GetFileName(d)).Where(n => n == ThisPc || OtherPc.IsName(n)).Select(n => n == ThisPc ? "" : n)
                .Where(pc => Pieces(pc, Minutes).Any() || Pieces(pc, Hours).Any())] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Unplugged while we were looking.
            return [];
        }
    }

    /// <summary>How many days of minutes and months of hours are too old to keep.</summary>
    public (int Days, int Months) TooOld(KeepVitals keep, DateTime now) => (TooOld(Minutes, keep.MinuteDays, now).Select(p => p.Start).Distinct().Count(), TooOld(Hours, keep.HourDays, now).Select(p => p.Start).Distinct().Count());

    /// <summary>Removes what's too old. Only ever touches files it made itself.</summary>
    public void Tidy(KeepVitals keep, DateTime now)
    {
        using var turn = TakeTurn();
        foreach (var piece in TooOld(Minutes, keep.MinuteDays, now).Concat(TooOld(Hours, keep.HourDays, now)).ToList()) File.Delete(piece.File);
    }

    /// <summary>Adds all of this to another store, then removes it from here.</summary>
    /// <exception cref="IOException">Something couldn't be written. Whatever hasn't been moved is still here.</exception>
    public void MoveTo(VitalsStore other)
    {
        if (Path.GetFullPath(folder).TrimEnd('\\').Equals(Path.GetFullPath(other.Folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
        foreach (var pc in Pcs())
        {
            using var turn = TakeTurn();
            using var otherTurn = other.TakeTurn();
            foreach (var kind in new[] { Minutes, Hours })
            {
                foreach (var piece in Pieces(pc, kind).ToList())
                {
                    other.Write(pc, kind, ReadFile(piece.File));
                    File.Delete(piece.File);
                }
                RemoveIfEmpty(FolderFor(pc, kind));
            }
            RemoveIfEmpty(Path.Combine(folder, NameFor(pc)));
        }
    }

    private static void RemoveIfEmpty(string path)
    {
        if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
    }

    private static IEnumerable<Stretch> HoursFrom(IEnumerable<Stretch> minutes) => minutes.GroupBy(m => Stretch.HourOf(m.Start)).Select(h => Stretch.Of(h.Key, h.ToList()));

    private IEnumerable<Piece> TooOld(Kind kind, int days, DateTime now) => days == KeepVitals.Forever ? [] : Pcs().SelectMany(pc => Pieces(pc, kind)).Where(p => p.End <= now.AddDays(-days));

    private IEnumerable<Piece> AllPieces() => Pcs().SelectMany(pc => Pieces(pc, Minutes).Concat(Pieces(pc, Hours)));

    private IReadOnlyList<Stretch> Between(string pc, Kind kind, DateTime from, DateTime to) =>
        [.. Pieces(pc, kind).Where(p => p.End > from && p.Start < to).SelectMany(p => ReadFile(p.File)).Where(s => s.Start >= from && s.Start < to)];

    private IEnumerable<Stretch> ReadPieces(string pc, Kind kind, IReadOnlyCollection<DateTime> times) => Pieces(pc, kind).Where(p => times.Any(t => t >= p.Start && t < p.End)).SelectMany(p => ReadFile(p.File));

    private void Write(string pc, Kind kind, IEnumerable<Stretch> stretches)
    {
        foreach (var part in stretches.GroupBy(s => s.Start.ToString(kind.NameFormat, CultureInfo.InvariantCulture)))
        {
            var file = Path.Combine(Directory.CreateDirectory(FolderFor(pc, kind)).FullName, part.Key + Ending);
            var fresh = part.GroupBy(s => s.Start).Select(s => s.Last()).OrderBy(s => s.Start).ToList();
            var there = File.Exists(file) ? ReadFile(file) : [];
            if (there.Count > 0 && fresh[0].Start > there[^1].Start && EndsCleanly(file))
            {
                File.AppendAllLines(file, fresh.Select(Line));
                continue;
            }
            // In two steps, so running out of space halfway can't lose what was there.
            var half = file + ".new";
            try
            {
                File.WriteAllLines(half, [Header, .. there.ExceptBy(fresh.Select(s => s.Start), s => s.Start).Concat(fresh).OrderBy(s => s.Start).Select(Line)]);
                File.Move(half, file, true);
            }
            finally
            {
                File.Delete(half);
            }
        }
    }

    // A power cut can leave half a line at the end.
    private static bool EndsCleanly(string file)
    {
        using var stream = File.OpenRead(file);
        stream.Seek(-1, SeekOrigin.End);
        return stream.ReadByte() == '\n';
    }

    internal static string Line(Stretch s) => string.Create(CultureInfo.InvariantCulture, $"{s.Start.ToString(TimeFormat, CultureInfo.InvariantCulture)},{Pair(s.Cpu)},{Pair(s.Gpu)},{Pair(s.Memory)},{s.MemoryTotal / MB}");

    private static string Pair(Level? level) => level is { } l ? string.Create(CultureInfo.InvariantCulture, $"{l.Average:0.#},{l.Peak:0.#}") : ",";

    /// <summary>Null when the line doesn't make sense, like the first one, or one cut short.</summary>
    internal static Stretch? Read(string line)
    {
        var parts = line.TrimEnd('\r').Split(',');
        if (parts.Length != 8 || !DateTime.TryParseExact(parts[0], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var start)) return null;
        return new(start, LevelAt(1), LevelAt(3), LevelAt(5), Number(7) is { } mb ? (long)mb * MB : null);

        Level? LevelAt(int at) => Number(at) is { } average && Number(at + 1) is { } peak ? new(Math.Clamp(average, 0, 100), Math.Clamp(peak, 0, 100)) : null;
        double? Number(int at) => double.TryParse(parts[at], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private static List<Stretch> ReadFile(string file)
    {
        try
        {
            // The recorder may be adding a line at this very moment.
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return [.. reader.ReadToEnd().Split('\n').Select(Read).OfType<Stretch>()];
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            // Tidied away since the folder was listed.
            return [];
        }
    }

    private IEnumerable<Piece> Pieces(string pc, Kind kind)
    {
        var home = FolderFor(pc, kind);
        if (!Directory.Exists(home)) return [];
        return Directory.GetFiles(home, "*" + Ending).Select(f => DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), kind.NameFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var start) && IsOurs(f)
            ? new Piece(f, start, kind.EndOf(start)) : null).OfType<Piece>().OrderBy(p => p.Start);
    }

    // The folder can be anywhere, so a file with the right name could still be somebody else's.
    private static bool IsOurs(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadLine() == Header;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string FolderFor(string pc, Kind kind) => Path.Combine(folder, NameFor(pc), kind.Folder);

    // Windows drops a dot at the end of a name.
    private static string NameFor(string pc) => pc.Length == 0 ? ThisPc : pc.ToLowerInvariant().TrimEnd('.');

    private Turn TakeTurn()
    {
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(folder).TrimEnd('\\').ToUpperInvariant())));
        return new($@"Local\SpaceDaddy history {name}");
    }

    private sealed class Turn : IDisposable
    {
        private readonly Mutex _mutex;

        public Turn(string name)
        {
            _mutex = new(false, name);
            try
            {
                if (_mutex.WaitOne(LongestWait)) return;
            }
            catch (AbandonedMutexException)
            {
                // The other one was closed part-way. The turn is ours, and half a file is dealt with when it's read.
                return;
            }
            _mutex.Dispose();
            throw new IOException("The history is busy. Try again in a moment.");
        }

        public void Dispose()
        {
            _mutex.ReleaseMutex();
            _mutex.Dispose();
        }
    }
}
