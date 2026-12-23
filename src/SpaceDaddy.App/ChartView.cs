using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>
/// The folder you're in as a star chart. Each thing in it is a constellation, and the stars in that are the biggest things inside.
/// Nothing moves unless you do. The list beside it does the same job for keyboards and screen readers.
/// </summary>
public sealed class ChartView : FrameworkElement, ISkyMap
{
    private const double EnterAt = 2.4;
    private const double LeaveAt = 0.72;
    private const double Near = 3.4;
    private const double Far = 0.22;
    private const double TripSeconds = 0.65;
    private const double SketchFrom = 0.3;
    private const double SketchSeconds = 0.6;
    private const double EasiestToHit = 13;
    private const double RaysFrom = 12;
    private static readonly Geometry Rays = MakeRays();
    private static readonly (double Orbit, double Degrees, double Share)[] Planets = [(2, 200, 0.24), (2.75, 28, 0.3), (3.5, 150, 0.16)];
    private static readonly double[] Sparks = [0.35, 0.62, 0.8, 3.5, 3.72, 5.4];
    private static readonly Geometry[] Rocks = [.. Enumerable.Range(0, 4).Select(Rock)];

    /// <summary>What the eye sees: a point on the chart lands on the screen at Shift plus the point times Scale, from the middle.</summary>
    private readonly record struct Camera(Vector Shift, double Scale)
    {
        public static Camera Home { get; } = new(new(), 1);

        public static Camera Showing(Vector point, Vector at, double scale) => new(at - point * scale, scale);
    }

    /// <summary>One point sliding across the screen while the zoom changes around it.</summary>
    private readonly record struct Slide(Vector Point, Vector From, Vector To, double ScaleFrom, double ScaleTo)
    {
        public Camera At(double u) => Camera.Showing(Point, From + (To - From) * u, ScaleFrom * Math.Pow(ScaleTo / ScaleFrom, u));
    }

    private sealed record Trip(StarChart? Old, Slide Leaving, Slide Coming, double Start, int Direction);
    private readonly record struct Target(Spot Spot, Rect Place, Point Centre, double Reach);

    private readonly Lettering _lettering;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<Target> _targets = [];
    private readonly Dictionary<(string, int, int), Brush> _brushes = [];
    private readonly Dictionary<(int, int, int), Pen> _pens = [];

    private Thickness _covered;
    private StarChart? _chart;
    private Size _room;
    private Camera _camera = Camera.Home;
    private Trip? _trip;
    private (Vector Anchor, double Scale)? _glide;
    private double _lastTick;
    private bool _ticking;
    private Point? _grabbed;
    private bool _dragged;
    private Spot? _hover;
    private string? _picked;
    private Drawing? _grid;

    public ChartView()
    {
        _lettering = new(this);
        ClipToBounds = true;
        IsVisibleChanged += (_, _) => Settle();
        Unloaded += (_, _) => Settle();
    }

    public event Action<Spot?>? Picked;
    public event Action<Spot>? Opened;
    public event Action<Spot?>? Hovered;
    public event Action<FolderNode>? Arrived;
    public event Action<double>? Rushing;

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

    private Point Middle => new((_covered.Left + ActualWidth - _covered.Right) / 2, (_covered.Top + ActualHeight - _covered.Bottom) / 2);

    private bool CanAnimate => IsVisible && SystemParameters.ClientAreaAnimation;

    public void Forget()
    {
        Settle();
        if (_chart is not null) _chart = ChartOf(_chart.Folder);
        InvalidateVisual();
    }

    public void Pick(string? path)
    {
        _picked = path;
        InvalidateVisual();
    }

    public void GoTo(FolderNode folder)
    {
        folder = folder.Outer;
        if (_chart?.Folder == folder) return;

        var (old, from) = (_chart, _trip is null ? _camera : Camera.Home);
        _chart = ChartOf(folder);
        _camera = Camera.Home;
        _glide = null;
        Hover(null);
        var stay = new Slide(new(), new(), new(), 0.86, 1);
        _trip = new(old, new(new(), from.Shift, from.Shift, from.Scale, from.Scale * 0.9), stay, _clock.Elapsed.TotalSeconds, 0);
        if (old is not null && Holding(old, folder) is { } inside)
        {
            var seen = from.Shift + inside * from.Scale;
            _trip = _trip with { Leaving = new(inside, seen, new(), from.Scale, Near), Coming = new(new(), seen, new(), Far, 1), Direction = 1 };
        }
        else if (old is not null && Holding(_chart, old.Folder) is { } home)
        {
            _trip = _trip with { Leaving = new(new(), from.Shift, home, from.Scale, Far), Coming = new(home, new(), home, Near, 1), Direction = -1 };
        }

        if (CanAnimate) Tick(true);
        else _trip = null;
        InvalidateVisual();
    }

