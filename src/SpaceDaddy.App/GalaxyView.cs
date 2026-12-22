using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>
/// A drive as a galaxy you fly through. Every folder is a circle of radius 1 in its own coordinates, holding its own star system,
/// so you can zoom from the whole drive to one file without losing precision. The list beside it does the same job for keyboards and screen readers.
/// </summary>
public sealed class GalaxyView : FrameworkElement
{
    private const double FitShare = 0.98;
    private const double OpensAt = 55;
    private const double OpenBy = 125;
    private const double DustFrom = 110;
    private const double EasiestToHit = 8;
    private static readonly Typeface Regular = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Bold = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Geometry RingBack = HalfRing(SweepDirection.Clockwise);
    private static readonly Geometry RingFront = HalfRing(SweepDirection.Counterclockwise);

    private readonly record struct Camera(double X, double Y, double Scale);
    private readonly record struct Leg(Camera To, double Seconds);
    private readonly record struct Drawn(Spot Spot, double X, double Y, double R);
    private readonly record struct Label(string Name, string Size, double X, double Y, double R, bool IsTitle, double Alpha);
    private sealed record Written(Drawing Drawing, double Width, double Height);
    private enum Look { Glow, World, Star, Shell }

    private readonly Dictionary<FolderNode, StarSystem> _systems = [];
    private readonly Dictionary<(Look, int, int), Brush> _brushes = [];
    private readonly Dictionary<(int, int), Pen> _pens = [];
    private readonly Dictionary<(string, int, bool, int), Written> _texts = [];
    private readonly List<Drawn> _drawn = [];
    private readonly List<Label> _labels = [];
    private readonly Queue<Leg> _route = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private Thickness _covered;
    private FolderNode? _frame;
    private FolderNode? _told;
    private Camera _camera = new(0, 0, 1);
    private Camera _from;
    private Leg? _leg;
    private double _legStart;
    private double _lastTick;
    private (Point Anchor, double Scale)? _glide;
    private bool _ticking;
    private Point? _grabbed;
    private bool _dragged;
    private Drawn? _hover;
    private string? _picked;

