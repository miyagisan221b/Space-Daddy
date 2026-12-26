using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>
/// As far out as you can go: every drive is a galaxy of its own. A bigger one is a bigger drive, and it's lit from the middle out as far as it's full.
/// With drives on several PCs there are two steps: all the PCs, each with a ring round its drives, and then the drives of just one.
/// Nothing moves unless you do. The list beside it does the same job for keyboards and screen readers.
/// </summary>
public sealed class CosmosView : FrameworkElement
{
    private const double EnterAt = 1.7;
    private const double EnterPcAt = 1.3;
    private const double FurthestOut = 0.8;
    private const double Near = 5;
    private const double TripSeconds = 0.7;
    private const double Tilt = 0.58;
    private const double TitleRoom = 54;
    private const double SmallestShare = 0.42;
    // Drives differ in size far more than would fit on a screen, so this brings them closer together.
    private const double Evening = 0.28;
    private const int Dots = 150;
    // Room between a ring and the drives in it, and above it for the top half of its name plate.
    private const double RingRoom = 16;
    private const double PlateRoom = 28;
    // The plate's lower half hangs inside the ring, so what's in there sits a little low.
    private const double UnderPlate = 9;
    // Any smaller and the names would take up more room than the drives, so they wait until you're in that PC.
    private const double SmallestNamed = 48;
    private static readonly double[] Leans = [-16, 12, -8, 20, -24, 6];

    private sealed record Galaxy(Spot Spot, double X, double Y, double R, double Lean, (double X, double Y, double Size)[] Dots);
    private sealed record Ring(string Pc, string Note, bool IsAway, double X, double Y, double R);
    private sealed record Trip(Slide Slide, double Start, bool IsLeaving);

    /// <summary>Going between all the PCs and one of them. Its drives slide to their new places while everything else makes way.</summary>
    private sealed record Shift(string Pc, Galaxy[] Around, Ring[] Rings, Galaxy[] Inside, double Start, bool IsInward);

    private readonly Lettering _lettering;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<(Spot Spot, Rect Place)> _names = [];
    private readonly List<(string Pc, Rect Place)> _plates = [];

    private Thickness _covered;
    private Size _room;
    private IReadOnlyList<(Spot Spot, long Total)> _drives = [];
    private Galaxy[] _galaxies = [];
    private Ring[] _rings = [];
    private bool _isNamed = true;
    private string? _pc;
    private Camera _camera = Camera.Home;
    private Trip? _trip;
    private Shift? _shift;
    private (Vector Anchor, double Scale)? _glide;
    private double _lastTick;
    private bool _ticking;
    private Point? _grabbed;
    private bool _dragged;
    private string? _hover;
    private string? _hoverPc;
    private string? _picked;

    public CosmosView()
    {
        _lettering = new(this);
        ClipToBounds = true;
        IsVisibleChanged += (_, _) =>
        {
            Settle();
            Refit();
        };
        Unloaded += (_, _) => Settle();
    }

    public event Action<Spot?>? Picked;
    public event Action<Spot>? Opened;
    public event Action<Spot?>? Hovered;

    /// <summary>Someone wants to see just this PC.</summary>
    public event Action<string>? PcOpened;

    /// <summary>You zoomed out past the PC you were in.</summary>
    public event Action? LeftPc;

    /// <summary>How hard you're flying: positive in, negative out, 0 at rest.</summary>
    public event Action<double>? Rushing;

    /// <summary>How much of each edge has panels over it.</summary>
    public Thickness Covered
    {
        get => _covered;
        set
        {
            if (value == _covered) return;
            _covered = value;
            Refit();
        }
    }

    /// <summary>Flying into a drive. It hides itself when it gets there.</summary>
    public bool IsLeaving => _trip is { IsLeaving: true };

    private Point Middle => new((_covered.Left + ActualWidth - _covered.Right) / 2, (_covered.Top + ActualHeight - _covered.Bottom) / 2);

    private bool CanAnimate => IsVisible && SystemParameters.ClientAreaAnimation;

