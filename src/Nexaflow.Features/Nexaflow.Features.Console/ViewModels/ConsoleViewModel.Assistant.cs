using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.IO.Terminal;
using Nexaflow.Localization;

namespace Nexaflow.Features.Console.ViewModels;

// ── The assistant's way into the console ──────────────────────────────────────
//
// run_command sends a command and waits only for the display to settle — a clean prompt, or output going quiet — never for the command to
// finish. A command that has not come back to its prompt is handed to the assistant's background tasks (ToolResult.HandOff), and watched
// there to its end: the assistant owns that work, not this console, and decides whom to tell.
public sealed partial class ConsoleViewModel
{

    public string GetContext()
    {
        var ctx = $"Terminal: '{_session.Dialect.DescribeFolder(CurrentPath)}', running {_session.Dialect.Description}.";

        // A command the assistant ran that is still being watched: a new question carries that it has not returned, and what it said.
        if (_runner.Watching is { } watching)
        {
            ctx += $" A command `{watching}` you ran {DescribeElapsed(DateTime.Now - _runner.WatchedSince)} ago is " +
                   "still running and hasn't returned." +
                   (string.IsNullOrWhiteSpace(_runner.WatchedOutput)
                        ? " It has produced no output yet."
                        : $" Output so far:\n{_runner.WatchedOutput}");
        }
        return ctx;
    }

    /// <summary>The live folder these tools act in, so two pinned consoles in different folders stay apart.</summary>
    public string? GetSecurityContext() => string.IsNullOrEmpty(CurrentPath) ? null : CurrentPath;

    /// <summary>The folder the shell works in, with everything under it.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFolder(CurrentPath);