    public GalaxyView()
    {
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

    /// <summary>You flew somewhere by zooming or dragging.</summary>
    public event Action<FolderNode>? Arrived;

    /// <summary>How hard you're flying: positive in, negative out, 0 at rest.</summary>
    public event Action<double>? Rushing;

    /// <summary>How much of each edge has panels over it. The galaxy still shows behind them, but centres itself in the clear part.</summary>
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

    /// <summary>The radius, in pixels, of a folder that fills the clear part.</summary>
    private double Fit { get; set; } = 1;

    private Point Middle => new((_covered.Left + ActualWidth - _covered.Right) / 2, (_covered.Top + ActualHeight - _covered.Bottom) / 2);

    private bool CanAnimate => IsVisible && SystemParameters.ClientAreaAnimation;

    /// <summary>Call after folders change, so everything is laid out again.</summary>
    public void Forget()
    {
        _systems.Clear();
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
        _told = folder;
        _glide = null;
        if (_frame is null || Top(_frame) != Top(folder))
        {
            _systems.Clear();
            Start(folder);
            return;
        }

        var before = _frame;
        var shared = Shared(_frame, folder);
        while (_frame != shared) if (!StepOut()) break;
        if (_frame != shared || PlaceIn(shared, folder) is not { } place)
        {
            Start(folder);
            return;
        }

        var goal = new Camera(place.X, place.Y, Fit / place.R);
        // Going sideways, pull back far enough to see both places first. That keeps you oriented.
        if (before != shared && folder != shared) Fly(new(new(0, 0, Fit), 0.42), new(goal, 0.55));
        else Fly(new Leg(goal, Math.Clamp(0.4 + 0.12 * Math.Abs(Math.Log(goal.Scale / _camera.Scale)), 0.4, 0.9)));
    }

    private void Start(FolderNode folder)
    {
        _frame = folder;
        _camera = new(0, 0, 0.25 * Fit);
        Fly(new Leg(new(0, 0, Fit), 0.9));
    }

    // ---- Places ----

    private StarSystem SystemOf(FolderNode folder) => _systems.TryGetValue(folder, out var known) ? known : _systems[folder] = StarSystem.Of(folder);

    private Body? BodyOf(FolderNode folder) => folder.Above is { } above ? Array.Find(SystemOf(above).Bodies, b => b.Spot.Folder == folder) : null;

    private static FolderNode Top(FolderNode folder)
    {
        while (folder.Parent is { } parent) folder = parent;
        return folder;
    }

    private static FolderNode Shared(FolderNode a, FolderNode b)
    {
        var above = new HashSet<FolderNode>();
        for (var n = a; n is not null; n = n.Above) above.Add(n);
        for (var n = b; n is not null; n = n.Above) if (above.Contains(n)) return n;
        return Top(a);
    }

    private Circle? PlaceIn(FolderNode outer, FolderNode folder)
    {
        var place = new Circle(0, 0, 1);
        for (var n = folder; n != outer; n = n.Above!)
        {
            if (BodyOf(n) is not { } body) return null;
            place = new(body.X + place.X * body.R, body.Y + place.Y * body.R, place.R * body.R);
        }
        return place;
    }

    private bool StepOut()
    {
        if (_frame?.Above is not { } above || BodyOf(_frame) is not { } body) return false;
        _camera = new(body.X + _camera.X * body.R, body.Y + _camera.Y * body.R, _camera.Scale / body.R);
        _frame = above;
        return true;
    }

    private void StepIn(Body body)
    {
        _camera = new((_camera.X - body.X) / body.R, (_camera.Y - body.Y) / body.R, _camera.Scale * body.R);
        _frame = body.Spot.Folder;
    }

    // Measures from whichever folder you're now in, which is also what the path and list show.
    private void FindFrame()
    {
        if (_frame is null) return;
        while (_frame.Above is not null && (_camera.Scale < 0.62 * Fit || Math.Sqrt(_camera.X * _camera.X + _camera.Y * _camera.Y) > 1.02) && StepOut()) { }
        while (Array.Find(SystemOf(_frame).Bodies, b => b.Spot.Folder is { HasInside: true } && b.R * _camera.Scale > 0.7 * Fit && Math.Sqrt((_camera.X - b.X) * (_camera.X - b.X) + (_camera.Y - b.Y) * (_camera.Y - b.Y)) < b.R) is { } body) StepIn(body);
    }

    // ---- Flying ----

    private void Fly(params Leg[] route)
    {
        _route.Clear();
        _leg = null;
        if (!CanAnimate)
        {
            _camera = route[^1].To;
            FindFrame();
            InvalidateVisual();
            return;
        }
        foreach (var leg in route) _route.Enqueue(leg);
        NextLeg();
        Tick(true);
    }

    private void NextLeg()
    {
        _from = _camera;
        _legStart = _clock.Elapsed.TotalSeconds;
        _leg = _route.TryDequeue(out var leg) ? leg : null;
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
        if (!_ticking) return;
        if (_leg is { } leg) _camera = _route.Count > 0 ? _route.Last().To : leg.To;
        _route.Clear();
        _leg = null;
        _glide = null;
        FindFrame();
        Tick(false);
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var passed = now - _lastTick;
        _lastTick = now;
        if (_leg is { } leg)
        {
            var u = Math.Min(1, (now - _legStart) / leg.Seconds);
            _camera = Between(_from, leg.To, u * u * (3 - 2 * u));
            Rushing?.Invoke(Math.Sin(Math.PI * u) * Math.Sign(leg.To.Scale - _from.Scale));
            if (u >= 1) NextLeg();
            if (_leg is null)
            {
                FindFrame();
                Tick(false);
            }
        }
        else if (_glide is { } glide)
        {
            var scale = _camera.Scale * Math.Pow(glide.Scale / _camera.Scale, 1 - Math.Exp(-14 * passed));
            var isThere = Math.Abs(Math.Log(glide.Scale / scale)) < 0.004;
            if (isThere) scale = glide.Scale;
            var keep = _camera.Scale / scale;
            _camera = new(glide.Anchor.X + (_camera.X - glide.Anchor.X) * keep, glide.Anchor.Y + (_camera.Y - glide.Anchor.Y) * keep, scale);
            if (isThere)
            {
                _glide = null;
                Tick(false);
                TellWhere();
            }
        }
        else Tick(false);
        InvalidateVisual();
    }

    // Keeps the goal moving steadily across the screen while the zoom changes, in both directions.
    private static Camera Between(Camera a, Camera b, double u)
    {
        var scale = a.Scale * Math.Pow(b.Scale / a.Scale, u);
        var (near, far, left) = b.Scale >= a.Scale ? (b, a, 1 - u) : (a, b, u);
        var share = far.Scale * left / scale;
        return new(near.X + (far.X - near.X) * share, near.Y + (far.Y - near.Y) * share, scale);
    }

    private void TellWhere()
    {
        FindFrame();
        if (_frame is null || _frame == _told) return;
        _told = _frame;
        Arrived?.Invoke(_frame);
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
        if (_dragged) TellWhere();
        _dragged = false;
    }

    protected override void OnMouseLeave(MouseEventArgs e) => Hover(null);

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Zoom(e.GetPosition(this), e.Delta);
        e.Handled = true;
    }