    /// <param name="drives">Each drive, and how much it holds altogether.</param>
    public void Show(IReadOnlyList<(Spot Spot, long Total)> drives)
    {
        // Only the numbers change most of the time, and then nothing should move.
        var isSame = drives.Select(d => (d.Spot.Path, d.Total)).SequenceEqual(_drives.Select(d => (d.Spot.Path, d.Total)));
        _drives = drives;
        if (!isSame) Arrange();
        else
        {
            _galaxies = [.. _galaxies.Select(g => g with { Spot = drives.First(d => d.Spot.Path == g.Spot.Path).Spot })];
            _rings = [.. _rings.Select(r => RingFor(r.Pc, r.X, r.Y, r.R))];
        }
        InvalidateVisual();
    }

    public void Pick(string? path)
    {
        _picked = path;
        InvalidateVisual();
    }

    /// <summary>Shows just this PC's drives, or every PC when it's null.</summary>
    public void GoTo(string? pc)
    {
        Settle();
        if (pc == _pc) return;
        var (oldPc, oldGalaxies, oldRings) = (_pc, Seen(_galaxies), Seen(_rings));
        _pc = pc;
        _camera = Camera.Home;
        Arrange();
        // From one PC straight to another there's nothing to slide along.
        if (CanAnimate && (pc is null || oldPc is null))
        {
            _shift = pc is null ? new(oldPc!, _galaxies, _rings, oldGalaxies, _clock.Elapsed.TotalSeconds, false)
                : new(pc, oldGalaxies, oldRings, _galaxies, _clock.Elapsed.TotalSeconds, true);
            Hover(null, null);
            Tick(true);
        }
        InvalidateVisual();
    }

    // Where they are on the screen now, so a trip starts from what you see even after zooming or dragging.
    private Galaxy[] Seen(Galaxy[] galaxies) => [.. galaxies.Select(g => g with { X = _camera.Shift.X + g.X * _camera.Scale, Y = _camera.Shift.Y + g.Y * _camera.Scale, R = g.R * _camera.Scale })];

    private Ring[] Seen(Ring[] rings) => [.. rings.Select(r => r with { X = _camera.Shift.X + r.X * _camera.Scale, Y = _camera.Shift.Y + r.Y * _camera.Scale, R = r.R * _camera.Scale })];

    /// <summary>Pulls back from this drive until all of its PC's drives are in view, or every PC when that's null.</summary>
    public void ComeFrom(string? root, string? pc = null)
    {
        Settle();
        if (pc != _pc)
        {
            _pc = pc;
            Arrange();
        }
        Visibility = Visibility.Visible;
        UpdateLayout();
        Refit();
        _camera = Camera.Home;
        if (Find(root) is { } galaxy) Fly(new(new(galaxy.X, galaxy.Y), new(), new(galaxy.X, galaxy.Y), Near, 1), false);
        InvalidateVisual();
    }

    /// <summary>Flies into this drive, then hides.</summary>
    public void GoInto(string? root)
    {
        Settle();
        if (CanAnimate && Find(root) is { } galaxy) Fly(new(new(galaxy.X, galaxy.Y), _camera.Shift + new Vector(galaxy.X, galaxy.Y) * _camera.Scale, new(), _camera.Scale, Near), true);
        else Visibility = Visibility.Collapsed;
    }

    private Galaxy? Find(string? root) => _galaxies.FirstOrDefault(g => g.Spot.Path is { } path && path.Equals(root, StringComparison.OrdinalIgnoreCase));

    // ---- Layout ----

    private void Arrange()
    {
        (_rings, _isNamed) = ([], true);
        var pcs = _drives.GroupBy(d => Pc.Of(d.Spot.Path)).ToList();
        if (_pc is null && pcs.Count > 1 && Surround(pcs, true) is { } named) (_galaxies, _rings) = named;
        else if (_pc is null && pcs.Count > 1 && Surround(pcs, false) is { } bare) (_galaxies, _rings, _isNamed) = (bare.Galaxies, bare.Rings, false);
        else _galaxies = Scatter(_pc is null ? _drives : [.. _drives.Where(d => Pc.Of(d.Spot.Path) == _pc)], _room);
    }

