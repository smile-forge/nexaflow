namespace Nexaflow.IO.Terminal;

/// <summary>What a command the assistant ran in a terminal comes back as: a line for the person, and what the model reads.</summary>
/// <param name="Summary">The short line shown where the run is listed.</param>
/// <param name="ModelText">What the model is given of the run.</param>
public sealed record TerminalRunReport(string Summary, string ModelText);

/// <summary>
/// The words a terminal page gives the assistant about its shell, whichever shell that is: what it is told of the terminal with every
/// request, how its <c>run_command</c> tool is described, how a command it ran is reported back in each state the
/// <see cref="TerminalCommandRunner"/> leaves it in, and the question the Disambiguation model is put when a command has printed but not
/// returned. The shell's own words — where it is, what it is — come from the session's dialect, so a cmd page and a distro's page say
/// the same things each in its own terms; what a page shows the person, in their language, is the page's.
/// </summary>
public static class TerminalAssistantText
{
    /// <summary>The name of the tool that runs a command line in the page's shell.</summary>
    public const string RunCommandTool = "run_command";

    /// <summary>The tool's one parameter: the command line.</summary>
    public const string CommandParameter = "command";

    /// <summary>How the tool's parameter is described to the model.</summary>
    public const string CommandParameterDescription = "The exact command line to run.";

    /// <summary>What the assistant is told of the terminal with every request: where the shell is and what it runs, and a command it ran
    /// that has not returned yet, with what it has said so far.</summary>
    public static string Context(TerminalSession session, TerminalCommandRunner runner)
    {
        var context = $"Terminal: '{session.Dialect.DescribeFolder(session.CurrentFolder)}', running {session.Dialect.Description}.";
        if (session.HasEnded) return context + " Its shell has ended, so nothing can be run in it.";
        if (runner.Watching is not { } watching) return context;

        return context + $" A command `{watching}` you ran {DescribeElapsed(DateTime.Now - runner.WatchedSince)} ago is " +
               "still running and hasn't returned." +
               (string.IsNullOrWhiteSpace(runner.WatchedOutput)
                    ? " It has produced no output yet."
                    : $" Output so far:\n{runner.WatchedOutput}");
    }

    /// <summary>How the assistant is to work with a live terminal: run commands with the tool, or suggest one for the person to run.</summary>
    public static string Guidance(TerminalSession session) =>
        $"You are attached to a live terminal at '{session.Dialect.DescribeFolder(session.CurrentFolder)}' running {session.Dialect.Description}. " +
        $"You can run commands directly with the approval-gated `{RunCommandTool}` tool and you receive the actual output " +
        "back, so inspect results and keep going. To suggest a command for the user to run themselves " +
        "instead of running it, emit a `client_prefill` block whose text is the command prefixed with `>` " +
        "(e.g. `>git status`) — it lands in the input bar, not the terminal, so they can edit it and press " +
        "Enter to run it. Keep replies short; they appear in a small banner under the terminal.";

    /// <summary>How the <c>run_command</c> tool is described to the model: the shell it runs in, and where that shell is now.</summary>
    public static string RunCommandDescription(TerminalSession session) =>
        $"Runs a command line in this terminal's running shell: {session.Dialect.Description}. It is the user's " +
        $"live session, currently at '{session.Dialect.DescribeFolder(session.CurrentFolder)}'. The command runs there and you receive its " +
        "output back. A command that doesn't finish quickly is left running in the background and " +
        "you are told nothing further until it completes — don't wait on it.";

    /// <summary>A command not run because the terminal's shell is gone (<see cref="TerminalSession.HasEnded"/>): nothing was typed anywhere.</summary>
    public static TerminalRunReport NotRun(string command)
        => new($"{command}: not run, the shell has ended",
               $"`{command}` was not run: this terminal's shell has ended, or never started. A new terminal starts a new one.");

    /// <summary>
    /// A command the assistant ran, as it stands when the runner answers: the plain output of one that finished, the screen of a full-screen
    /// one, what kind of process one is that has not returned — or, for one handed off (<see cref="TerminalRunOutcome.IsHandedOff"/>), what
    /// it has said so far, the rest to follow once it is watched to its end.
    /// </summary>
    public static TerminalRunReport Reported(TerminalRunOutcome outcome)
    {
        var command = outcome.Command;
        switch (outcome.State)
        {
            case TerminalRunState.Finished:
                return new($"ran: {command}", outcome.FullScreen ? Screen(command, outcome.Output) : Plain(command, outcome.Output));

            case TerminalRunState.WaitingForInput:
                return new($"{command}: waiting for input",
                    $"`{command}` is waiting for input. Current screen:\n\n{Fence(outcome.Output)}\n\n" +
                    $"Decide what to send and call {RunCommandTool} with that input, or ask the user.");

            case TerminalRunState.LongRunning:
                return new($"{command}: long-running",
                    $"`{command}` is a long-running process that won't return to a prompt (e.g. a server). " +
                    $"Output so far:\n\n{Fence(outcome.Output)}\n\nLet the user know it's running.");

            case TerminalRunState.NoOutputYet:
                var quiet = $"{command}: running, no output yet";
                return new(quiet, quiet);

            default:
                var running = $"{command}: still running";
                return new(running, $"{running}. Output so far:\n\n{Fence(outcome.Output)}");
        }
    }

