using System.Windows;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>A picture of a drive you can move around in. The star chart and the galaxy are the two there are.</summary>
public interface ISkyMap
{
    event Action<Spot?>? Picked;
    event Action<Spot>? Opened;
    event Action<Spot?>? Hovered;

    /// <summary>You got somewhere by zooming or dragging.</summary>
    event Action<FolderNode>? Arrived;

    /// <summary>You zoomed out past the whole drive.</summary>
    event Action? LeftDrive;

    /// <summary>How hard you're flying: positive in, negative out, 0 at rest.</summary>
    event Action<double>? Rushing;

    /// <summary>How much of each edge has panels over it.</summary>
    Thickness Covered { get; set; }

    /// <summary>Call after folders change, so everything is laid out again.</summary>
    void Forget();

    void Pick(string? path);

    void GoTo(FolderNode folder);
}