    public string? GetAiSystemPromptGuidance() =>
        $"You are attached to a live terminal at '{_session.Dialect.DescribeFolder(CurrentPath)}' running {_session.Dialect.Description}. " +
        "You can run commands directly with the approval-gated `run_command` tool and you receive the actual output " +
        "back, so inspect results and keep going. To suggest a command for the user to run themselves " +
        "instead of running it, emit a `client_prefill` block whose text is the command prefixed with `>` " +
        "(e.g. `>git status`) — it lands in the input bar, not the terminal, so they can edit it and press " +
        "Enter to run it. Keep replies short; they appear in a small banner under the console.";

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        // Lets the model carry out what was asked of it in the AI bar by running real commands in the live shell. Approval-gated. It
        // works only in the environment the console was opened in: choosing one is the person's, at launch.
        new DelegateClientTool(
            "run_command",
            $"Runs a command line in this terminal's running shell: {_session.Dialect.Description}. It is the user's " +
            $"live session, currently at '{_session.Dialect.DescribeFolder(CurrentPath)}'. The command runs there and you receive its " +
            "output back. A command that doesn't finish quickly is left running in the background and " +
            "you are told nothing further until it completes — don't wait on it.",
            [new ClientToolParameter("command", "The exact command line to run.")],
            ToolSafety.RequiresApproval,
            async (arguments, ct) =>
            {
                var command = arguments["command"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(command)) return ToolResult.Error("No command provided.");
                return await RunCommandCaptureAsync(command, ct);
            }),
    ];

    public IContext? GetContextObject()
        => string.IsNullOrEmpty(CurrentPath) ? null : new FileSystemContext { RootPath = CurrentPath, CurrentPath = CurrentPath, SelectedItems = [] };

    /// <summary>
    /// Runs <paramref name="command"/> for the assistant and returns what it needs: the plain output of a command that finished, the
    /// screen of a full-screen one, what kind of process one is that has not returned — or, for one still finishing, what it has said so
    /// far, with the rest handed to the assistant's background tasks to be watched to its end.
    /// </summary>
    public async Task<ToolResult> RunCommandCaptureAsync(string command, CancellationToken ct)
    {
        var outcome = await _runner.RunAsync(command, ct);
        switch (outcome.State)
        {
            case TerminalRunState.Finished:
                return ToolResult.Ok($"ran: {command}", outcome.FullScreen ? FormatScreen(command, outcome.Output) : FormatPlain(command, outcome.Output));

            case TerminalRunState.WaitingForInput:
                return ToolResult.Ok($"{command}: waiting for input",
                    $"`{command}` is waiting for input. Current screen:\n\n{Fence(outcome.Output)}\n\n" +
                    "Decide what to send and call run_command with that input, or ask the user.");

            case TerminalRunState.LongRunning:
                return ToolResult.Ok($"{command}: long-running",
                    $"`{command}` is a long-running process that won't return to a prompt (e.g. a server). " +
                    $"Output so far:\n\n{Fence(outcome.Output)}\n\nLet the user know it's running.");

            default:
                var summary = outcome.State == TerminalRunState.NoOutputYet ? $"{command}: running, no output yet" : $"{command}: still running";
                var said    = outcome.State == TerminalRunState.NoOutputYet ? summary : $"{summary}. Output so far:\n\n{Fence(outcome.Output)}";
                return ToolResult.HandOff(summary, Str.Format("Console.Terminal.RunningFormat", command),
                                          stopped => WatchToEndAsync(outcome, stopped)) with { ModelText = said };
        }
    }

    /// <summary>A command handed off, followed to its end: what it printed once back at the prompt, or the screen where it asks for input.</summary>
    private async Task<ToolResult> WatchToEndAsync(TerminalRunOutcome running, CancellationToken stopped)
    {
        var ended = await _runner.WatchToEndAsync(running, stopped);
        return ended.State == TerminalRunState.WaitingForInput
            ? ToolResult.Ok(Str.Format("Console.Terminal.WaitingFormat", ended.Command),
                $"The command `{ended.Command}` you ran is now waiting for input. Current screen:\n\n{Fence(ended.Output)}\n\n" +
                "Decide what to send and call run_command with that input, or ask the user.")
            : ToolResult.Ok(Str.Format("Console.Terminal.FinishedFormat", ended.Command),
                $"The command `{ended.Command}` you ran earlier has now finished (after {DescribeElapsed(ended.Elapsed)}). Its output:\n\n" +
                Fence(ended.Output));
    }

    /// <summary>What kind of process a command that printed but has not returned is — the Disambiguation model's call; still finishing
    /// when it cannot say.</summary>
    private async Task<TerminalRunState> JudgeRunAsync(string command, string output, CancellationToken ct)
    {
        try
        {
            var choice = await _ai.DisambiguateOptionAsync(
                $"In a terminal, `{command}` was run and produced this output but has not returned to a prompt:\n{output}",
                "Which best describes the command's current state?",
                [
                    ("Still finishing",   "A normal command still doing work; it will return to a prompt on its own."),
                    ("Long-running",      "A service or daemon (e.g. a web server) that keeps running until killed and won't return to a prompt."),
                    ("Waiting for input", "It is blocked, prompting the user for input."),
                ], ct);
            return choice switch
            {
                1 => TerminalRunState.LongRunning,
                2 => TerminalRunState.WaitingForInput,
                _ => TerminalRunState.StillRunning,
            };
        }
        catch (OperationCanceledException) { throw; }
        catch { return TerminalRunState.StillRunning; }
    }

    private static string Fence(string body) => "```\n" + body + "\n```";

    private static string FormatPlain(string command, string output)
        => string.IsNullOrWhiteSpace(output) ? $"`{command}` produced no output." : $"Output of `{command}`:\n\n{Fence(output)}";

    private static string FormatScreen(string command, string screen)
        => $"`{command}` is a full-screen / interactive program. Current terminal screen:\n\n{Fence(screen)}";

    private static string DescribeElapsed(TimeSpan t)
        => t.TotalSeconds < 60 ? $"{(int)t.TotalSeconds}s"
         : t.TotalMinutes < 60 ? $"{(int)t.TotalMinutes}m {t.Seconds}s"
         : $"{(int)t.TotalHours}h {t.Minutes}m";
}
