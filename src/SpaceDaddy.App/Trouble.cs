using System.IO;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>Where unexpected problems get written down, and how to talk about them.</summary>
public static class Trouble
{
    private const long LongEnough = 1024 * 1024;
    private const int DiskFull = unchecked((int)0x80070070);

    public static string File { get; } = Path.Combine(Settings.Home, "errors.log");

    public static void Write(Exception problem)
    {
        try
        {
            if (System.IO.File.Exists(File) && new FileInfo(File).Length > LongEnough) System.IO.File.Delete(File);
            System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm} {problem}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Most likely the disk is full. There's nowhere left to write it, and the message on screen still shows.
        }
    }

    public static string Describe(Exception problem) => problem switch
    {
        IOException { HResult: DiskFull } => "The drive is too full to save that.",
        OtherPcException => problem.Message,
        UnauthorizedAccessException => "Windows wouldn't allow that.",
        _ => "That didn't work. Space Daddy is still running, so you can try it again.",
    };

    /// <summary>Starts something without waiting for it. If it fails, the app hears about it.</summary>
    public static async void Go(this Task task) => await task;
}

/// <summary>Notices when problems come so fast that carrying on makes no sense, such as one on every frame.</summary>
public sealed class ProblemCounter(int most, TimeSpan within)
{
    private readonly Queue<DateTime> _seen = new();

    public bool IsTooMany(DateTime now)
    {
        _seen.Enqueue(now);
        while (now - _seen.Peek() > within) _seen.Dequeue();
        return _seen.Count > most;
    }
}