    private static List<(Spot Spot, double Weight, double Lean)> Sized(IReadOnlyList<(Spot Spot, long Total)> drives)
    {
        double most = Math.Max(1, drives.Max(d => d.Total));
        return [.. drives.Select(d => (d.Spot, Weight: Math.Max(SmallestShare, Math.Pow(d.Total / most, Evening)), Lean: LeanOf(d.Spot))).OrderByDescending(d => d.Weight)];
    }

    /// <summary>Puts a ring round each PC's drives. Every drive is to the same scale, whichever PC it's in.</summary>
    /// <param name="named">Whether to leave room for the drives' names.</param>
    /// <returns>Null when it won't fit.</returns>
    private (Galaxy[] Galaxies, Ring[] Rings)? Surround(IReadOnlyList<IGrouping<string, (Spot Spot, long Total)>> pcs, bool named)
    {
        var height = _room.Height - PlateRoom;
        if (_room.Width < 1 || height < 1) return null;
        var sized = Sized(_drives).ToLookup(d => Pc.Of(d.Spot.Path));
        var plates = pcs.Select(p => PlateOf(RingFor(p.Key, 0, 0, 0)).Size.Width / 2 + 8).ToList();
        // The room under a galaxy for its name.
        var under = named ? TitleRoom : 6;
        var shapes = pcs.Select(p => sized[p.Key].Select(d => (Least: named ? NameWidth(d.Spot) : 0, Wide: 2 * d.Weight * Wide(d.Lean), High: 2 * d.Weight * High(d.Lean))).ToArray()).ToArray();
        (double Unit, (Box[] Boxes, double Reach)[] Huddles, Disc[] Discs)? best = null;
        var (low, high) = (0.0, 0.46 * Math.Min(_room.Width, _room.Height / 0.75));
        for (var attempt = 0; attempt < 9; attempt++)
        {
            var unit = (low + high) / 2;
            // Side by side, so it keeps up while the window is being resized.
            var huddles = shapes.AsParallel().AsOrdered().Select(s => RingLayout.Huddle([.. s.Select(d => (Math.Max(d.Least, unit * d.Wide), unit * d.High + under))])).ToArray();
            if (RingLayout.Spread([.. huddles.Select((h, i) => Math.Max(plates[i], h.Reach + RingRoom + UnderPlate) + RingRoom)], _room.Width, height) is { } discs) (best, low) = ((unit, huddles, discs), unit);
            else high = unit;
        }
        if (best is not { } found || named && found.Unit < SmallestNamed) return null;

        var rings = pcs.Select((p, i) => RingFor(p.Key, found.Discs[i].X, found.Discs[i].Y + PlateRoom / 2, found.Discs[i].R - RingRoom)).ToArray();
        var galaxies = pcs.SelectMany((p, i) => sized[p.Key].Zip(found.Huddles[i].Boxes, (d, b) =>
            new Galaxy(d.Spot, rings[i].X + b.X, rings[i].Y + UnderPlate + b.Y - under / 2, found.Unit * d.Weight, d.Lean, DotsOf(d.Spot))));
        return ([.. galaxies], rings);
    }

    private double NameWidth(Spot spot) => Math.Max(_lettering.Of(spot.Name, 18, true, 1, spot.Hue).Width, _lettering.Of(spot.Where, 13, false).Width);

    private Ring RingFor(string pc, double x, double y, double r)
    {
        var drives = _drives.Where(d => Pc.Of(d.Spot.Path) == pc).ToList();
        var isAway = drives.TrueForAll(d => d.Spot.IsAway);
        return new(pc, isAway ? "Not answering" : pc == Pc.This ? Pc.Count(drives.Count) : $"{Pc.Count(drives.Count)}, look only", isAway, x, y, r);
    }

