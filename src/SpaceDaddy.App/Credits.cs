namespace SpaceDaddy.App;

/// <summary>Who made this, and where to find them. The name and links are only here and in the README.</summary>
internal static class Credits
{
    public static string Maker => "D20 Studios";
    public static string Site => "https://d20studios.com.au/";

    public static IReadOnlyList<string> Roles => ["Coded by Opus 5.6", "Art by Nanobanana 3", $"QA by Danny Summers at {Maker}"];

    /// <summary>Empty hides the coffee button.</summary>
    public static string Coffee => "https://ko-fi.com/d20studios";
}
