using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>
/// As far out as you can go: every drive is a galaxy of its own. A bigger one is a bigger drive, and it's lit from the middle out as far as it's full.
/// Nothing moves unless you do. The list beside it does the same job for keyboards and screen readers.
/// </summary>
public sealed class CosmosView : FrameworkElement
{
    private const double EnterAt = 1.7;
    private const double FurthestOut = 0.8;
    private const double Near = 5;
    private const double TripSeconds = 0.7;
    private const double Tilt = 0.58;
    private const double TitleRoom = 54;
    private const double SmallestShare = 0.42;
    // Drives differ in size far more than would fit on a screen, so this brings them closer together.
    private const double Evening = 0.28;
    private const int Dots = 150;
    private static readonly double[] Leans = [-16, 12, -8, 20, -24, 6];

    private sealed record Galaxy(Spot Spot, double X, double Y, double R, double Lean, (double X, double Y, double Size)[] Dots);
    private sealed record Trip(Slide Slide, double Start, bool IsLeaving);

    private readonly Lettering _lettering;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<(Spot Spot, Rect Place)> _names = [];

    private Thickness _covered;
    private Size _room;
    private IReadOnlyList<(Spot Spot, long Total)> _drives = [];
    private Galaxy[] _galaxies = [];
    private Camera _camera = Camera.Home;
    private Trip? _trip;
    private (Vector Anchor, double Scale)? _glide;
    private double _lastTick;
    private bool _ticking;
    private Point? _grabbed;
    private bool _dragged;
    private string? _hover;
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
        if (isSame) _galaxies = [.. _galaxies.Select(g => g with { Spot = drives.First(d => d.Spot.Path == g.Spot.Path).Spot })];
        else _galaxies = Arrange(drives, _room);
        InvalidateVisual();
    }

    public void Pick(string? path)
    {
        _picked = path;
        InvalidateVisual();
    }

    /// <summary>Pulls back from this drive until they're all in view.</summary>
    public void ComeFrom(string? root)
    {
        Settle();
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

    private static Galaxy[] Arrange(IReadOnlyList<(Spot Spot, long Total)> drives, Size room)
    {
        if (drives.Count == 0 || room.Width < 1 || room.Height < 1) return [];
        double most = Math.Max(1, drives.Max(d => d.Total));
        var sized = drives.Select(d => (d.Spot, Weight: Math.Max(SmallestShare, Math.Pow(d.Total / most, Evening)), Lean: LeanOf(d.Spot))).OrderByDescending(d => d.Weight).ToList();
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

    private static int Letter(Spot spot) => spot.Path is [var letter, ..] ? char.ToUpperInvariant(letter) : 0;

    // The same drive always leans the same way, so you come to know it by sight.
    private static double LeanOf(Spot spot) => Leans[Letter(spot) % Leans.Length];

    private static double Wide(double lean) => Math.Sqrt(Math.Pow(Math.Cos(lean * Math.PI / 180), 2) + Math.Pow(Tilt * Math.Sin(lean * Math.PI / 180), 2));

    private static double High(double lean) => Math.Sqrt(Math.Pow(Math.Sin(lean * Math.PI / 180), 2) + Math.Pow(Tilt * Math.Cos(lean * Math.PI / 180), 2));

    // Stars scattered along the same two arms that the gas follows.
    private static (double X, double Y, double Size)[] DotsOf(Spot spot)
    {
        var random = new Random(Letter(spot));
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
        Hover(null);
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
        else if (_glide is { } glide)
        {
            var scale = _camera.Scale * Math.Pow(glide.Scale / _camera.Scale, 1 - Math.Exp(-14 * passed));
            if (Math.Abs(Math.Log(glide.Scale / scale)) < 0.004) (scale, _glide) = (glide.Scale, null);
            _camera = _camera.ZoomedAround(glide.Anchor, scale);
        }
        else Tick(false);
        InvalidateVisual();
    }

    /// <summary>Zooms towards the pointer. Far enough in takes you into the drive under it. This is as far out as it goes.</summary>
    public void Zoom(Point at, int delta)
    {
        if (_trip is not null || _galaxies.Length == 0) return;
        var anchor = at - Middle;
        var scale = (_glide?.Scale ?? _camera.Scale) * Math.Pow(1.25, delta / 120.0);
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
        if (_trip is null) Hover(At(at));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _grabbed = null;
        ReleaseMouseCapture();
    }

    protected override void OnMouseLeave(MouseEventArgs e) => Hover(null);

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Zoom(e.GetPosition(this), e.Delta);
        e.Handled = true;
    }

    public void Press(Point point, int clicks)
    {
        // You've already chosen, and the galaxies aren't where they were.
        if (IsLeaving) return;
        var hit = At(point);
        if (clicks == 1) Picked?.Invoke(hit);
        else if (clicks == 2 && hit is not null) Opened?.Invoke(hit);
    }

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

    private void Hover(Spot? spot)
    {
        if (spot?.Path == _hover) return;
        _hover = spot?.Path;
        Cursor = spot is null ? null : Cursors.Hand;
        Hovered?.Invoke(spot);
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
            _galaxies = Arrange(_drives, room);
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext draw)
    {
        draw.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        _names.Clear();
        if (_trip is not { } trip)
        {
            DrawAll(draw, _camera, 1);
            return;
        }
        var u = Math.Clamp((_clock.Elapsed.TotalSeconds - trip.Start) / TripSeconds, 0, 1);
        u = u * u * (3 - 2 * u);
        draw.PushOpacity(trip.IsLeaving ? 1 - u : Math.Min(1, 2 * u));
        DrawAll(draw, trip.Slide.At(u), trip.IsLeaving ? Math.Max(0, 1 - 3 * u) : Math.Max(0, 3 * u - 2));
        draw.Pop();
    }

    /// <param name="named">How far the names have faded in. They stay out of the way while you're flying.</param>
    private void DrawAll(DrawingContext draw, Camera camera, double named)
    {
        foreach (var galaxy in _galaxies) DrawGalaxy(draw, galaxy, camera);
        if (named <= 0) return;
        draw.PushOpacity(named);
        foreach (var galaxy in _galaxies) DrawName(draw, galaxy, camera);
        draw.Pop();
    }

    private void DrawGalaxy(DrawingContext draw, Galaxy galaxy, Camera camera)
    {
        var (hue, full) = (galaxy.Spot.Hue, galaxy.Spot.Percent / 100);
        var place = Placed(galaxy, camera);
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

        var isPicked = galaxy.Spot.Path == _picked;
        var isHovered = galaxy.Spot.Path == _hover;
        Ring(draw, place, 1.02, Palette.Solid(hue, 0.8, 0.72, isHovered ? 0.85 : 0.28), isHovered ? 1.6 : 1);
        if (!isPicked) return;
        Ring(draw, place, 1.07, Palette.Solid(Palette.Gold, 0.8, 0.72, 0.25), 5);
        Ring(draw, place, 1.07, Palette.Solid(Palette.Gold, 0.85, 0.68, 1), 1.8);
    }

    // The ring is stretched but its line isn't, or it would be thick at the sides and thin at the top.
    private static void Ring(DrawingContext draw, Matrix place, double reach, Brush brush, double thickness)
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