    /// <summary>What the model is given of a handed-off command once it has been watched to its end: its output, or the screen where it
    /// asks for input.</summary>
    public static string Ended(TerminalRunOutcome ended)
        => ended.State == TerminalRunState.WaitingForInput
            ? $"The command `{ended.Command}` you ran is now waiting for input. Current screen:\n\n{Fence(ended.Output)}\n\n" +
              $"Decide what to send and call {RunCommandTool} with that input, or ask the user."
            : $"The command `{ended.Command}` you ran earlier has now finished (after {DescribeElapsed(ended.Elapsed)}). Its output:\n\n" +
              Fence(ended.Output);

    /// <summary>What the Disambiguation model is told of a command that printed but has not returned to a prompt.</summary>
    public static string JudgeContext(string command, string output)
        => $"In a terminal, `{command}` was run and produced this output but has not returned to a prompt:\n{output}";

    /// <summary>The question the Disambiguation model answers about such a command.</summary>
    public const string JudgeQuestion = "Which best describes the command's current state?";

    /// <summary>The answers it chooses among, in the order <see cref="Judged"/> reads them.</summary>
    public static IReadOnlyList<(string Label, string Detail)> JudgeOptions { get; } =
    [
        ("Still finishing",   "A normal command still doing work; it will return to a prompt on its own."),
        ("Long-running",      "A service or daemon (e.g. a web server) that keeps running until killed and won't return to a prompt."),
        ("Waiting for input", "It is blocked, prompting the user for input."),
    ];

    /// <summary>The state the model's choice names; still finishing when it chose none.</summary>
    public static TerminalRunState Judged(int? choice) => choice switch
    {
        1 => TerminalRunState.LongRunning,
        2 => TerminalRunState.WaitingForInput,
        _ => TerminalRunState.StillRunning,
    };

    /// <summary>A span of time as a person reads it: seconds, minutes and seconds, or hours and minutes.</summary>
    public static string DescribeElapsed(TimeSpan elapsed)
        => elapsed.TotalSeconds < 60 ? $"{(int)elapsed.TotalSeconds}s"
         : elapsed.TotalMinutes < 60 ? $"{(int)elapsed.TotalMinutes}m {elapsed.Seconds}s"
         : $"{(int)elapsed.TotalHours}h {elapsed.Minutes}m";

    private static string Fence(string body) => "```\n" + body + "\n```";

    private static string Plain(string command, string output)
        => string.IsNullOrWhiteSpace(output) ? $"`{command}` produced no output." : $"Output of `{command}`:\n\n{Fence(output)}";

    private static string Screen(string command, string screen)
        => $"`{command}` is a full-screen / interactive program. Current terminal screen:\n\n{Fence(screen)}";

    /// <summary>The tool that lists the shell's variables.</summary>
    public const string ListVariablesTool = "list_shell_variables";

    /// <summary>The tool that sets one.</summary>
    public const string SetVariableTool = "set_shell_variable";

    /// <summary>The tool that lists the commands run in the shell, newest first.</summary>
    public const string ListHistoryTool = "list_command_history";

    /// <summary>The tool that reads what the terminal shows now.</summary>
    public const string ReadScreenTool = "read_terminal_screen";

    /// <summary>The variables the Environment panel lists, as the model reads them: <c>NAME=value</c> lines, those whose name or value holds
    /// <paramref name="filter"/> (as the panel's filter box does) when there is one.</summary>
    public static string VariablesReport(IEnumerable<EnvVar> variables, string? filter)
    {
        var shown = variables.Where(variable => string.IsNullOrWhiteSpace(filter)
                                                || variable.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                                                || variable.Value.Contains(filter, StringComparison.OrdinalIgnoreCase))
                             .Select(variable => $"{variable.Name}={variable.Value}").ToList();
        return shown.Count == 0
            ? "No variables are listed" + (string.IsNullOrWhiteSpace(filter) ? ": the shell has not said what its variables are." : $" that match '{filter}'.")
            : $"{shown.Count} variable(s):\n{string.Join('\n', shown)}";
    }

    /// <summary>The commands run in the shell, as the History panel lists them: newest first, one to a line.</summary>
    public static string HistoryReport(IReadOnlyList<string> history)
        => history.Count == 0 ? "No command has been run here yet." : $"{history.Count} command(s), newest first:\n{string.Join('\n', history)}";

    /// <summary>What the terminal shows now, fenced — a full-screen program's screen, or the last rows of a shell's.</summary>
    public static string ScreenReport(string screen)
        => string.IsNullOrWhiteSpace(screen) ? "The terminal shows nothing." : $"The terminal shows:\n\n{Fence(screen)}";
}
