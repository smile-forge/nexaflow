using System.Text;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.IO.Common.Terminal;
using Nexaflow.IO.Terminal;

namespace Nexaflow.Features.Wsl.ViewModels;

// ── What the assistant reads and does around the distro's shell ──────────────
//
// What the panels list and the person does there: the variables, the history, the screen; a variable set live or kept for new shells;
// commands run in the background and what they printed; a command interrupted from wherever the person is; and the folders kept in sync
// — added, changed, held, resumed and forgotten through the sync editor's own rules. What runs a program or changes what is kept is
// approved first; a run is named by its place in the list the tools give, newest first, as the panel shows them.
public sealed partial class WslShellViewModel
{
    private const string ScopeNames = "live, startup";

    /// <summary>Works on the UI thread, where the page's lists are kept.</summary>
    private Task<ToolResult> OnUiAsync(Func<ToolResult> work) => _shell.RunOnUiAsync(() => Task.FromResult(work()));

    private IEnumerable<IClientTool> ShellTools() =>
    [
        new DelegateClientTool(
            TerminalAssistantText.ListVariablesTool,
            "Lists the variables of the distro's shell, as its Environment panel does: NAME=value lines. 'environment' says which — 'live' for what the "
          + "shell holds now, 'startup' for what a new shell starts with — and is the one the panel shows when left out. 'filter' keeps those whose name or value holds that text.",
            [
                new ClientToolParameter("filter", "Keep only variables whose name or value contains this text (not case-sensitive).", Required: false),
                new ClientToolParameter("environment", "One of: live, startup. Default what the panel shows.", Required: false, Choices: ["live", "startup"]),
            ],
            ToolSafety.SafeOperation,
            async (args, ct) =>
            {
                var filter = ToolArgs.Str(args, "filter", "query");
                var named  = ToolArgs.Str(args, "environment", "view")?.ToLowerInvariant();
                if (named is not (null or "live" or "startup")) return ToolResult.Error("Unknown environment. Use one of: live, startup.");

                return await _shell.RunOnUiAsync(async () =>
                {
                    var view   = named is null ? ShownEnvironment : named == "startup" ? ShellEnvironmentView.Startup : ShellEnvironmentView.Live;
                    IReadOnlyList<EnvVar>? listed = view == ShownEnvironment ? [.. EnvVars] : _variables.Known ? await _variables.ListAsync(view, ct) : null;
                    var which  = view.ToString().ToLowerInvariant();
                    return listed is null
                        ? ToolResult.Ok("the variables are not known", $"The distro has not said what its {which} variables are.")
                        : ToolResult.Ok($"listed the {which} variables", TerminalAssistantText.VariablesReport(listed, filter));
                });
            }),

        new DelegateClientTool(
            TerminalAssistantText.ListHistoryTool,
            "Lists the commands run in this shell, newest first, as its History panel does. run_command runs one again; run_in_background runs one with no terminal.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) => await OnUiAsync(() => ToolResult.Ok("listed the command history", TerminalAssistantText.HistoryReport([.. CommandHistory])))),

        new DelegateClientTool(
            TerminalAssistantText.ReadScreenTool,
            "Reads what the terminal shows now — the screen of a program that fills it, or the last rows of the shell's — without typing anything.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) => await OnUiAsync(() => ToolResult.Ok("read the terminal's screen", TerminalAssistantText.ScreenReport(Display.ScreenText())))),

        new DelegateClientTool(
            TerminalAssistantText.SetVariableTool,
            "Sets a variable, as the Environment panel's editor does. Scope 'live' (the default) types the export into the running shell, so it is refused while "
          + "a command is running; 'startup' keeps it in the distro's startup file so new shells start with it, where the distro names one.",
            [
                new ClientToolParameter("name", "The variable's name."),
                new ClientToolParameter("value", "Its value."),
                new ClientToolParameter("scope", $"One of: {ScopeNames}. Default live.", Required: false, Choices: ["live", "startup"]),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var name = ToolArgs.Str(args, "name");
                if (name is null) return ToolResult.Error("Give the variable's 'name'.");
                var scope = ToolArgs.Str(args, "scope")?.ToLowerInvariant() switch { null or "live" or "session" => EnvScope.Live, "startup" => EnvScope.Startup, _ => (EnvScope?)null };
                if (scope is not { } at) return ToolResult.Error($"Unknown scope. Use one of: {ScopeNames}.");
                var value = ToolArgs.Raw(args, "value") ?? string.Empty;

                return await _shell.RunOnUiAsync(async () =>
                {
                    if (_session.HasEnded) return ToolResult.Error("The shell has ended, so nothing can be set in it.");
                    if (at == EnvScope.Live && IsBusy) return ToolResult.Error("A command is running, and a variable set now would be typed into it.");
                    if (at == EnvScope.Startup && !EnvScopes.Contains(EnvScope.Startup)) return ToolResult.Error("The distro names no startup file to keep a variable in.");
                    return await WriteEnvVarAsync(at, name, value)
                        ? ToolResult.Ok($"set {name} ({at})", $"Set {name} at the {at} scope.")
                        : ToolResult.Error($"{name} was not set", $"{name} was not set at the {at} scope; the person was shown why.");
                });
            }),

        new DelegateClientTool(
            "interrupt_command",
            "Interrupts the command running in the shell (Ctrl+C), as the remote's stop button does from wherever the person is.",
            [],
            ToolSafety.RequiresApproval,
            async (_, _) => await _shell.RunOnUiAsync(() =>
            {
                if (_session.HasEnded) return Task.FromResult(ToolResult.Error("The shell has ended."));
                if (!IsBusy && !IsCommandRunning && _runner.Watching is null) return Task.FromResult(ToolResult.Error("Nothing is running in the shell."));
                SendCtrlC();
                return Task.FromResult(ToolResult.Ok("interrupted the command", "Sent Ctrl+C to the shell."));
            })),
    ];

    // ── Commands run in the background ────────────────────────────────────

    private IEnumerable<IClientTool> RunTools() =>
    [
        new DelegateClientTool(
            "run_in_background",
            "Runs a command in the distro with no terminal, in the shell's folder, as a job of the workspace: the shell stays free and the person is told when it "
          + "ends. list_background_runs and read_background_run say how it stands and what it printed.",
            [new ClientToolParameter(TerminalAssistantText.CommandParameter, TerminalAssistantText.CommandParameterDescription)],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var command = ToolArgs.Str(args, TerminalAssistantText.CommandParameter);
                if (command is null) return ToolResult.Error("No command provided.");
                return await _shell.RunOnUiAsync(() => Task.FromResult(RunInBackground(command)
                    ? ToolResult.Ok($"started: {command}", $"Started `{command}` in the background; it is run 1 of list_background_runs.")
                    : ToolResult.Error($"{command}: not started", "The command was not started: the distro cannot run programs in this folder.")));
            }),

        new DelegateClientTool(
            "list_background_runs",
            "Lists the commands run in the background from this page, newest first, as the Runs panel does: where each stands and its last line. 'run' in "
          + "the other background tools is the number given here.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) => await OnUiAsync(() => ToolResult.Ok("listed the background runs", DescribeRuns()))),

        new DelegateClientTool(
            "read_background_run",
            "Reads what a background run printed (its last 5000 lines, stdout and stderr as they came), without moving the person's view.",
            [new ClientToolParameter("run", "The run's number in list_background_runs.", Type: "number")],
            ToolSafety.SafeOperation,
            async (args, _) => await _shell.RunOnUiAsync(() => Task.FromResult(RunNumbered(args, out var run) is { } problem ? problem : ReadRun(run!)))),

        new DelegateClientTool(
            "show_background_run",
            "Shows a background run's output card on the person's screen, as clicking the run does; with no 'run', closes the card.",
            [new ClientToolParameter("run", "The run's number in list_background_runs; leave out to close the card.", Required: false, Type: "number")],
            ToolSafety.SafeOperation,
            async (args, _) => await _shell.RunOnUiAsync(() =>
            {
                if (!args.ContainsKey("run"))
                {
                    CloseRunCommand.Execute(null);
                    return Task.FromResult(ToolResult.Ok("closed the run's card", "Closed the run's output card."));
                }
                if (RunNumbered(args, out var run) is { } problem) return Task.FromResult(problem);
                ShowRunCommand.Execute(run);
                return Task.FromResult(ToolResult.Ok($"showing {run!.Command}", $"Showing the output of `{run.Command}`."));
            })) { OnScreenOnly = true },

        new DelegateClientTool(
            "stop_background_run",
            "Stops a background run that is still running, keeping what it printed.",
            [new ClientToolParameter("run", "The run's number in list_background_runs.", Type: "number")],
            ToolSafety.RequiresApproval,
            async (args, _) => await _shell.RunOnUiAsync(() =>
            {
                if (RunNumbered(args, out var run) is { } problem) return Task.FromResult(problem);
                if (!run!.IsRunning) return Task.FromResult(ToolResult.Error($"`{run.Command}` is not running."));
                StopRunCommand.Execute(run);
                return Task.FromResult(ToolResult.Ok($"stopped {run.Command}", $"Stopped `{run.Command}`."));
            })),

        new DelegateClientTool(
            "clear_finished_runs",
            "Clears the runs that have finished from the Runs panel's list; the ones still running stay.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) => await _shell.RunOnUiAsync(() =>
            {
                int before = BackgroundRuns.Count;
                ClearFinishedRunsCommand.Execute(null);
                return Task.FromResult(ToolResult.Ok("cleared the finished runs", $"Cleared {before - BackgroundRuns.Count} finished run(s)."));
            })),
    ];

    /// <summary>The run <paramref name="args"/> names by its place in the list, or why there is none.</summary>
    private ToolResult? RunNumbered(JsonObject args, out BackgroundRun? run)
    {
        run = null;
        if (ToolArgs.IntOrNull(args, "run") is not { } number) return ToolResult.Error("Give the 'run': its number in list_background_runs.");
        if (number < 1 || number > BackgroundRuns.Count)
            return ToolResult.Error(BackgroundRuns.Count == 0 ? "No command has been run in the background." : $"There is no run {number}: list_background_runs numbers 1 to {BackgroundRuns.Count}.");
        run = BackgroundRuns[number - 1];
        return null;
    }

    private string DescribeRuns()
    {
        if (BackgroundRuns.Count == 0) return "No command has been run in the background.";
        var text = new StringBuilder($"{BackgroundRuns.Count} background run(s), newest first:\n");
        for (int at = 0; at < BackgroundRuns.Count; at++)
        {
            var run = BackgroundRuns[at];
            text.Append($"{at + 1}. [{run.State.ToString().ToLowerInvariant()}] `{run.Command}`");
            if (run.ExitCode is { } exit) text.Append($" exit {exit}");
            if (run.Took.Length > 0) text.Append($" after {run.Took}");
            if (run.LastLine.Length > 0) text.Append($" — {run.LastLine}");
            text.AppendLine();
        }
        return text.ToString();
    }

    private static ToolResult ReadRun(BackgroundRun run)
    {
        var output = run.ReadOutput();
        return ToolResult.Ok($"read the output of {run.Command}",
                             string.IsNullOrWhiteSpace(output)
                                 ? $"`{run.Command}` ({run.State.ToString().ToLowerInvariant()}) has printed nothing."
                                 : $"`{run.Command}` ({run.State.ToString().ToLowerInvariant()}) printed:\n\n```\n{output}\n```");
    }

    // ── Folders kept in sync ──────────────────────────────────────────────

    private IEnumerable<IClientTool> SyncTools() =>
    [
        new DelegateClientTool(
            "list_folder_syncs",
            "Lists the folders of this PC kept in sync with this distro, as the Sync panel does: which way, what is left out and where each stands. 'sync' in the "
          + "other sync tools is the number given here.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) => await OnUiAsync(() => ToolResult.Ok("listed the folder syncs", DescribeSyncs()))),

        new DelegateClientTool(
            "save_folder_sync",
            "Adds a folder sync, or changes one (give its 'sync' number), through the sync editor's rules: a folder of this PC and a folder of this distro, as "
          + "Linux names it, kept the same one way. What is not given stays as it is — a new sync starts at the shell's folder, to the distro, leaving out "
          + ".git, node_modules and what a build makes. Saved with the WSL settings and run while a shell of the distro is open.",
            [
                new ClientToolParameter("sync", "The number in list_folder_syncs of the one to change; leave out to add one.", Required: false, Type: "number"),
                new ClientToolParameter("windows_folder", "The folder of this PC (required for a new sync).", Required: false),
                new ClientToolParameter("linux_folder", "The distro's folder, as Linux names it (e.g. /home/adam/src).", Required: false),
                new ClientToolParameter("direction", "One of: to_distro, to_windows.", Required: false, Choices: ["to_distro", "to_windows"]),
                new ClientToolParameter("include", "What is copied, as patterns separated by ; (empty for everything).", Required: false),
                new ClientToolParameter("exclude", "What is never copied, as patterns separated by ;.", Required: false),
                new ClientToolParameter("mirror_deletes", "true to delete from the destination what the source no longer has.", Required: false, Type: "boolean"),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) => await _shell.RunOnUiAsync(() => Task.FromResult(SaveSync(args)))),

        new DelegateClientTool(
            "set_folder_sync_paused",
            "Holds a folder sync (it is kept, not run) or lets it run again.",
            [
                new ClientToolParameter("sync", "The number in list_folder_syncs.", Type: "number"),
                new ClientToolParameter("paused", "true to hold it, false to resume it.", Type: "boolean"),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) => await _shell.RunOnUiAsync(() =>
            {
                if (SyncNumbered(args, out var sync) is { } problem) return Task.FromResult(problem);
                bool paused = ToolArgs.Bool(args, "paused", true);
                (paused ? PauseSyncCommand : ResumeSyncCommand).Execute(sync);
                return Task.FromResult(ToolResult.Ok($"{(paused ? "held" : "resumed")} the sync", $"{(paused ? "Held" : "Resumed")} the sync of {sync!.Rule.WindowsFolder}."));
            })),

        new DelegateClientTool(
            "remove_folder_sync",
            "Forgets a folder sync; what it copied stays where it is.",
            [new ClientToolParameter("sync", "The number in list_folder_syncs.", Type: "number")],
            ToolSafety.RequiresApproval,
            async (args, _) => await _shell.RunOnUiAsync(() =>
            {
                if (SyncNumbered(args, out var sync) is { } problem) return Task.FromResult(problem);
                var folder = sync!.Rule.WindowsFolder;
                _syncs.Remove(sync.Rule);
                return Task.FromResult(ToolResult.Ok("forgot the sync", $"Forgot the sync of {folder}; what it copied stays."));
            })),
    ];

    private ToolResult? SyncNumbered(JsonObject args, out FolderSync? sync)
    {
        sync = null;
        if (ToolArgs.IntOrNull(args, "sync") is not { } number) return ToolResult.Error("Give the 'sync': its number in list_folder_syncs.");
        if (number < 1 || number > Syncs.Count)
            return ToolResult.Error(Syncs.Count == 0 ? "No folder is kept in sync." : $"There is no sync {number}: list_folder_syncs numbers 1 to {Syncs.Count}.");
        sync = Syncs[number - 1];
        return null;
    }

    private string DescribeSyncs()
    {
        if (Syncs.Count == 0) return "No folder is kept in sync with this distro.";
        var text = new StringBuilder($"{Syncs.Count} folder sync(s):\n");
        for (int at = 0; at < Syncs.Count; at++)
        {
            var sync = Syncs[at];
            var rule = sync.Rule;
            text.Append($"{at + 1}. {rule.WindowsFolder} {sync.Arrow} {sync.ShownDistroFolder} [{sync.State.ToString().ToLowerInvariant()}]")
                .Append(rule.Include.Length > 0 ? $", include {rule.Include}" : string.Empty)
                .Append(rule.Exclude.Length > 0 ? $", exclude {rule.Exclude}" : string.Empty)
                .Append(rule.MirrorDeletes ? ", mirrors deletes" : string.Empty)
                .Append(sync.Summary.Length > 0 ? $" — {sync.Summary}" : string.Empty)
                .AppendLine();
        }
        return text.ToString();
    }

    private ToolResult SaveSync(JsonObject args)
    {
        if (SyncEditVisible) return ToolResult.Error("The person has the sync editor open; try again once they are done with it.");

        FolderSync? existing = null;
        if (args.ContainsKey("sync") && SyncNumbered(args, out existing) is { } problem) return problem;
        var windows = ToolArgs.Str(args, "windows_folder", "windows");
        if (existing is null && windows is null) return ToolResult.Error("Give the 'windows_folder' of a new sync.");
        var direction = ToolArgs.Str(args, "direction")?.ToLowerInvariant();
        if (direction is not (null or "to_distro" or "to_windows")) return ToolResult.Error("Unknown direction. Use one of: to_distro, to_windows.");

        if (existing is null) AddSyncCommand.Execute(null);
        else                  EditSyncCommand.Execute(existing);

        if (windows is not null)                  SyncWindowsFolder = windows;
        if (ToolArgs.Str(args, "linux_folder", "linux") is { } linux) SyncLinuxFolder = linux;
        if (direction is not null)                SyncDirection = direction == "to_windows" ? Models.SyncDirection.ToWindows : Models.SyncDirection.ToDistro;
        if (args.ContainsKey("include"))          SyncInclude = ToolArgs.Raw(args, "include") ?? string.Empty;
        if (args.ContainsKey("exclude"))          SyncExclude = ToolArgs.Raw(args, "exclude") ?? string.Empty;
        if (args.ContainsKey("mirror_deletes"))   SyncMirrorDeletes = ToolArgs.Bool(args, "mirror_deletes");

        ConfirmSyncCommand.Execute(null);
        if (!SyncEditVisible) return ToolResult.Ok(existing is null ? "added the sync" : "saved the sync", $"{(existing is null ? "Added" : "Saved")} the sync of {windows ?? existing!.Rule.WindowsFolder}.");

        CancelSyncCommand.Execute(null);
        return ToolResult.Error("The sync was not saved", "The sync was not saved: a folder of this PC and a folder of this distro, as Linux names it, are needed; the person was shown which was wrong.");
    }

    /// <summary>What the page adds to its context: the distro, a command the person is running, and the work kept going beside the shell.</summary>
    private string ShellContext()
    {
        var text = new StringBuilder($" The distro is '{DistroName}'.");
        if (!_session.HasEnded && _runner.Watching is null && RunningCommand is { } running) text.Append($" `{running}` has been running for {RunningFor}.");
        if (BackgroundRuns.Count > 0) text.Append($" {BackgroundRuns.Count} command(s) were run in the background (list_background_runs).");
        if (Syncs.Count > 0) text.Append($" {Syncs.Count} folder(s) are kept in sync with it (list_folder_syncs).");
        return text.ToString();
    }
}