    // Where on this chart the folder lives, when it's somewhere inside one of the constellations.
    private static Vector? Holding(StarChart chart, FolderNode folder)
    {
        for (var n = folder; n is not null; n = n.Above)
        {
            foreach (var group in chart.Constellations)
                foreach (var star in group.Stars)
                    if (star.Spot.Folder?.Outer == n) return new(star.X, star.Y);
            if (n == chart.Folder) return null;
        }
        return null;
    }

    private StarChart ChartOf(FolderNode folder) => StarChart.Of(folder, Math.Max(60, _room.Width), Math.Max(60, _room.Height));

    // ---- Moving ----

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
        _trip = null;
        _glide = null;
        Tick(false);
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var passed = now - _lastTick;
        _lastTick = now;
        if (_trip is { } trip)
        {
            Rushing?.Invoke(trip.Direction * Math.Sin(Math.PI * Math.Min(1, (now - trip.Start) / TripSeconds)));
            if (now - trip.Start > SketchFrom + SketchSeconds) Settle();
        }
        else if (_glide is { } glide)
        {
            var scale = _camera.Scale * Math.Pow(glide.Scale / _camera.Scale, 1 - Math.Exp(-14 * passed));
            if (Math.Abs(Math.Log(glide.Scale / scale)) < 0.004) (scale, _glide) = (glide.Scale, null);
            ZoomAround(glide.Anchor, scale);
        }
        else Tick(false);
        InvalidateVisual();
    }

    private void ZoomAround(Vector anchor, double scale)
    {
        var point = (anchor - _camera.Shift) / _camera.Scale;
        _camera = Camera.Showing(point, anchor, scale);
    }

    /// <summary>Zooms towards the pointer. Far enough in takes you into what's under it, and far enough out takes you up a folder.</summary>
    public void Zoom(Point at, int delta)
    {
        if (_chart is null || _trip is not null) return;
        var anchor = at - Middle;
        var scale = (_glide?.Scale ?? _camera.Scale) * Math.Pow(1.25, delta / 120.0);
        if (delta > 0 && scale > EnterAt && Under((anchor - _camera.Shift) / _camera.Scale) is { } inside)
        {
            Travel(inside);
            return;
        }
        if (delta < 0 && scale < LeaveAt && _chart.Folder.Above is { } above)
        {
            Travel(above);
            return;
        }

        _glide = (anchor, Math.Clamp(scale, LeaveAt, 2 * EnterAt));
        if (CanAnimate) Tick(true);
        else
        {
            ZoomAround(anchor, _glide.Value.Scale);
            _glide = null;
        }
        InvalidateVisual();
    }

    private void Travel(FolderNode folder)
    {
        GoTo(folder);
        Arrived?.Invoke(folder.Outer);
    }

    private FolderNode? Under(Vector point) => _chart?.Constellations
        .Where(c => c.Spot.Folder is { HasInside: true } && (point - new Vector(c.X, c.Y)).Length < Math.Max(40, 1.3 * c.Reach))
        .MinBy(c => (point - new Vector(c.X, c.Y)).Length)?.Spot.Folder;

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
            Drag(at - start);
            _grabbed = at;
            return;
        }
        Hover(At(at));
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
        var hit = At(point);
        if (clicks == 1) Picked?.Invoke(hit);
        else if (clicks == 2 && hit is not null) Opened?.Invoke(hit);
    }

    public void Drag(Vector by)
    {
        Settle();
        _camera = _camera with { Shift = _camera.Shift + by };
        InvalidateVisual();
    }

    // The closest star wins, then names, which are bigger and easier to click.
    private Spot? At(Point point)
    {
        var stars = _targets.Where(t => t.Reach > 0 && (point - t.Centre).Length <= t.Reach).ToList();
        if (stars.Count > 0) return stars.MinBy(t => (point - t.Centre).Length).Spot;
        return _targets.Where(t => t.Reach == 0 && t.Place.Contains(point)).Select(t => t.Spot).FirstOrDefault();
    }

    public void Hover(Spot? spot)
    {
        if (spot?.Path == _hover?.Path) return;
        _hover = spot;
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
        var room = new Size(Math.Max(0, ActualWidth - _covered.Left - _covered.Right - 24), Math.Max(0, ActualHeight - _covered.Top - _covered.Bottom - 16));
        if (room.Width < 1 || room.Height < 1 || Visibility != Visibility.Visible) return;
        _grid = null;
        if (room != _room)
        {
            _room = room;
            if (_chart is not null) _chart = ChartOf(_chart.Folder);
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext draw)
    {
        draw.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        _targets.Clear();
        if (_chart is null || ActualWidth < 20 || ActualHeight < 20) return;

        if (_trip is not { } trip)
        {
            DrawGrid(draw, _camera);
            DrawChart(draw, _chart, _camera, 1, 1);
            return;
        }

        var passed = _clock.Elapsed.TotalSeconds - trip.Start;
        var u = Math.Clamp(passed / TripSeconds, 0, 1);
        u = u * u * (3 - 2 * u);
        DrawGrid(draw, new(new(), 1 + 0.25 * trip.Direction * Math.Sin(Math.PI * u)));
        if (trip.Old is not null && u < 0.6)
        {
            draw.PushOpacity(1 - u / 0.6);
            DrawChart(draw, trip.Old, trip.Leaving.At(u), 1, 0);
            draw.Pop();
            _targets.Clear();
        }
        draw.PushOpacity(Math.Clamp(u * 1.6 - 0.2, 0, 1));
        DrawChart(draw, _chart, trip.Coming.At(u), Math.Clamp((passed - SketchFrom) / SketchSeconds, 0, 1), Math.Clamp(2.5 * u - 1.5, 0, 1));
        draw.Pop();
    }

    // Circles and spokes like an old star atlas. They drift a little less than the stars do, which gives the sky some depth.
    private void DrawGrid(DrawingContext draw, Camera camera)
    {
        _grid ??= MakeGrid(0.5 * Math.Max(_room.Width, _room.Height) * 1.04);
        var scale = Math.Pow(camera.Scale, 0.5);
        draw.PushTransform(new MatrixTransform(scale, 0, 0, scale, Middle.X + 0.5 * camera.Shift.X, Middle.Y + 0.5 * camera.Shift.Y));
        draw.DrawDrawing(_grid);
        draw.Pop();
    }

    private Drawing MakeGrid(double edge)
    {
        var drawing = new DrawingGroup();
        using (var draw = drawing.Open())
        {
            var (thin, strong) = (Line(212, 0.17, 1), Line(212, 0.3, 1.4));
            var dashed = new Pen(Palette.Solid(212, 0.6, 0.66, 0.25), 1) { DashStyle = new([5, 5], 0) };
            foreach (var share in new[] { 0.2, 0.4, 0.6, 0.98 }) draw.DrawEllipse(null, thin, new(), share * edge, share * edge);
            draw.DrawEllipse(null, dashed, new(), 0.79 * edge, 0.79 * edge);
            draw.DrawEllipse(null, strong, new(), edge, edge);
            for (var i = 0; i < 24; i++) draw.DrawLine(thin, Around(i * 15, 0.2 * edge), Around(i * 15, 0.98 * edge));
            for (var i = 0; i < 180; i++) draw.DrawLine(thin, Around(i * 2, edge), Around(i * 2, edge * (i % 5 == 0 ? 1.022 : 1.01)));
            for (var i = 0; i < 12; i++)
            {
                var text = _lettering.Of($"{i * 30}°", 11, false, 0.5);
                var at = Around(i * 30 + 3, 0.94 * edge);
                draw.PushOpacity(0.55);
                Lettering.Write(draw, text, at.X - text.Width / 2, at.Y - text.Height / 2);
                draw.Pop();
            }
        }
        drawing.Freeze();
        return drawing;

        static Point Around(double degrees, double reach) => new(reach * Math.Cos(degrees * Math.PI / 180), reach * Math.Sin(degrees * Math.PI / 180));
    }

    /// <param name="sketched">How much of the lines are drawn in, from 0 to 1.</param>
    /// <param name="named">How far the names have faded in. They stay out of the way while you're flying.</param>
    private void DrawChart(DrawingContext draw, StarChart chart, Camera camera, double sketched, double named)
    {
        var grow = Math.Pow(camera.Scale, 0.55);
        var picked = Matching(chart, _picked);
        var hovered = Matching(chart, _hover?.Path);
        var sun = picked ?? chart.Sun;

        foreach (var group in chart.Constellations.Where(c => c.Stars.Length > 1))
        {
            var (at, reach) = (Place(camera, group.X, group.Y), 1.75 * group.Reach * camera.Scale);
            draw.DrawImage(Nebula.Wisp(group.Spot.Hue, group.Spot.Name.Length), new Rect(at.X - 1.15 * reach, at.Y - reach, 2.3 * reach, 2 * reach));
        }
        foreach (var group in chart.Constellations)
        {
            var isBright = group.Stars.Any(s => s == picked || s == hovered);
            for (var i = 0; i < group.Lines.Length; i++) DrawLine(draw, group, i, camera, sketched, isBright);
            if (group.IsBin) DrawDebris(draw, group, camera, grow);
        }
        foreach (var group in chart.Constellations)
            foreach (var star in group.Stars)
            {
                var at = Place(camera, star.X, star.Y);
                var size = star.Size * grow;
                _targets.Add(new(star.Spot, Rect.Empty, at, Math.Max(EasiestToHit, 0.7 * size)));
                if (star == sun) DrawSun(draw, group.Spot.Hue, at, size);
                else DrawStar(draw, group.Spot.Hue, at, size, group.IsNamed ? 1 : 0.6);
                if (star == picked) DrawPick(draw, at, star == sun ? 1.05 * size : 0.75 * size);
            }
        if (named > 0)
        {
            if (named < 1) draw.PushOpacity(named);
            DrawNames(draw, chart, camera, grow, sun);
            if (named < 1) draw.Pop();
        }
        if (hovered is not null && _hover is not null) DrawCard(draw, chart, _hover, Place(camera, hovered.X, hovered.Y), hovered.Size * grow);
    }

    private Point Place(Camera camera, double x, double y) => Middle + camera.Shift + new Vector(x, y) * camera.Scale;

    // The star for this path, or the smallest one that holds it.
    private static Star? Matching(StarChart chart, string? path) => path is null ? null
        : chart.Constellations.SelectMany(c => c.Stars).Where(s => s.Spot.Path is { } p && Protected.IsAtOrInside(path, p)).MaxBy(s => s.Spot.Path!.Length);

    private void DrawLine(DrawingContext draw, Constellation group, int index, Camera camera, double sketched, bool isBright)
    {
        // Each line starts a little after the one before, like someone drawing the shape in.
        var share = Math.Clamp(sketched * (1 + 0.12 * group.Lines.Length) - 0.12 * index, 0, 1);
        if (share <= 0) return;
        var (a, b) = (group.Stars[group.Lines[index].From], group.Stars[group.Lines[index].To]);
        var from = Place(camera, a.X, a.Y);
        var to = from + (Place(camera, b.X, b.Y) - from) * share;
        draw.DrawLine(Line(group.Spot.Hue, isBright ? 0.3 : 0.16, 6), from, to);
        draw.DrawLine(Line(group.Spot.Hue, isBright ? 1 : 0.75, isBright ? 1.8 : 1.3), from, to);
    }

    private void DrawStar(DrawingContext draw, double hue, Point at, double size, double alpha)
    {
        draw.DrawEllipse(Glow("halo", hue, alpha), null, at, 1.7 * size, 1.7 * size);
        // Only bright stars get rays, and thin ones, so they read as light and not as a shape.
        if (size > RaysFrom)
        {
            draw.PushTransform(new MatrixTransform(Turned(1.35 * size, 0, at)));
            draw.DrawGeometry(Glow("ray", hue, alpha * Math.Min(1, (size - RaysFrom) / 8)), null, Rays);
            draw.Pop();
        }
        var r = Math.Max(2.4, 0.5 * size);
        draw.DrawEllipse(Glow("star", hue, alpha), null, at, r, r);
    }

    // What you've picked, or the biggest thing here when you haven't picked anything.
    private void DrawSun(DrawingContext draw, double hue, Point at, double size)
    {
        var r = SunReach(size);
        draw.PushTransform(new MatrixTransform(Turned(1, -14, at)));
        for (var i = 0; i < 3; i++)
        {
            var reach = r * (2 + 0.75 * i);
            // The outer one is a gold sweep with sparks along it.
            draw.DrawEllipse(null, i == 2 ? Line(Palette.Gold, 0.75, 1.4) : Line(hue, 0.5 - 0.1 * i, 1.2), new(), reach, 0.36 * reach);
            if (i < 2) continue;
            foreach (var degrees in Sparks) draw.DrawEllipse(Palette.Solid(Palette.Gold, 0.9, 0.82, 1), null, new(reach * Math.Cos(degrees), 0.36 * reach * Math.Sin(degrees)), 1.3, 1.3);
        }
        draw.Pop();

        draw.DrawEllipse(Glow("halo", hue, 1), null, at, 2.6 * r, 2.6 * r);
        draw.DrawEllipse(Glow("sun", hue, 1), Line(hue, 0.9, 1), at, r, r);
        draw.DrawEllipse(Glow("core", hue, 1), null, at, 0.7 * r, 0.7 * r);
        foreach (var planet in Planets) draw.DrawEllipse(Glow("planet", hue, 1), null, PlanetAt(planet, at, r), planet.Share * r, planet.Share * r);
    }

    private static double SunReach(double size) => 0.62 * size + 5;

    private static Point PlanetAt((double Orbit, double Degrees, double Share) planet, Point at, double r)
    {
        var angle = planet.Degrees * Math.PI / 180;
        return Turned(1, -14, at).Transform(new Point(planet.Orbit * r * Math.Cos(angle), 0.36 * planet.Orbit * r * Math.Sin(angle)));
    }

    // The Recycle Bin gets drifting rubble, because it's the one place full of things you've already thrown out.
    private void DrawDebris(DrawingContext draw, Constellation group, Camera camera, double grow)
    {
        var random = new Random(5);
        for (var i = 0; i < 16; i++)
        {
            var (angle, reach) = (random.NextDouble() * Math.Tau, group.Reach * (0.3 + 0.75 * random.NextDouble()));
            var at = Place(camera, group.X + 1.1 * reach * Math.Cos(angle), group.Y + 0.8 * reach * Math.Sin(angle));
            draw.PushTransform(new MatrixTransform(Turned((2 + 5 * random.NextDouble()) * grow, 360 * random.NextDouble(), at)));
            draw.DrawGeometry(Palette.Solid(group.Spot.Hue, 0.12, 0.42 + 0.2 * random.NextDouble(), 0.9), null, Rocks[i % Rocks.Length]);
            draw.Pop();
        }
    }

    // A brass ring with a notch at each quarter, like the sight on a telescope.
    private void DrawPick(DrawingContext draw, Point at, double reach)
    {
        var r = reach + 6;
        draw.DrawEllipse(null, Line(Palette.Gold, 0.3, 5), at, r, r);
        draw.DrawEllipse(null, Line(Palette.Gold, 1, 1.8), at, r, r);
        foreach (var way in new Vector[] { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) }) draw.DrawLine(Line(Palette.Gold, 1, 1.8), at + way * (r - 3), at + way * (r + 6));
    }

    private void DrawNames(DrawingContext draw, StarChart chart, Camera camera, double grow, Star? sun)
    {
        // Names never go under the panels or on top of a star.
        var taken = new List<Rect>
        {
            new(0, 0, _covered.Left, ActualHeight),
            new(0, Math.Max(0, ActualHeight - _covered.Bottom), ActualWidth, _covered.Bottom),
        };
        foreach (var star in chart.Constellations.SelectMany(c => c.Stars))
        {
            var (at, size) = (Place(camera, star.X, star.Y), star.Size * grow);
            taken.Add(Around(at, star == sun ? SunReach(size) + 1 : 0.42 * size));
            if (star == sun) taken.AddRange(Planets.Select(p => Around(PlanetAt(p, at, SunReach(size)), p.Share * SunReach(size))));
        }

        foreach (var group in chart.Constellations.Where(c => c.Stars.Length > 1))
        {
            var name = _lettering.Of(group.Title, 15, true, 1, group.Spot.Hue);
            var bytes = _lettering.Of(group.Spot.SizeText, 15, false);
            var (w, h) = (name.Width + 8 + bytes.Width, name.Height);
            var stars = group.Stars.Select(s => (At: Place(camera, s.X, s.Y), Reach: 0.8 * s.Size * grow)).ToList();
            var (top, bottom, middle) = (stars.Min(s => s.At.Y - s.Reach) - h - 4, stars.Max(s => s.At.Y + s.Reach) + 4, (stars.Min(s => s.At.X) + stars.Max(s => s.At.X)) / 2);
            Rect[] places = [new(middle - w / 2, top, w, h), new(middle - w / 2, bottom, w, h), new(stars[0].At.X - w / 2, top, w, h), new(middle - w / 2, top - 16, w, h), new(middle - w / 2, bottom + 16, w, h)];
            if (Free(places, []) is not { } room) continue;
            Keep(group.Spot, room);
            Lettering.Write(draw, name, room.X, room.Y);
            Lettering.Write(draw, bytes, room.X + name.Width + 8, room.Y);
        }

        var rest = chart.Constellations.Where(c => (c.IsNamed || camera.Scale > 1.5) && !c.IsBin).SelectMany(c => c.Stars.Skip(c.Stars.Length > 1 ? 1 : 0).Select(s => (Group: c, Star: s)));
        foreach (var (group, star) in rest.OrderByDescending(s => s.Star == sun).ThenByDescending(s => s.Star.Size))
        {
            var isBig = star == sun || star.Size > 20;
            var name = _lettering.Of(star.Spot.Name, isBig ? 15 : 13, true);
            var bytes = _lettering.Of(star.Spot.SizeText, isBig ? 13 : 12, false);
            var (w, h, at) = (Math.Max(name.Width, bytes.Width), name.Height + bytes.Height - 2, Place(camera, star.X, star.Y));
            var away = star == sun ? SunReach(star.Size * grow) + 7 : 0.5 * star.Size * grow + 6;
            var corner = 0.55 * away;
            Rect[] places = [new(at.X + away, at.Y - h / 2, w, h), new(at.X - away - w, at.Y - h / 2, w, h), new(at.X - w / 2, at.Y + away, w, h), new(at.X - w / 2, at.Y - away - h, w, h),
                new(at.X + corner, at.Y + corner, w, h), new(at.X + corner, at.Y - corner - h, w, h), new(at.X - corner - w, at.Y + corner, w, h), new(at.X - corner - w, at.Y - corner - h, w, h)];
            var lines = group.Lines.Select(l => (Place(camera, group.Stars[l.From].X, group.Stars[l.From].Y), Place(camera, group.Stars[l.To].X, group.Stars[l.To].Y))).ToList();
            if ((Free(places, lines) ?? Free(places, [])) is not { } room) continue;
            Keep(star.Spot, room);
            var isLeft = room.Right < at.X;
            var isMiddle = !isLeft && room.X < at.X;
            Lettering.Write(draw, name, Left(name.Width), room.Y);
            Lettering.Write(draw, bytes, Left(bytes.Width), room.Y + name.Height - 2);

            double Left(double width) => isMiddle ? room.X + (w - width) / 2 : isLeft ? room.Right - width : room.X;
        }

        Rect? Free(Rect[] places, List<(Point From, Point To)> lines)
        {
            foreach (var place in places)
                if (place.Right < ActualWidth && place.Top > 0 && !taken.Exists(t => t.IntersectsWith(place)) && !lines.Exists(l => Touches(place, l.From, l.To))) return place;
            return null;
        }

        void Keep(Spot spot, Rect room)
        {
            taken.Add(room);
            _targets.Add(new(spot, room, new(), 0));
        }

        static Rect Around(Point at, double reach) => new(at.X - reach, at.Y - reach, 2 * reach, 2 * reach);
    }

    private static bool Touches(Rect box, Point from, Point to)
    {
        for (var i = 0; i <= 24; i++) if (box.Contains(from + (to - from) * (i / 24.0))) return true;
        return false;
    }

    private void DrawCard(DrawingContext draw, StarChart chart, Spot spot, Point at, double size)
    {
        var top = chart.Folder;
        while (top.Parent is { } parent) top = parent;
        var name = _lettering.Of(spot.Name, 14, true);
        var share = _lettering.Of($"{spot.SizeText}, {100.0 * spot.Bytes / Math.Max(1, top.TotalBytes):0.#}% of what's on {Words.Letter(top.Name)}", 13, false);
        var hint = _lettering.Of(spot.Folder is { HasInside: true } ? "Double-click to go in" : spot.File is null ? "Nothing big inside" : "Double-click to show the file", 12, false);
        var (w, h) = (Math.Max(name.Width, Math.Max(share.Width, hint.Width)) + 24, name.Height + share.Height + hint.Height + 18);
        var left = Math.Clamp(at.X - w / 2, 4, Math.Max(4, ActualWidth - w - 4));
        var y = at.Y + size + 14;
        if (y + h > ActualHeight - _covered.Bottom) y = at.Y - size - 14 - h;
        draw.DrawRoundedRectangle(Palette.Solid(222, 0.3, 0.15, 0.96), Line(212, 0.4, 1), new Rect(left, y, w, h), 10, 10);
        Lettering.Write(draw, name, left + 12, y + 8);
        Lettering.Write(draw, share, left + 12, y + 9 + name.Height);
        Lettering.Write(draw, hint, left + 12, y + 10 + name.Height + share.Height);
    }

    // ---- Paint ----

    private static Matrix Turned(double scale, double degrees, Point at)
    {
        var matrix = Matrix.Identity;
        matrix.Scale(scale, scale);
        matrix.Rotate(degrees);
        matrix.Translate(at.X, at.Y);
        return matrix;
    }

    private Pen Line(double hue, double alpha, double thickness)
    {
        var key = ((int)hue, (int)Math.Round(20 * alpha), (int)(10 * thickness));
        if (_pens.TryGetValue(key, out var known)) return known;
        var pen = new Pen(Palette.Solid(hue, 0.8, 0.72, alpha), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return _pens[key] = pen;
    }

    private Brush Glow(string kind, double hue, double alpha)
    {
        var key = (kind, (int)hue, (int)(10 * alpha));
        if (_brushes.TryGetValue(key, out var known)) return known;
        (double At, Color Colour)[] stops = kind switch
        {
            "halo" => [(0, C(0.9, 0.7, 0.55)), (0.25, C(0.9, 0.6, 0.24)), (0.6, C(0.9, 0.55, 0.06)), (1, C(0.9, 0.5, 0))],
            "ray" => [(0, C(1, 0.95, 0.85)), (0.4, C(0.95, 0.82, 0.5)), (1, C(0.9, 0.7, 0))],
            "star" => [(0, C(1, 1, 1)), (0.42, C(1, 0.96, 1)), (0.72, C(0.95, 0.78, 0.92)), (1, C(0.9, 0.62, 0))],
            "core" => [(0, C(1, 1, 1)), (0.45, C(1, 0.96, 0.9)), (1, C(1, 0.8, 0))],
            "sun" => [(0, C(1, 0.97, 1)), (0.3, C(0.95, 0.82, 1)), (0.7, C(0.85, 0.58, 1)), (1, C(0.8, 0.42, 1))],
            _ => [(0, C(0.35, 0.88, 1)), (0.55, C(0.3, 0.6, 1)), (1, C(0.4, 0.26, 1))],
        };
        var brush = new RadialGradientBrush();
        foreach (var (at, colour) in stops) brush.GradientStops.Add(new(colour, at));
        if (kind == "planet") brush.GradientOrigin = new(0.32, 0.28);
        brush.Freeze();
        return _brushes[key] = brush;

        Color C(double saturation, double lightness, double a) => Palette.Hsl(hue, saturation, lightness, a * alpha);
    }

    // Eight hair-thin rays, the four between them shorter, like a bright star through a telescope.
    private static Geometry MakeRays()
    {
        var rays = Geometry.Parse("F1 M0,-1 L0.035,0 L0,1 L-0.035,0Z M-1,0 L0,-0.035 L1,0 L0,0.035Z M-0.42,-0.42 L0.022,-0.022 L0.42,0.42 L-0.022,0.022Z M0.42,-0.42 L0.022,0.022 L-0.42,0.42 L-0.022,-0.022Z");
        rays.Freeze();
        return rays;
    }

    private static Geometry Rock(int seed)
    {
        var random = new Random(seed + 40);
        var points = Enumerable.Range(0, 7).Select(i => (Angle: i * Math.Tau / 7, Reach: 0.5 + 0.5 * random.NextDouble())).Select(p => new Point(p.Reach * Math.Cos(p.Angle), 0.6 * p.Reach * Math.Sin(p.Angle))).ToList();
        var rock = new PathGeometry([new PathFigure(points[0], points.Skip(1).Select(p => new LineSegment(p, false)), true)]);
        rock.Freeze();
        return rock;
    }
}