    public void Press(Point point, int clicks)
    {
        var hit = At(point)?.Spot;
        if (clicks == 1) Picked?.Invoke(hit);
        else if (clicks == 2 && hit is not null) Opened?.Invoke(hit);
    }

    public void Drag(Vector by)
    {
        Tick(false);
        _leg = null;
        _glide = null;
        _camera = _camera with { X = _camera.X - by.X / _camera.Scale, Y = _camera.Y - by.Y / _camera.Scale };
        InvalidateVisual();
    }

    /// <summary>Zooms towards the pointer, or away from it.</summary>
    public void Zoom(Point point, int delta)
    {
        if (_frame is null) return;
        if (_leg is not null)
        {
            _leg = null;
            _route.Clear();
            FindFrame();
        }

        var scale = (_glide?.Scale ?? _camera.Scale) * Math.Pow(1.32, delta / 120.0);
        if (delta > 0 && At(point) is { Spot.Folder: null or { HasInside: false } } end && end.R > 0.5 * Fit) return;
        if (delta > 0 && scale > 60 * Fit) return;
        var whole = scale;
        for (var n = _frame; BodyOf(n) is { } body; n = n.Above!) whole /= body.R;
        if (whole < 0.5 * Fit) scale *= 0.5 * Fit / whole;

        var anchor = new Point(_camera.X + (point.X - Middle.X) / _camera.Scale, _camera.Y + (point.Y - Middle.Y) / _camera.Scale);
        _glide = (anchor, scale);
        if (CanAnimate)
        {
            Tick(true);
            return;
        }
        var keep = _camera.Scale / scale;
        _camera = new(anchor.X + (_camera.X - anchor.X) * keep, anchor.Y + (_camera.Y - anchor.Y) * keep, scale);
        _glide = null;
        TellWhere();
        InvalidateVisual();
    }

    private Drawn? At(Point point)
    {
        for (var i = _drawn.Count - 1; i >= 0; i--)
        {
            var d = _drawn[i];
            var r = Math.Max(d.R, EasiestToHit);
            if ((point.X - d.X) * (point.X - d.X) + (point.Y - d.Y) * (point.Y - d.Y) <= r * r) return d;
        }
        return null;
    }

    private void Hover(Drawn? drawn)
    {
        if (drawn?.Spot == _hover?.Spot) return;
        _hover = drawn;
        Cursor = drawn is null ? null : Cursors.Hand;
        Hovered?.Invoke(drawn?.Spot);
        InvalidateVisual();
    }

