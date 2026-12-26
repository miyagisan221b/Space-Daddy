using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>Live updates: hears what changes on the drive you're looking at, and looks at just those folders again.</summary>
public partial class MapView
{
    // A folder that never stops changing gets a rest this many times longer than it takes to read.
    private const int RestAfterReading = 20;
    private const double WorthMovingStars = 2;
    private static readonly TimeSpan ShortestRest = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RestWhenUnreadable = TimeSpan.FromMinutes(5);

    private readonly DispatcherTimer _pulse = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, TimeSpan> _resting = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private LiveDrive? _live;
    private DateTimeOffset _liveSince;
    private Dictionary<string, long> _drawn = [];
    private bool _isCatchingUp;
    private bool _isHovering;

    /// <summary>So much changed at once that some of it was missed.</summary>
    public event Action<string>? FellBehind;

    /// <summary>Off for made-up drives, which the real disk would disagree with.</summary>
    public bool IsLive { get; set; } = true;

    private bool IsBusy => Mouse.LeftButton == MouseButtonState.Pressed || Resources["Actions"] is ContextMenu { IsOpen: true };

    private string Freshness(Snapshot check)
    {
        var when = $"Checked {Words.When(check.TakenAt)}.";
        return _live is null ? when : check.TakenAt >= _liveSince ? $"Live. {when}" : $"{when} Live since {Words.Time(_liveSince)}.";
    }

    private void WatchHere()
    {
        if (!IsLive || Root is not { } root || root.Equals(_live?.Root, StringComparison.OrdinalIgnoreCase)) return;
        StopWatching();
        // Other PCs don't say what changes.
        if (OtherPc.Is(root)) return;
        _live = LiveDrive.Watch(root, PresentationSource.FromVisual(this) as HwndSource);
        if (_live is null) return;
        _liveSince = DateTimeOffset.Now;
        _live.LetGo += StopWatching;
        _pulse.Start();
    }

    private void StopWatching()
    {
        _pulse.Stop();
        _live?.Dispose();
        _live = null;
        _resting.Clear();
        if (!_isHovering) Describe(_picked);
    }

    internal async Task CatchUpAsync()
    {
        if (_isCatchingUp || _live is not { } live || IsBusy || IsBeingRead(live.Root) || !_drives.TryGetValue(live.Root, out var drive)) return;
        if (live.IsGone)
        {
            StopWatching();
            return;
        }
        // Deleting a lot of files can cause this too, but then the app already knows what went.
        if (live.HasMissedSome() && _leaving.Count == 0) FellBehind?.Invoke(live.Root);

        _isCatchingUp = true;
        try
        {
            var hasChanged = false;
            var waiting = new Queue<FolderNode>(live.Take().Select(drive.Tree.Nearest).Distinct());
            while (waiting.TryDequeue(out var node))
            {
                var path = node.Path;
                if (_resting.TryGetValue(path, out var until) && _clock.Elapsed < until || IsLosing(path))
                {
                    live.PutBack(path);
                    continue;
                }
                var known = node.Children.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var began = _clock.Elapsed;
                var glance = await Task.Run(() => Scanner.LookAt(path, known));
                var took = _clock.Elapsed - began;
                _resting[path] = _clock.Elapsed + (glance is null ? RestWhenUnreadable : took * RestAfterReading > ShortestRest ? took * RestAfterReading : ShortestRest);
                // You may have moved to another drive, or a full read may have replaced this one.
                if (_live != live) return;
                if (!_drives.TryGetValue(live.Root, out var now) || now.Tree != drive.Tree || IsBeingRead(live.Root))
                {
                    foreach (var later in waiting.Prepend(node)) live.PutBack(later.Path);
                    return;
                }
                if (glance is null || drive.Tree.Nearest(path) != node) continue;
                var before = node.TotalBytes;
                hasChanged |= node.Freshen(glance) || node.TotalBytes != before;
            }
            if (hasChanged) ShowLive(drive);
        }
        finally
        {
            _isCatchingUp = false;
        }
    }

    private void ShowLive(Drive drive)
    {
        if (_here is null || Root is null || !Root.Equals(drive.Check.Drive, StringComparison.OrdinalIgnoreCase)) return;
        if (_isOut)
        {
            ShowChips();
            return;
        }
        // What grew and Kinds come from full reads, so they wait for the next one.
        if (IsSearch || !(GrewList.IsChecked == true || IsKinds))
        {
            _syncing = true;
            FolderRow.Sync(_rows, [.. RowsFor(drive).Rows]);
            _syncing = false;
        }
        ShowChips();

        var here = drive.Tree.Nearest(_here.Path).Outer;
        if (here != _here)
        {
            ShowAgain(Root, _here.Path);
            return;
        }
        if (_picked?.Path is { } path)
        {
            _picked = Find(drive, here, path);
            if (_picked is null) Pick(null);
        }
        if (!_isHovering) Describe(_picked);
        if (!HasMoved(_drawn, Shape(here))) return;
        Chart.Forget();
        Galaxy.Forget();
        _drawn = Shape(here);
    }

    private static Dictionary<string, long> Shape(FolderNode here)
    {
        var shape = here.Children.Select(c => (c.Name, c.TotalBytes)).Concat(here.BigFiles.Select(f => (f.Name, TotalBytes: f.Bytes))).DistinctBy(t => t.Name).ToDictionary(t => t.Name, t => t.TotalBytes);
        shape[""] = here.TotalBytes;
        return shape;
    }

    /// <summary>Whether the picture is different enough to draw again. Small changes would only make it fidget.</summary>
    internal static bool HasMoved(Dictionary<string, long> drawn, Dictionary<string, long> now)
    {
        var enough = Math.Max(drawn.GetValueOrDefault(""), now.GetValueOrDefault("")) * WorthMovingStars / 100;
        return drawn.Keys.Union(now.Keys).Any(name => Math.Abs(drawn.GetValueOrDefault(name) - now.GetValueOrDefault(name)) > enough);
    }
}
