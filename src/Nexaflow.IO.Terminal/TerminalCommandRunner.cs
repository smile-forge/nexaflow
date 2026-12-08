namespace Nexaflow.IO.Terminal;

/// <summary>What became of a command run for the assistant, as far as anyone can tell.</summary>
public enum TerminalRunState
{
    /// <summary>It ran and the shell is back at its prompt.</summary>
    Finished,

    /// <summary>It is running and has printed nothing yet.</summary>
    NoOutputYet,

    /// <summary>It is running, printing as it goes, and will come back to the prompt on its own.</summary>
    StillRunning,

    /// <summary>It is a service or a server: it runs until it is stopped and never comes back to the prompt.</summary>
    LongRunning,

    /// <summary>It stopped to ask for input.</summary>
    WaitingForInput,
}

/// <summary>
/// A command run for the assistant and what became of it: its <see cref="State"/>, what it printed (<see cref="Output"/>, the screen when
/// <see cref="FullScreen"/>), and how long it took. One that is <see cref="TerminalRunState.NoOutputYet"/> or
/// <see cref="TerminalRunState.StillRunning"/> carries the <see cref="Watch"/> it is followed under, to its end
/// (<see cref="TerminalCommandRunner.WatchToEndAsync"/>).
/// </summary>
public sealed record TerminalRunOutcome(TerminalRunState State, string Command, string Output, bool FullScreen, TimeSpan Elapsed,
                                        CancellationToken Watch = default)
{
    /// <summary>Whether it is left running, to be watched to its end.</summary>
    public bool IsHandedOff => State is TerminalRunState.NoOutputYet or TerminalRunState.StillRunning;
}

/// <summary>Says what kind of process a command that has printed <c>output</c> but not come back to the prompt is:
/// <see cref="TerminalRunState.StillRunning"/>, <see cref="TerminalRunState.LongRunning"/> or
/// <see cref="TerminalRunState.WaitingForInput"/>.</summary>
public delegate Task<TerminalRunState> TerminalRunJudge(string command, string output, CancellationToken ct);

/// <summary>
/// Runs commands in a <see cref="TerminalSession"/> for the assistant and says what became of them, without ever waiting for a command
/// to finish. A command that comes back to the prompt quickly is <see cref="TerminalRunState.Finished"/>, with all it printed; one that
/// does not is judged — still finishing, a server that never returns, or waiting for input — and one still finishing is watched to its
/// end in the background, the checks backing off while it is quiet. The person typing in the console, a newer command, or the terminal
/// closing ends a watch (<see cref="StopWatch"/>).
/// </summary>
/// <param name="session">The shell the commands run in.</param>
/// <param name="judge">What kind of process a command that has not returned is — a model's call.</param>
/// <param name="firstCheck">How long a watch first waits before looking again; it doubles while nothing changes.</param>
/// <param name="longestCheck">The longest a watch waits between looks.</param>
public sealed class TerminalCommandRunner(TerminalSession session, TerminalRunJudge judge, Func<TimeSpan> firstCheck, Func<TimeSpan> longestCheck)
{
    // Bounds only the call that runs the command, never the command.
    private static readonly TimeSpan FirstAnswer = TimeSpan.FromSeconds(8);

    // New output in a watch is let settle this long before it is judged again.
    private static readonly TimeSpan SettleAfterOutput = TimeSpan.FromMilliseconds(2500);

    private readonly Lock _gate = new();
    private CancellationTokenSource? _watch;
    private DateTime _started;

    /// <summary>The command being watched, if one is.</summary>
    public string? Watching { get; private set; }

    /// <summary>When the watched command was run.</summary>
    public DateTime WatchedSince => _started;

    /// <summary>What the watched command has printed by the last look.</summary>
    public string? WatchedOutput { get; private set; }