    private static Galaxy[] Scatter(IReadOnlyList<(Spot Spot, long Total)> drives, Size room)
    {
        if (drives.Count == 0 || room.Width < 1 || room.Height < 1) return [];
        var sized = Sized(drives);
        var unit = 0.46 * Math.Min(room.Width, room.Height / 0.75);

        // Start generous and tighten until they all fit, trying a different turn each time.
        Box[]? boxes = null;
        for (var attempt = 0; boxes is null && attempt < 40; attempt++)
        {
            if (attempt > 0) unit *= 0.95;
            boxes = ChartLayout.Spread([.. sized.Select(d => (2 * unit * d.Weight * Wide(d.Lean), 2 * unit * d.Weight * High(d.Lean) + TitleRoom))], room.Width, room.Height, 0.6 + attempt);
        }
        // Too small a window for names at all: a plain row still shows what's there.
        boxes ??= [.. sized.Select((_, i) => new Box(room.Width * ((i + 0.5) / sized.Count - 0.5), 0, 1, 1))];
        // The box also holds the name along its bottom.
        return [.. sized.Zip(boxes, (d, b) => new Galaxy(d.Spot, b.X, b.Y - TitleRoom / 2, unit * d.Weight, d.Lean, DotsOf(d.Spot)))];
    }

    // Letters for this PC's drives. The rest go by their whole name, or every one of them would look the same.
    private static int Seed(Spot spot) => spot.Path is not { Length: > 0 } path ? 0 : OtherPc.Is(path) ? path.Aggregate(7, (sum, c) => (31 * sum + char.ToLowerInvariant(c)) % 100_003) : char.ToUpperInvariant(path[0]);

    // The same drive always leans the same way, so you come to know it by sight.
    private static double LeanOf(Spot spot) => Leans[Seed(spot) % Leans.Length];

    private static double Wide(double lean) => Math.Sqrt(Math.Pow(Math.Cos(lean * Math.PI / 180), 2) + Math.Pow(Tilt * Math.Sin(lean * Math.PI / 180), 2));

    private static double High(double lean) => Math.Sqrt(Math.Pow(Math.Sin(lean * Math.PI / 180), 2) + Math.Pow(Tilt * Math.Cos(lean * Math.PI / 180), 2));

    // Stars scattered along the same two arms that the gas follows.
    private static (double X, double Y, double Size)[] DotsOf(Spot spot)
    {
        var random = new Random(Seed(spot));
        return [.. Enumerable.Range(0, Dots).Select(i =>
        {
            var reach = 0.1 + 0.88 * Math.Sqrt(random.NextDouble());
            var angle = Nebula.ArmAt(reach) + i % 2 * Math.PI + 0.9 * (random.NextDouble() + random.NextDouble() - 1);
            return (reach * Math.Cos(angle), reach * Math.Sin(angle), 0.5 + 1.1 * Math.Pow(random.NextDouble(), 3));
        })];
    }

    // ---- Moving ----

    private void Fly(Slide slide, bool isLeaving)
    {
        if (!CanAnimate) return;
        _trip = new(slide, _clock.Elapsed.TotalSeconds, isLeaving);
        Hover(null, null);
        Tick(true);
    }

    private void Tick(bool on)
    {
        if (on == _ticking) return;
        _ticking = on;
        _lastTick = _clock.Elapsed.TotalSeconds;
        if (on) CompositionTarget.Rendering += OnFrame;
        else
        {
            CompositionTarget.Rendering -= OnFrame;
            Rushing?.Invoke(0);
        }
    }

    // Hidden or closing: finish the trip at once so nothing keeps running.
    private void Settle()
    {
        var wasLeaving = IsLeaving;
        _trip = null;
        _shift = null;
        _glide = null;
        Tick(false);
        if (wasLeaving) Visibility = Visibility.Collapsed;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var passed = now - _lastTick;
        _lastTick = now;
        if (_trip is { } trip)
        {
            var u = (now - trip.Start) / TripSeconds;
            Rushing?.Invoke((trip.IsLeaving ? 1 : -1) * Math.Sin(Math.PI * Math.Min(1, u)));
            if (u >= 1) Settle();
        }
        else if (_shift is { } shift)
        {
            var u = (now - shift.Start) / TripSeconds;
            Rushing?.Invoke((shift.IsInward ? 1 : -1) * Math.Sin(Math.PI * Math.Min(1, u)));
            if (u >= 1) Settle();
        }
        else if (_glide is { } glide)
        {
            var scale = _camera.Scale * Math.Pow(glide.Scale / _camera.Scale, 1 - Math.Exp(-14 * passed));
            if (Math.Abs(Math.Log(glide.Scale / scale)) < 0.004) (scale, _glide) = (glide.Scale, null);
            _camera = _camera.ZoomedAround(glide.Anchor, scale);
        }
        else Tick(false);
        InvalidateVisual();
    }

