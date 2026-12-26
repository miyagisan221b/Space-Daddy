using System.IO;
using System.Text.Json;
using System.Windows;

namespace SpaceDaddy.App;

/// <summary>Where the window was and what it showed, so it opens the way you left it.</summary>
public sealed record Place(double Left, double Top, double Width, double Height, bool IsFull, string? View, string? Folder, bool IsSystem = false)
{
    private static string UsualFile => Path.Combine(Settings.Home, "window.json");

    /// <summary>Null when there is none, or it makes no sense.</summary>
    public static Place? Load(string? file = null)
    {
        file ??= UsualFile;
        try
        {
            return File.Exists(file) && JsonSerializer.Deserialize<Place>(File.ReadAllText(file)) is { Width: > 0, Height: > 0 } saved ? saved : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Only costs a window in the usual spot.
            Trouble.Write(e);
            return null;
        }
    }

    public void Save(string? file = null)
    {
        try
        {
            File.WriteAllText(file ?? UsualFile, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Saved while closing, so there's no one left to tell.
            Trouble.Write(e);
        }
    }

    /// <summary>The same spot, moved and shrunk as needed. The screen it was on may be gone.</summary>
    public Rect Within(Rect screens)
    {
        var width = Math.Min(Width, screens.Width);
        var height = Math.Min(Height, screens.Height);
        return new(Math.Clamp(Left, screens.Left, screens.Right - width), Math.Clamp(Top, screens.Top, screens.Bottom - height), width, height);
    }
}