    /// <summary>
    /// Runs <paramref name="command"/> and says what became of it by the time the display settled. A command left running — with no output
    /// yet, or still finishing — is watched from now on, under the outcome's <see cref="TerminalRunOutcome.Watch"/>.
    /// </summary>
    public async Task<TerminalRunOutcome> RunAsync(string command, CancellationToken ct)
    {
        // One capture and one watch at a time: the newest command's.
        StopWatch();
        var began = DateTime.Now;

        var (settled, capture) = await session.RunCapturedAsync(command, FirstAnswer, ct);
        if (settled)
            return new TerminalRunOutcome(TerminalRunState.Finished, command, capture.FullScreen ? capture.Screen : capture.Plain,
                                          capture.FullScreen, DateTime.Now - began);

        var output = capture.Printed;
        if (string.IsNullOrWhiteSpace(output))
            return Watched(command, null, TerminalRunState.NoOutputYet, began);

        return await judge(command, output, ct) switch
        {
            TerminalRunState.WaitingForInput => new TerminalRunOutcome(TerminalRunState.WaitingForInput, command, output, false, DateTime.Now - began),
            TerminalRunState.LongRunning     => new TerminalRunOutcome(TerminalRunState.LongRunning, command, output, false, DateTime.Now - began),
            _                                => Watched(command, output, TerminalRunState.StillRunning, began),
        };
    }

    /// <summary>
    /// Follows a command left running to its end: until it is back at the prompt (<see cref="TerminalRunState.Finished"/>, with what it
    /// printed) or stops to ask for input. Throws <see cref="OperationCanceledException"/> when the watch is ended — the person typed, a
    /// newer command ran, the terminal closed — or <paramref name="stopped"/> is.
    /// </summary>
    public async Task<TerminalRunOutcome> WatchToEndAsync(TerminalRunOutcome running, CancellationToken stopped)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(running.Watch, stopped);
        var ct       = either.Token;
        var first    = Max(TimeSpan.FromSeconds(1), firstCheck());
        var longest  = Max(first, longestCheck());
        var interval = first;
        var lastSeen = string.Empty;
        try
        {
            while (true)
            {
                await Task.Delay(interval, ct);

                var seen = await session.ReadCaptureAsync();
                WatchedOutput = seen.Printed;
                if (seen.AtPrompt) return Finished(running, seen);

                if (Signature(seen) == lastSeen)
                {
                    interval = Min(interval * 2, longest);   // quiet: look less often
                    continue;
                }

                // New output: let the burst settle, then judge again what kind of process this now is.
                await Task.Delay(SettleAfterOutput, ct);
                var settled = await session.ReadCaptureAsync();
                WatchedOutput = settled.Printed;
                lastSeen      = Signature(settled);
                if (settled.AtPrompt) return Finished(running, settled);

                if (!string.IsNullOrWhiteSpace(settled.Printed)
                    && await judge(running.Command, settled.Printed, ct) == TerminalRunState.WaitingForInput)
                    return new TerminalRunOutcome(TerminalRunState.WaitingForInput, running.Command, settled.Printed, false, DateTime.Now - _started);

                interval = first;   // something is happening: look again soon
            }
        }
        finally
        {
            // Only the watch still current: a newer command's has already set its own.
            lock (_gate)
                if (_watch is { } current && current.Token == running.Watch) Forget();
        }
    }

    /// <summary>Ends any watch — the person typed into the console, or interrupted it, or a newer command superseded it.</summary>
    public void StopWatch()
    {
        lock (_gate)
        {
            _watch?.Cancel();
            _watch = null;
            Forget();
        }
    }

    private TerminalRunOutcome Watched(string command, string? output, TerminalRunState state, DateTime began)
    {
        CancellationToken token;
        lock (_gate)
        {
            _watch?.Cancel();
            _watch        = new CancellationTokenSource();
            token         = _watch.Token;
            _started      = began;
            Watching      = command;
            WatchedOutput = output;
        }
        return new TerminalRunOutcome(state, command, output ?? string.Empty, false, DateTime.Now - began, token);
    }

    private TerminalRunOutcome Finished(TerminalRunOutcome running, TerminalCapture seen)
        => new(TerminalRunState.Finished, running.Command, seen.FullScreen ? seen.Screen : seen.Plain, seen.FullScreen, DateTime.Now - _started);

    private void Forget()
    {
        Watching      = null;
        WatchedOutput = null;
    }

    private static string Signature(TerminalCapture capture) => $"{capture.Plain}{capture.Screen}{capture.AtPrompt}";

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}
