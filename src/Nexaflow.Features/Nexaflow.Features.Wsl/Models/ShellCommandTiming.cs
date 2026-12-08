namespace Nexaflow.Features.Wsl.Models;

/// <summary>A command that ran in the shell, and how it ended.</summary>
/// <param name="Command">The command line, as history keeps it.</param>
/// <param name="Took">How long it ran.</param>
/// <param name="ExitCode">What the shell said it ended with; null when it did not say.</param>
internal sealed record FinishedCommand(string Command, TimeSpan Took, int? ExitCode)
{
    /// <summary>Whether it ended in failure, as the shell reported it.</summary>
    public bool Failed => ExitCode is not (null or 0);
}

/// <summary>
/// Which command the shell is running and since when: begun when a line is run, ended when the shell's prompt is back. What the page
/// shows while a command runs out of sight, and tells once it ends, is read from here.
/// </summary>
internal sealed class ShellCommandTiming(Func<DateTime> clock)
{
    /// <summary>The command running now; null at a prompt.</summary>
    public string? Running { get; private set; }

    /// <summary>When the running command began.</summary>
    public DateTime Since { get; private set; }

    /// <summary>How long the running command has been running; zero at a prompt.</summary>
    public TimeSpan Elapsed => Running is null ? TimeSpan.Zero : clock() - Since;

    /// <summary><paramref name="command"/> was run.</summary>
    public void Began(string command)
    {
        Running = command;
        Since   = clock();
    }

    /// <summary>The prompt is back: the command that was running, as it ended; null when none was.</summary>
    public FinishedCommand? Ended(int? exitCode)
    {
        if (Running is not { } command) return null;
        Running = null;
        return new FinishedCommand(command, clock() - Since, exitCode);
    }
}
