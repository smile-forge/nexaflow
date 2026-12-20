using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.IO.Terminal;
using Nexaflow.Localization;

namespace Nexaflow.Features.Console.ViewModels;

// ── The assistant's way into the console ──────────────────────────────────────
//
// run_command sends a command and waits only for the display to settle — a clean prompt, or output going quiet — never for the command to
// finish. A command that has not come back to its prompt is handed to the assistant's background tasks (ToolResult.HandOff), and watched
// there to its end: the assistant owns that work, not this console, and decides whom to tell. The words are the terminal's
// (TerminalAssistantText); what the person reads of a run is the console's own.
public sealed partial class ConsoleViewModel
{
    public string GetContext() => TerminalAssistantText.Context(_session, _runner) + RunningContext() + PickerContext();

    /// <summary>A command the person is running that the assistant did not start, which keeps the shell from taking another.</summary>
    private string RunningContext() => IsBusy && _runner.Watching is null && !_session.HasEnded ? " A command is running in it." : string.Empty;

    /// <summary>The live folder these tools act in, so two pinned consoles in different folders stay apart.</summary>
    public string? GetSecurityContext() => string.IsNullOrEmpty(CurrentPath) ? null : CurrentPath;

    /// <summary>The folder the shell works in, with everything under it.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFolder(CurrentPath);

    public string? GetAiSystemPromptGuidance() => TerminalAssistantText.Guidance(_session);

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        // Lets the model carry out what was asked of it in the AI bar by running real commands in the live shell. Approval-gated. It
        // works only in the environment the console was opened in: choosing one is the person's, at launch.
        new DelegateClientTool(
            TerminalAssistantText.RunCommandTool,
            TerminalAssistantText.RunCommandDescription(_session),
            [new ClientToolParameter(TerminalAssistantText.CommandParameter, TerminalAssistantText.CommandParameterDescription)],
            ToolSafety.RequiresApproval,
            async (arguments, ct) =>
            {
                var command = arguments[TerminalAssistantText.CommandParameter]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(command)) return ToolResult.Error("No command provided.");
                return await RunCommandCaptureAsync(command, ct);
            }),
        .. ShellTools(),
        .. EnvironmentConfigTools(),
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
        if (_session.HasEnded)
        {
            var notRun = TerminalAssistantText.NotRun(command);
            return ToolResult.Error(notRun.Summary, notRun.ModelText);
        }

        var outcome = await _runner.RunAsync(command, ct);
        var report  = TerminalAssistantText.Reported(outcome);
        return outcome.IsHandedOff
            ? ToolResult.HandOff(report.Summary, Str.Format("Console.Terminal.RunningFormat", command),
                                 stopped => WatchToEndAsync(outcome, stopped)) with { ModelText = report.ModelText }
            : ToolResult.Ok(report.Summary, report.ModelText);
    }

    /// <summary>A command handed off, followed to its end: what it printed once back at the prompt, or the screen where it asks for input.</summary>
    private async Task<ToolResult> WatchToEndAsync(TerminalRunOutcome running, CancellationToken stopped)
    {
        var ended = await _runner.WatchToEndAsync(running, stopped);
        var said  = ended.State == TerminalRunState.WaitingForInput ? "Console.Terminal.WaitingFormat" : "Console.Terminal.FinishedFormat";
        return ToolResult.Ok(Str.Format(said, ended.Command), TerminalAssistantText.Ended(ended));
    }

    /// <summary>What kind of process a command that printed but has not returned is — the Disambiguation model's call; still finishing
    /// when it cannot say.</summary>
    private async Task<TerminalRunState> JudgeRunAsync(string command, string output, CancellationToken ct)
    {
        try
        {
            return TerminalAssistantText.Judged(await _ai.DisambiguateOptionAsync(
                TerminalAssistantText.JudgeContext(command, output), TerminalAssistantText.JudgeQuestion, TerminalAssistantText.JudgeOptions, ct));
        }
        catch (OperationCanceledException) { throw; }
        catch { return TerminalRunState.StillRunning; }
    }
}
