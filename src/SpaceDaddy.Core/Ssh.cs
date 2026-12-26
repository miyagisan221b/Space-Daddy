using System.ComponentModel;
using System.Diagnostics;

namespace SpaceDaddy.Core;

/// <summary>Something about another PC went wrong. The message is in plain words, ready to show.</summary>
/// <param name="isOff">It didn't answer at all, most likely because it's off or asleep.</param>
public sealed class OtherPcException(string message, bool isOff = false) : IOException(message)
{
    public bool IsOff { get; } = isOff;

    public static OtherPcException NoAnswer(string pc) => new($"{pc} isn't answering. It may be off or asleep.", true);

    public static OtherPcException NotLinux(string pc) => new($"{pc} answered, but not the way a Linux PC does. Only Linux PCs work for now.");
}

/// <summary>
/// Asks another PC something, using the SSH that comes with Windows and whatever keys and names it's already set up with.
/// It never asks for a password, and never accepts a PC it hasn't met before.
/// </summary>
public static class Ssh
{
    private const int CouldNotConnect = 255;
    private static readonly string Program = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
    private static readonly string[] Options = ["-T", "-C", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10", "-o", "ServerAliveInterval=15", "-o", "ServerAliveCountMax=4", "--"];

    /// <param name="read">Reads the whole answer.</param>
    /// <exception cref="OtherPcException">It can't be reached, or wouldn't let us in.</exception>
    public static async Task<T> AskAsync<T>(string pc, string command, Func<Stream, CancellationToken, Task<T>> read, CancellationToken cancel)
    {
        if (!OtherPc.IsName(pc)) throw new OtherPcException("That doesn't look like a PC's name.");
        cancel.ThrowIfCancellationRequested();
        using var process = Begin(pc, command);
        using var stop = cancel.Register(() => End(process));
        var complaint = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            process.StandardInput.Close();
            T? result = default;
            Exception? problem = null;
            try
            {
                result = await read(process.StandardOutput.BaseStream, cancel).ConfigureAwait(false);
            }
            catch (IOException e)
            {
                // If the connection is what failed, SSH explains it better.
                problem = e;
            }
            if (problem is null or OtherPcException) await process.WaitForExitAsync(cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            if (process.HasExited && process.ExitCode == CouldNotConnect) throw Explain(pc, await complaint.ConfigureAwait(false));
            if (problem is not null) throw problem;
            return result!;
        }
        finally
        {
            End(process);
            // Nobody reads this after a Stop, and a failure nobody looks at would end up in the error log.
            _ = complaint.ContinueWith(c => c.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }

    internal static OtherPcException Explain(string pc, string complaint)
    {
        if (Says("Host key verification failed")) return new($"This PC hasn't met {pc} before, or it has changed. Run ssh {pc} in a terminal once to sort that out, then try again.");
        if (Says("Permission denied") || Says("Too many authentication failures")) return new($"{pc} wouldn't let you in. It needs an SSH key, so that ssh {pc} works in a terminal without a password.");
        return Says("Could not resolve") ? new($"There's no PC called {pc} on your network right now.", true) : OtherPcException.NoAnswer(pc);

        bool Says(string words) => complaint.Contains(words, StringComparison.OrdinalIgnoreCase);
    }

    private static Process Begin(string pc, string command)
    {
        var start = new ProcessStartInfo(Program, [.. Options, pc, command]) { CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        try
        {
            return Process.Start(start) ?? throw new Win32Exception();
        }
        catch (Win32Exception)
        {
            throw new OtherPcException("This needs the OpenSSH Client that comes with Windows. Turn it on under Optional features in Windows Settings.");
        }
    }

    private static void End(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            // It finished by itself in the meantime.
        }
    }
}
