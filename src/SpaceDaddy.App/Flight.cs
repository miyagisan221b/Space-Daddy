using System.Windows;

namespace SpaceDaddy.App;

/// <summary>What the eye sees: a point on the chart lands on the screen at Shift plus the point times Scale, from the middle.</summary>
internal readonly record struct Camera(Vector Shift, double Scale)
{
    public static Camera Home { get; } = new(new(), 1);

    public static Camera Showing(Vector point, Vector at, double scale) => new(at - point * scale, scale);

    /// <summary>Changes the zoom while whatever is under the anchor stays under it.</summary>
    public Camera ZoomedAround(Vector anchor, double scale) => Showing((anchor - Shift) / Scale, anchor, scale);
}

/// <summary>One point sliding across the screen while the zoom changes around it.</summary>
internal readonly record struct Slide(Vector Point, Vector From, Vector To, double ScaleFrom, double ScaleTo)
{
    public Camera At(double u) => Camera.Showing(Point, From + (To - From) * u, ScaleFrom * Math.Pow(ScaleTo / ScaleFrom, u));
}
