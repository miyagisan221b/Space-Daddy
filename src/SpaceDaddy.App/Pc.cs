using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>Which PC a drive is in. This one has no name of its own.</summary>
public static class Pc
{
    public const string This = "";

    public static string Of(string? path) => OtherPc.Is(path) ? OtherPc.NameOf(path!).ToLowerInvariant() : This;

    public static string Name(string pc) => pc == This ? "This PC" : pc;

    public static string Count(int drives) => drives == 1 ? "1 drive" : $"{drives} drives";
}