    /// <summary>Zooms towards the pointer. Far enough in takes you into the PC or drive under it. Far enough out of one PC shows them all, and that's as far as it goes.</summary>
    public void Zoom(Point at, int delta)
    {
        if (_trip is not null || _shift is not null || _galaxies.Length == 0) return;
        var anchor = at - Middle;
        var scale = (_glide?.Scale ?? _camera.Scale) * Math.Pow(1.25, delta / 120.0);
        if (delta > 0 && scale > EnterPcAt && PcAt(at) is { } pc)
        {
            PcOpened?.Invoke(pc);
            return;
        }
        if (delta < 0 && scale < FurthestOut && _pc is not null)
        {
            LeftPc?.Invoke();
            return;
        }
        if (delta > 0 && scale > EnterAt && At(at) is { } spot)
        {
            Opened?.Invoke(spot);
            return;
        }
        scale = Math.Clamp(scale, FurthestOut, 2 * EnterAt);
        if (CanAnimate)
        {
            _glide = (anchor, scale);
            Tick(true);
        }
        else _camera = _camera.ZoomedAround(anchor, scale);
        InvalidateVisual();
    }

    // ---- Mouse ----

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _grabbed = e.GetPosition(this);
        _dragged = false;
        CaptureMouse();
        Press(_grabbed.Value, e.ClickCount);
        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) => Press(e.GetPosition(this), 1);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        if (_grabbed is { } start && e.LeftButton == MouseButtonState.Pressed)
        {
            if (!_dragged && (at - start).Length < 5) return;
            _dragged = true;
            Settle();
            _camera = _camera with { Shift = _camera.Shift + (at - start) };
            _grabbed = at;
            InvalidateVisual();
            return;
        }
        if (_trip is null && _shift is null) Hover(At(at), PcAt(at));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _grabbed = null;
        ReleaseMouseCapture();
    }

    protected override void OnMouseLeave(MouseEventArgs e) => Hover(null, null);

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Zoom(e.GetPosition(this), e.Delta);
        e.Handled = true;
    }

    public void Press(Point point, int clicks)
    {
        // You've already chosen, and the galaxies aren't where they were.
        if (IsLeaving || _shift is not null) return;
        var hit = At(point);
        if (hit is null && PcAt(point) is { } pc && (clicks == 2 || clicks == 1 && _plates.Exists(p => p.Place.Contains(point)))) PcOpened?.Invoke(pc);
        else if (clicks == 1) Picked?.Invoke(hit);
        else if (clicks == 2 && hit is not null) Opened?.Invoke(hit);
    }

    /// <summary>The PC at this point on the screen, by its ring or its name plate. Null when you're already in one.</summary>
    public string? PcAt(Point point) => _plates.Where(p => p.Place.Contains(point)).Select(p => p.Pc).FirstOrDefault()
        ?? _rings.FirstOrDefault(r => (point - Middle - _camera.Shift - new Vector(r.X, r.Y) * _camera.Scale).Length <= r.R * _camera.Scale)?.Pc;

    /// <summary>The drive at this point on the screen, by its galaxy or its name.</summary>
    public Spot? At(Point point)
    {
        foreach (var galaxy in _galaxies)
        {
            var flat = Placed(galaxy, _camera);
            flat.Invert();
            if (((Vector)flat.Transform(point)).Length <= 1) return galaxy.Spot;
        }
        return _names.Where(n => n.Place.Contains(point)).Select(n => n.Spot).FirstOrDefault();
    }

    private void Hover(Spot? spot, string? pc)
    {
        if (spot?.Path == _hover && pc == _hoverPc) return;
        var isNewSpot = spot?.Path != _hover;
        (_hover, _hoverPc) = (spot?.Path, pc);
        Cursor = spot is null && pc is null ? null : Cursors.Hand;
        if (isNewSpot) Hovered?.Invoke(spot);
        InvalidateVisual();
    }

    // ---- Drawing ----

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Refit();
    }

    private void Refit()
    {
        // While it's hidden or squashed flat there's no real size, so the last good one stands until it's back.
        var room = new Size(Math.Max(0, ActualWidth - _covered.Left - _covered.Right - 32), Math.Max(0, ActualHeight - _covered.Top - _covered.Bottom - 24));
        if (room.Width < 1 || room.Height < 1 || Visibility != Visibility.Visible) return;
        if (room != _room)
        {
            _room = room;
            Arrange();
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext draw)
    {
        draw.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        _names.Clear();
        _plates.Clear();
        if (_shift is { } shift)
        {
            DrawShift(draw, shift);
            return;
        }
        if (_trip is not { } trip)
        {
            DrawAll(draw, _camera, 1);
            return;
        }
        var u = Eased(trip.Start);
        draw.PushOpacity(trip.IsLeaving ? 1 - u : Math.Min(1, 2 * u));
        DrawAll(draw, trip.Slide.At(u), trip.IsLeaving ? Math.Max(0, 1 - 3 * u) : Math.Max(0, 3 * u - 2));
        draw.Pop();
    }

    private double Eased(double start)
    {
        var u = Math.Clamp((_clock.Elapsed.TotalSeconds - start) / TripSeconds, 0, 1);
        return u * u * (3 - 2 * u);
    }

    /// <param name="named">How far the names have faded in. They stay out of the way while you're flying.</param>
    private void DrawAll(DrawingContext draw, Camera camera, double named)
    {
        foreach (var ring in _rings) DrawRing(draw, ring, camera, 1);
        foreach (var galaxy in _galaxies) DrawGalaxy(draw, galaxy, camera);
        if (named <= 0) return;
        draw.PushOpacity(named);
        foreach (var ring in _rings) DrawPlate(draw, ring, camera);
        foreach (var galaxy in _galaxies)
            if (_isNamed || galaxy.Spot.Path == _hover || galaxy.Spot.Path == _picked) DrawName(draw, galaxy, camera);
        draw.Pop();
    }

    private void DrawShift(DrawingContext draw, Shift shift)
    {
        var u = Eased(shift.Start);
        var inward = shift.IsInward ? u : 1 - u;
        if (shift.Rings.FirstOrDefault(r => r.Pc == shift.Pc) is not { } own) return;
        // The one you're going into opens up past the edges of the window, and pushes the others away.
        var size = 1 + inward * Math.Max(1, Math.Sqrt(_room.Width * _room.Width + _room.Height * _room.Height) / 2 / Math.Max(1, own.R));
        DrawRing(draw, own with { X = own.X * (1 - inward), Y = own.Y * (1 - inward), R = own.R * size }, Camera.Home, 1 - inward);
        draw.PushOpacity(1 - Math.Min(1, 1.6 * inward));
        foreach (var ring in shift.Rings)
            if (ring != own) DrawRing(draw, ring with { X = Pushed(ring.X, own.X), Y = Pushed(ring.Y, own.Y) }, Camera.Home, 1);
        foreach (var galaxy in shift.Around)
            if (Pc.Of(galaxy.Spot.Path) != own.Pc && shift.Rings.First(r => r.Pc == Pc.Of(galaxy.Spot.Path)) is var ring)
                DrawGalaxy(draw, galaxy with { X = galaxy.X + Pushed(ring.X, own.X) - ring.X, Y = galaxy.Y + Pushed(ring.Y, own.Y) - ring.Y }, Camera.Home);
        draw.Pop();
        foreach (var inside in shift.Inside)
            if (shift.Around.FirstOrDefault(g => g.Spot.Path == inside.Spot.Path) is { } around)
                DrawGalaxy(draw, inside with { X = Between(around.X, inside.X), Y = Between(around.Y, inside.Y), R = Between(around.R, inside.R) }, Camera.Home);

        double Between(double from, double to) => from + (to - from) * inward;
        double Pushed(double at, double from) => at + (at - from) * 0.8 * inward;
    }

    private void DrawRing(DrawingContext draw, Ring ring, Camera camera, double alpha)
    {
        var r = ring.R * camera.Scale;
        if (r < 1 || alpha <= 0) return;
        draw.PushOpacity(alpha);
        DrawDial(draw, new(Middle.X + camera.Shift.X + ring.X * camera.Scale, Middle.Y + camera.Shift.Y + ring.Y * camera.Scale), r, ring.Pc == Pc.This, ring.IsAway, ring.Pc == _hoverPc && _hover is null);
        draw.Pop();
    }

    /// <summary>A dial like the one round the star chart, seen from further away. The System view uses it too.</summary>
    internal static void DrawDial(DrawingContext draw, Point at, double r, bool isThisPc, bool isAway, bool isHovered)
    {
        // White for this PC. Never gold, which marks what's picked.
        var (hue, colour, light) = isAway ? (220, 0.12, 0.55) : isThisPc ? (214, 0.75, 0.93) : (214, 0.3, 0.68);
        var lit = isAway ? 0.55 : isThisPc ? 0.9 : 0.75;
        draw.PushTransform(new MatrixTransform(r, 0, 0, r, at.X, at.Y));
        draw.DrawEllipse(Palette.Solid(222, 0.45, isHovered ? 0.2 : 0.11, 0.45), null, new(), 1, 1);
        draw.DrawGeometry(null, Line(0.1, 1), Web);
        // It's drawn at one size and stretched, so each line is made thinner by as much as it will grow.
        if (isAway) draw.DrawEllipse(null, Line(isHovered ? 0.9 : lit, 1.5, new([5, 4], 0)), new(), 1, 1);
        else
        {
            draw.DrawGeometry(null, Line(0.45 * lit, 1), Ticks);
            draw.DrawEllipse(null, Line(0.4 * lit, 1), new(), 0.955, 0.955);
            draw.DrawEllipse(null, Line(isHovered ? 1 : lit, isThisPc ? 2.6 : 1.6), new(), 1, 1);
        }
        draw.Pop();

        Pen Line(double solid, double thickness, DashStyle? dashes = null) => new(Palette.Solid(hue, colour, light, solid), thickness / r) { DashStyle = dashes ?? DashStyles.Solid };
    }

    private static readonly Geometry Web = MakeWeb();
    private static readonly Geometry Ticks = MakeTicks();

    private static Geometry MakeWeb()
    {
        var web = new GeometryGroup();
        foreach (var share in new[] { 0.32, 0.64 }) web.Children.Add(new EllipseGeometry(new(), share, share));
        for (var i = 0; i < 12; i++) web.Children.Add(new LineGeometry(Around(i * 30, 0.32), Around(i * 30, 0.955)));
        web.Freeze();
        return web;
    }

    private static Geometry MakeTicks()
    {
        var ticks = new GeometryGroup();
        for (var i = 0; i < 120; i++) ticks.Children.Add(new LineGeometry(Around(i * 3, i % 5 == 0 ? 0.94 : 0.965), Around(i * 3, 1)));
        ticks.Freeze();
        return ticks;
    }

    private static Point Around(double degrees, double reach) => new(reach * Math.Cos(degrees * Math.PI / 180), reach * Math.Sin(degrees * Math.PI / 180));

    // Where a ring's name plate goes: across the top of it, whatever the zoom.
    private Rect PlateOf(Ring ring)
    {
        var (name, note) = PlateText(ring);
        var (w, h) = (Math.Max(name.Width, note.Width) + 28, name.Height + note.Height + 10);
        return new(ring.X - w / 2, ring.Y - ring.R - h / 2, w, h);
    }

    private (Written Name, Written Note) PlateText(Ring ring) => (_lettering.Of(Pc.Name(ring.Pc), 18, true, ring.IsAway ? 0.75 : 1), _lettering.Of(ring.Note, 13, false, ring.IsAway ? 0.75 : 1));

    private void DrawPlate(DrawingContext draw, Ring ring, Camera camera)
    {
        var (name, note) = PlateText(ring);
        var place = PlateOf(ring with { X = Middle.X + camera.Shift.X + ring.X * camera.Scale, Y = Middle.Y + camera.Shift.Y + ring.Y * camera.Scale, R = ring.R * camera.Scale });
        var isHovered = ring.Pc == _hoverPc && _hover is null;
        var edge = Palette.Solid(214, 0.4, ring.Pc == Pc.This ? 0.93 : 0.68, isHovered ? 1 : ring.IsAway ? 0.35 : ring.Pc == Pc.This ? 0.8 : 0.5);
        draw.DrawRoundedRectangle(Palette.Solid(222, 0.32, isHovered ? 0.22 : 0.14, 0.95), new Pen(edge, 1.2), place, 12, 12);
        Lettering.Write(draw, name, place.X + (place.Width - name.Width) / 2, place.Y + 4);
        Lettering.Write(draw, note, place.X + (place.Width - note.Width) / 2, place.Y + 4 + name.Height);
        _plates.Add((ring.Pc, place));
    }

    private void DrawGalaxy(DrawingContext draw, Galaxy galaxy, Camera camera)
    {
        var (hue, full) = (galaxy.Spot.Hue, galaxy.Spot.Percent / 100);
        var place = Placed(galaxy, camera);
        draw.PushOpacity(galaxy.Spot.IsAway ? 0.45 : 1);
        draw.PushTransform(new MatrixTransform(place));
        draw.DrawImage(Nebula.Spiral(hue, full), new Rect(-1, -1, 2, 2));
        draw.Pop();

        // Drawn flat on the screen, so they stay round and sharp at any size.
        var lit = Nebula.LitTo(full);
        var (bright, faint) = (Palette.Solid(hue, 0.9, 0.9, 0.9), Palette.Solid(220, 0.2, 0.7, 0.3));
        foreach (var (x, y, size) in galaxy.Dots)
        {
            var isLit = x * x + y * y <= lit * lit;
            draw.DrawEllipse(isLit ? bright : faint, null, place.Transform(new Point(x, y)), isLit ? size : 0.7 * size, isLit ? size : 0.7 * size);
        }

        draw.Pop();

        var isPicked = galaxy.Spot.Path == _picked;
        var isHovered = galaxy.Spot.Path == _hover;
        Outline(draw, place, 1.02, Palette.Solid(hue, 0.8, 0.72, isHovered ? 0.85 : 0.28), isHovered ? 1.6 : 1);
        if (!isPicked) return;
        Outline(draw, place, 1.07, Palette.Solid(Palette.Gold, 0.8, 0.72, 0.25), 5);
        Outline(draw, place, 1.07, Palette.Solid(Palette.Gold, 0.85, 0.68, 1), 1.8);
    }

    // The ring is stretched but its line isn't, or it would be thick at the sides and thin at the top.
    private static void Outline(DrawingContext draw, Matrix place, double reach, Brush brush, double thickness)
    {
        var ring = new EllipseGeometry(new Point(), reach, reach, new MatrixTransform(place));
        draw.DrawGeometry(null, new Pen(brush, thickness), ring);
    }

    private void DrawName(DrawingContext draw, Galaxy galaxy, Camera camera)
    {
        var name = _lettering.Of(galaxy.Spot.Name, 18, true, 1, galaxy.Spot.Hue);
        var note = _lettering.Of(galaxy.Spot.Where, 13, false);
        var (w, h) = (Math.Max(name.Width, note.Width), name.Height + note.Height);
        var x = Middle.X + camera.Shift.X + galaxy.X * camera.Scale;
        var y = Middle.Y + camera.Shift.Y + (galaxy.Y + 1.07 * galaxy.R * High(galaxy.Lean)) * camera.Scale + 5;
        _names.Add((galaxy.Spot, new(x - w / 2, y, w, h)));
        Lettering.Write(draw, name, x - name.Width / 2, y);
        Lettering.Write(draw, note, x - note.Width / 2, y + name.Height);
    }

    // From a flat disc of radius 1 to where it sits on the screen, tilted away from you.
    private Matrix Placed(Galaxy galaxy, Camera camera)
    {
        var matrix = Matrix.Identity;
        matrix.Scale(galaxy.R * camera.Scale, galaxy.R * camera.Scale * Tilt);
        matrix.Rotate(galaxy.Lean);
        matrix.Translate(Middle.X + camera.Shift.X + galaxy.X * camera.Scale, Middle.Y + camera.Shift.Y + galaxy.Y * camera.Scale);
        return matrix;
    }
}