    // ---- Drawing ----

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Refit();
    }

    // Keeps showing the same places when the room for them changes, even halfway through a flight.
    private void Refit()
    {
        // While it's hidden or squashed flat there's no real size, so the last good one stands until it's back.
        var fit = Math.Min(ActualWidth - _covered.Left - _covered.Right, ActualHeight - _covered.Top - _covered.Bottom) / 2 * FitShare;
        if (fit < 1 || Visibility != Visibility.Visible) return;
        var change = fit / Fit;
        Fit = fit;
        _camera = Resized(_camera);
        _from = Resized(_from);
        if (_leg is { } leg) _leg = leg with { To = Resized(leg.To) };
        for (var i = _route.Count; i > 0; i--) _route.Enqueue(_route.Dequeue() is var next ? next with { To = Resized(next.To) } : default);
        if (_glide is { } glide) _glide = (glide.Anchor, glide.Scale * change);
        InvalidateVisual();

        Camera Resized(Camera camera) => camera with { Scale = camera.Scale * change };
    }

    protected override void OnRender(DrawingContext draw)
    {
        draw.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        _drawn.Clear();
        _labels.Clear();
        if (_frame is null || ActualWidth < 20 || ActualHeight < 20) return;

        // From the folder you're in, work out where everything around it sits, then draw from the outside in.
        var here = new Circle(Middle.X - _camera.X * _camera.Scale, Middle.Y - _camera.Y * _camera.Scale, _camera.Scale);
        var around = new Stack<(FolderNode Folder, Circle Place, FolderNode? Inner)>();
        around.Push((_frame, here, null));
        for (var n = _frame; BodyOf(n) is { } body; n = n.Above!)
        {
            var r = here.R / body.R;
            here = new(here.X - body.X * r, here.Y - body.Y * r, r);
            around.Push((n.Above!, here, n));
        }
        foreach (var (folder, place, inner) in around)
        {
            // The folders around you only tint the sky. At full strength they pile up and drown the names.
            if (folder.Above is not null) DrawShell(draw, Hues.Of(folder), place, folder == _frame ? 1 : 0.3);
            DrawInside(draw, folder, place, 1, inner);
        }

        if (_picked is not null && _drawn.FindLastIndex(d => d.Spot.Path is { } path && Spot.IsAtOrInside(_picked, path)) is >= 0 and var i) Outline(draw, _drawn[i], 1, 2.5);
        if (_hover is { } hover && _drawn.FindIndex(d => d.Spot == hover.Spot) is >= 0 and var h) Outline(draw, _drawn[h], 0.6, 1.5);
        DrawLabels(draw);
    }

    private void DrawInside(DrawingContext draw, FolderNode folder, Circle place, double alpha, FolderNode? skip)
    {
        var system = SystemOf(folder);
        if (place.R > DustFrom && place.R < 6 * Fit)
        {
            var dust = Palette.Solid(Hues.Of(folder), 0.6, 0.85, 0.5 * alpha * Math.Min(1, (place.R - DustFrom) / 80));
            for (var i = 0; i < system.Dust.Length; i++)
            {
                var size = 1 + i % 3 * 0.5;
                draw.DrawRectangle(dust, null, new Rect(place.X + system.Dust[i].X * place.R, place.Y + system.Dust[i].Y * place.R, size, size));
            }
        }

        // Once you're deep inside one world, its neighbours step back.
        var step = Math.Clamp((place.R / Fit - 1.3) / 1.2, 0, 1);
        foreach (var body in system.Bodies)
        {
            if (body.Spot.Folder is { } f && f == skip) continue;
            var r = body.R * place.R;
            var focus = Math.Clamp(r / Fit * 3 - 0.5, 0, 1);
            DrawBody(draw, body, new(place.X + body.X * place.R, place.Y + body.Y * place.R, r), alpha * (1 - 0.65 * step * (1 - focus)));
        }
    }

    private void DrawBody(DrawingContext draw, Body body, Circle at, double alpha)
    {
        if (at.R < 0.6 || at.X + 1.6 * at.R < 0 || at.Y + 1.6 * at.R < 0 || at.X - 1.6 * at.R > ActualWidth || at.Y - 1.6 * at.R > ActualHeight) return;
        var centre = new Point(at.X, at.Y);
        _drawn.Add(new(body.Spot, at.X, at.Y, at.R));
        if (at.R < 3)
        {
            draw.DrawEllipse(Palette.Solid(body.Spot.Hue, 0.8, 0.75, alpha), null, centre, at.R, at.R);
            return;
        }

        var folder = body.Spot.Folder is { HasInside: true } f ? f : null;
        var open = folder is null ? 0 : Math.Clamp((at.R - OpensAt) / (OpenBy - OpensAt), 0, 1);
        if (open < 1)
        {
            var solid = alpha * (1 - open);
            var isRinged = folder is not null && at.R > 9;
            if (isRinged) Ring(draw, RingBack, body.Spot.Hue, at, solid);
            draw.DrawEllipse(Paint(Look.Glow, body.Spot.Hue, solid), null, centre, 1.6 * at.R, 1.6 * at.R);
            draw.DrawEllipse(Paint(body.Spot.File is null ? Look.World : Look.Star, body.Spot.Hue, solid), null, centre, at.R, at.R);
            if (isRinged) Ring(draw, RingFront, body.Spot.Hue, at, solid);
        }
        if (folder is not null && open > 0)
        {
            DrawShell(draw, body.Spot.Hue, at, alpha * open);
            DrawInside(draw, folder, at, alpha * open, null);
        }
        if (at.R >= 11 && alpha > 0.5) _labels.Add(new(body.Spot.Name, body.Spot.SizeText, at.X, at.Y, at.R, open > 0.5, alpha));
    }

    private void DrawShell(DrawingContext draw, double hue, Circle at, double alpha)
    {
        if (at.R > 4 * Math.Max(ActualWidth, ActualHeight)) return;
        draw.DrawEllipse(Paint(Look.Shell, hue, alpha), Rim(hue, alpha), new(at.X, at.Y), at.R, at.R);
    }

    private void Ring(DrawingContext draw, Geometry half, double hue, Circle at, double alpha)
    {
        draw.PushTransform(new MatrixTransform(at.R, 0, 0, at.R, at.X, at.Y));
        draw.DrawGeometry(Palette.Solid(hue, 0.75, 0.8, 0.7 * alpha), null, half);
        draw.Pop();
    }

    private static void Outline(DrawingContext draw, Drawn d, double alpha, double thickness) =>
        draw.DrawEllipse(null, new Pen(Palette.Solid(0, 0, 1, alpha), thickness), new(d.X, d.Y), Math.Max(d.R, 4) + 4, Math.Max(d.R, 4) + 4);

    private void DrawLabels(DrawingContext draw)
    {
        // Names never go under the panels, where they'd tangle with the words on top.
        var taken = new List<Rect>
        {
            new(0, 0, _covered.Left, ActualHeight),
            new(0, Math.Max(0, ActualHeight - _covered.Bottom), ActualWidth, _covered.Bottom),
        };
        foreach (var label in _labels.OrderByDescending(l => l.R))
        {
            if (label.IsTitle && label.R > 0.8 * Fit) continue;
            var size = label.R > 110 ? 16 : label.R > 45 ? 14 : 12;
            var name = Text(label.Name, size, true, label.Alpha);
            var bytes = Text(label.Size, Math.Min(size, 13), false, label.Alpha);
            var (w, h) = (Math.Max(name.Width, bytes.Width), name.Height + bytes.Height);
            var isInside = !label.IsTitle && label.R > 24 && w < 1.8 * label.R;
            var above = label.Y - label.R - h - 2;
            double[] tops = label.IsTitle ? [above] : isInside ? [label.Y - h / 2, label.Y - 0.7 * label.R, label.Y + 0.7 * label.R - h] : label.R > 24 ? [label.Y - h / 2, label.Y + label.R + 3, above] : [label.Y + label.R + 3, above];
            var room = tops.Select(t => new Rect(label.X - w / 2 - 2, t, w + 4, h)).FirstOrDefault(b => !taken.Exists(t => t.IntersectsWith(b)), Rect.Empty);
            if (room.IsEmpty) continue;
            taken.Add(room);
            var top = room.Top;
            Write(draw, name, label.X, top);
            Write(draw, bytes, label.X, top + name.Height);
        }
    }

    private static void Write(DrawingContext draw, Written text, double centre, double top)
    {
        draw.PushTransform(new TranslateTransform(centre - text.Width / 2, top));
        draw.DrawDrawing(text.Drawing);
        draw.Pop();
    }

    // Kept ready-made with a dark edge, because working that out for every label on every frame would make flying stutter.
    private Written Text(string text, int size, bool isBold, double alpha)
    {
        var level = (int)Math.Ceiling(4 * alpha);
        if (_texts.TryGetValue((text, size, isBold, level), out var known)) return known;
        if (_texts.Count > 2000) _texts.Clear();

        var words = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, isBold ? Bold : Regular, size,
            Palette.Solid(230, 0.6, isBold ? 0.98 : 0.86, level / 4.0), VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = 190, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        var drawing = new DrawingGroup();
        using (var draw = drawing.Open())
        {
            draw.DrawGeometry(null, new Pen(Palette.Solid(232, 0.5, 0.04, 0.75), 3) { LineJoin = PenLineJoin.Round }, words.BuildGeometry(new Point()));
            draw.DrawText(words, new Point());
        }
        drawing.Freeze();
        return _texts[(text, size, isBold, level)] = new(drawing, words.Width, words.Height);
    }

    private Pen Rim(double hue, double alpha)
    {
        var key = ((int)hue, (int)(10 * alpha));
        if (_pens.TryGetValue(key, out var known)) return known;
        var pen = new Pen(Palette.Solid(hue, 0.8, 0.75, 0.45 * alpha), 1.2);
        pen.Freeze();
        return _pens[key] = pen;
    }

    private Brush Paint(Look look, double hue, double alpha)
    {
        var key = (look, (int)hue, (int)Math.Round(12 * alpha));
        if (_brushes.TryGetValue(key, out var known)) return known;
        alpha = key.Item3 / 12.0;
        var brush = new RadialGradientBrush();
        (double At, Color Colour)[] stops = look switch
        {
            Look.Glow => [(0.5, C(0.9, 0.6, 0.38)), (0.72, C(0.9, 0.55, 0.12)), (1, C(0.9, 0.5, 0))],
            Look.World => [(0, C(0.9, 0.78, 1)), (0.4, C(0.72, 0.5, 1)), (1, C(0.7, 0.17, 1))],
            Look.Star => [(0, C(1, 0.97, 1)), (0.35, C(0.75, 0.72, 1)), (1, C(0.6, 0.34, 1))],
            _ => [(0, C(0.9, 0.75, 0.34)), (0.2, C(0.8, 0.55, 0.15)), (0.75, C(0.7, 0.45, 0.07)), (1, C(0.8, 0.6, 0.2))],
        };
        foreach (var (at, colour) in stops) brush.GradientStops.Add(new(colour, at));
        if (look is Look.World or Look.Star) brush.GradientOrigin = new(0.34, 0.28);
        brush.Freeze();
        return _brushes[key] = brush;

        Color C(double saturation, double lightness, double a) => Palette.Hsl(hue, saturation, lightness, a * alpha);
    }

    // Half of a tilted, Saturn-style ring for a world of radius 1. It marks folders you can go into.
    private static Geometry HalfRing(SweepDirection sweep)
    {
        var back = sweep == SweepDirection.Clockwise;
        var figure = new PathFigure { StartPoint = new(-1.5, 0), IsClosed = true };
        figure.Segments.Add(new ArcSegment(new(1.5, 0), new(1.5, 0.42), 0, false, sweep, false));
        figure.Segments.Add(new LineSegment(new(1.32, 0), false));
        figure.Segments.Add(new ArcSegment(new(-1.32, 0), new(1.32, 0.33), 0, false, back ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, false));
        var ring = new PathGeometry([figure]) { Transform = new RotateTransform(-18) };
        ring.Freeze();
        return ring;
    }
}
