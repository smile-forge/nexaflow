using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.Dotnet.ClientTools;
using Nexaflow.Features.Dotnet.Models;
using Nexaflow.Features.Dotnet.Services;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Dotnet.ViewModels;

/// <summary>
/// Backs the .NET folder viewlet: a SingleBar toolbar of dotnet verbs over a <see cref="DotnetFolder"/>, plus a NuGet-update caution.
/// Output isn't shown inline — how the last verb ended is a ✓ or ✗ saying so when hovered, and a failure is surfaced through the
/// shell's error toast + notification. The NuGet check runs as a shell background task, reported in the activity ticker.
/// </summary>
public sealed partial class DotnetViewletViewModel : ObservableObject, IViewletAiSurface, IViewletQuiescible
{
    private readonly IShellServices _shell;
    private readonly DotnetFolder _folder;
    private CancellationTokenSource? _nugetCts;
    private CancellationTokenSource? _verbCts;

    /// <param name="files">The file system the folder is named in: a folder on a location is read through the Windows folder
    /// showing it and built by the location's host.</param>
    public DotnetViewletViewModel(IShellServices shell, IVirtualFileSystem files, string folderPath)
    {
        _shell  = shell;
        _folder = new DotnetFolder(files, folderPath);
        TargetChoices = [.. _folder.Targets.Select(t => new DotnetTargetChoice(t, picked => SelectedTarget = picked))];

        // The setter's change handler resolves the run target and kicks off the first NuGet check.
        SelectedTarget = _folder.PreferredTarget;
    }

    /// <summary>The folder's solutions and projects, solutions first.</summary>
    public IReadOnlyList<DotnetTarget> Targets => _folder.Targets;

    /// <summary>The targets as the target picker offers them, the selected one marked.</summary>
    public IReadOnlyList<DotnetTargetChoice> TargetChoices { get; }

    /// <summary>The projects of the selected solution that <c>dotnet run</c> could launch. Empty when the selected target is itself
    /// a project (it <em>is</em> the run target) or has nothing runnable.</summary>
    [ObservableProperty] private IReadOnlyList<DotnetTarget> _runnableProjects = [];

    /// <summary><see cref="RunnableProjects"/> as the startup picker offers them, the startup project marked.</summary>
    [ObservableProperty] private IReadOnlyList<DotnetTargetChoice> _startupChoices = [];

    public bool ShowTargetPicker => Targets.Count > 1;
    public bool ShowTargetLabel  => Targets.Count == 1;

    /// <summary>Show the caret beside Run only when the choice of project is genuinely open.</summary>
    public bool ShowStartupPicker => SelectedTarget is { IsSolution: true } && RunnableProjects.Count > 1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    [NotifyCanExecuteChangedFor(nameof(CleanCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenTargetCommand))]
    private DotnetTarget? _selectedTarget;

    /// <summary>The project <c>Run</c> launches when a solution is selected — <c>dotnet run</c> cannot take a solution. Guessed by
    /// <see cref="SolutionReader.RunnableProjects"/>, overridden by the user's remembered pick.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    [NotifyPropertyChangedFor(nameof(RunTooltip))]
    private DotnetTarget? _startupProject;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    [NotifyCanExecuteChangedFor(nameof(CleanCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelVerbCommand))]
    [NotifyPropertyChangedFor(nameof(IsWaitingForOutput))]
    private bool _isBusy;

    /// <summary>How the last verb ended; <see cref="VerbOutcome.None"/> before any, while one runs, and after one is stopped.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusGlyph), nameof(LastVerbSucceeded), nameof(LastVerbFailed))]
    private VerbOutcome _outcome;

    /// <summary>"✓" on success, "✗" on failure, empty otherwise.</summary>
    public string StatusGlyph => Outcome switch
    {
        VerbOutcome.Succeeded => "✓",
        VerbOutcome.Failed    => "✗",
        _                     => string.Empty,
    };

    public bool LastVerbSucceeded => Outcome == VerbOutcome.Succeeded;
    public bool LastVerbFailed    => Outcome == VerbOutcome.Failed;

    /// <summary>What the status glyph stands for — which verb ended how, on which target; empty while it shows nothing.</summary>
    [ObservableProperty] private string _statusTip = string.Empty;

    /// <summary>While a verb runs: the gerund label, e.g. "Building".</summary>
    [ObservableProperty] private string _runningLabel = string.Empty;

    /// <summary>Latest output line from the running command, for inline display (empty until one arrives).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaitingForOutput))]
    private string _progressDetail = string.Empty;

    /// <summary>True while a verb runs and has written nothing yet — the time the dots after its label keep moving.</summary>
    public bool IsWaitingForOutput => IsBusy && ProgressDetail.Length == 0;

    [ObservableProperty] private bool _hasUpdates;
    [ObservableProperty] private string _updatesTooltip = string.Empty;

    /// <summary>Count behind <see cref="HasUpdates"/>, surfaced in the AI context line.</summary>
    private int _outdatedCount;

    // Selecting a different target invalidates the caution and the run target — clear both and re-derive so we never show stale
    // data for the wrong target.
    partial void OnSelectedTargetChanged(DotnetTarget? value)
    {
        foreach (var choice in TargetChoices)
            choice.IsCurrent = choice.Target == value;

        HasUpdates = false;
        UpdatesTooltip = string.Empty;
        _outdatedCount = 0;
        ResolveRunnableProjects(value);
        if (value is not null)
            QueueNugetCheck();
    }

    partial void OnStartupProjectChanged(DotnetTarget? value)
    {
        foreach (var choice in StartupChoices)
            choice.IsCurrent = choice.Target == value;
    }

    /// <summary>Rebuilds <see cref="RunnableProjects"/> for the newly selected target and picks the startup project: whatever the
    /// user last chose for this solution, else the best guess.</summary>
    private void ResolveRunnableProjects(DotnetTarget? target)
    {
        var runnable = _folder.RunnableProjectsOf(target);
        RunnableProjects = runnable;
        StartupChoices   = [.. runnable.Select(p => new DotnetTargetChoice(p, ChooseStartupProject))];
        StartupProject   = _folder.StartupProjectOf(target, runnable);

        // Assigning the same project again raises nothing, so the new choices are marked here whatever it was.
        OnStartupProjectChanged(StartupProject);
        OnPropertyChanged(nameof(ShowStartupPicker));
        OnPropertyChanged(nameof(RunTooltip));
    }

    /// <summary>Sets the startup project <em>because the user picked it</em>, and remembers it for this solution. Distinct from
    /// assigning <see cref="StartupProject"/>, which also happens for a guess — persisting a guess would freeze it.</summary>
    public void ChooseStartupProject(DotnetTarget project)
    {
        StartupProject = project;
        if (SelectedTarget is { IsSolution: true } solution)
            _folder.RememberStartupProject(solution, project);
    }

    private bool CanRun() => !IsBusy && SelectedTarget is not null;

    private bool HasTarget() => SelectedTarget is not null;

    /// <summary>Run needs an actual project: the selected target itself, or — for a solution — a resolved startup project. A
    /// solution with nothing runnable in it leaves Run disabled.</summary>
    private bool CanRunApp() => !IsBusy && RunTarget is not null;

    private DotnetTarget? RunTarget =>
        SelectedTarget is { IsSolution: true } ? StartupProject : SelectedTarget;

    public string RunTooltip => SelectedTarget switch
    {
        null                                          => "dotnet run",
        { IsSolution: true } s when RunTarget is null => Str.Format("Dotnet.Toolbar.RunNoProjectTipFormat", s.DisplayName),
        _                                             => $"dotnet run — {RunTarget!.DisplayName}",
    };

    [RelayCommand(CanExecute = nameof(CanRun))]    private Task Restore() => RunVerbAsync("restore");
    [RelayCommand(CanExecute = nameof(CanRun))]    private Task Build()   => RunVerbAsync("build");
    [RelayCommand(CanExecute = nameof(CanRunApp))] private Task Run()     => RunVerbAsync("run");
    [RelayCommand(CanExecute = nameof(CanRun))]    private Task Test()    => RunVerbAsync("test");
    [RelayCommand(CanExecute = nameof(CanRun))]    private Task Clean()   => RunVerbAsync("clean");

    /// <summary>Stops the running verb by killing its process tree — for <c>run</c> that means closing the app it launched, which is
    /// the only way out of a <c>run</c>, since it has no inactivity watchdog.</summary>
    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void CancelVerb() => _verbCts?.Cancel();

    /// <summary>Opens the selected target (solution/project) file with its default OS handler (e.g. Visual Studio for a
    /// <c>.sln</c>/<c>.slnx</c>).</summary>
    [RelayCommand(CanExecute = nameof(HasTarget))]
    private void OpenTarget()
    {
        if (SelectedTarget is not { } target) return;
        try
        {
            DotnetFolder.Open(target);
        }
        catch (Exception ex)
        {
            _shell.ShowError(Str.Format("Dotnet.Status.OpenFailedFormat", target.DisplayName, ex.Message));
        }
    }

    /// <summary>
    /// Runs a dotnet verb against the selected target and returns the captured result — or null when there's no target or a
    /// command is already running. Drives the same busy/✓/✗ UI for both the toolbar buttons (which ignore the return) and the AI
    /// tools (which feed the output back to the model).
    /// </summary>
    public async Task<DotnetCli.Result?> RunVerbAsync(string verb, CancellationToken ct = default)
    {
        // `run` launches a project, so a selected solution resolves to its startup project; every other verb takes the solution
        // itself.
        var target = verb == "run" ? RunTarget : SelectedTarget;
        if (target is null || IsBusy)
            return null;

        IsBusy = true;
        Outcome = VerbOutcome.None;
        StatusTip = string.Empty;
        RunningLabel = Gerund(verb);
        ProgressDetail = string.Empty;
        var progress = new Progress<string>(line => ProgressDetail = Truncate(line));

        // Linked so both the caller (an AI tool) and the Stop button can end the process tree.
        _verbCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            var result = await _folder.RunAsync(verb, target, progress, _verbCts.Token);
            if (result.Succeeded)
            {
                Outcome = VerbOutcome.Succeeded;
                StatusTip = Str.Format("Dotnet.Status.VerbSucceededFormat", verb, target.DisplayName);
                if (verb is "restore" or "build")
                    QueueNugetCheck();
            }
            else
            {
                Outcome = VerbOutcome.Failed;
                StatusTip = Str.Format("Dotnet.Status.VerbFailedFormat", verb, target.DisplayName);
                _shell.ShowError(StatusTip);
                _shell.ShowNotification(FailureDetail(result));
            }
            return result;
        }
        catch (OperationCanceledException)
        {
            // The user pressed Stop (or the folder is being mutated). Deliberate — no error toast, and the exception must not
            // escape or it faults the command's task unobserved.
            return new DotnetCli.Result(-1, $"dotnet {verb} cancelled.");
        }
        finally
        {
            _verbCts?.Dispose();
            _verbCts = null;
            IsBusy = false;
            RunningLabel = string.Empty;
            ProgressDetail = string.Empty;
        }
    }

    // ── AI surface (merged into the file browser's context + tools by IViewletAiSurface) ──────────

    /// <summary>One-line summary of the .NET target + package state for the AI context.</summary>
    public string GetContext()
    {
        var target = SelectedTarget;
        if (target is null)
            return ".NET: no buildable target detected.";

        var sb = new StringBuilder($".NET: target '{target.DisplayName}'");
        if (Targets.Count > 1) sb.Append($" (of {Targets.Count} targets)");
        sb.Append('.');
        if (HasUpdates && _outdatedCount > 0)
            sb.Append($" {_outdatedCount} package update(s) available.");
        return sb.ToString();
    }

    /// <summary>Verb tools (build/test/restore/clean) plus a read-only outdated-package check. <c>run</c> is intentionally not
    /// exposed — it can launch a long-lived app that never exits.</summary>
    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new DotnetVerbTool(this, "dotnet_build",   "build",   "Build the .NET target"),
        new DotnetVerbTool(this, "dotnet_test",    "test",    "Run the .NET target's tests"),
        new DotnetVerbTool(this, "dotnet_restore", "restore", "Restore NuGet packages for the .NET target"),
        new DotnetVerbTool(this, "dotnet_clean",   "clean",   "Clean the .NET target's build outputs"),
        new DotnetOutdatedPackagesTool(this),
    ];

    /// <summary>The target whose display name matches <paramref name="name"/> (case-insensitive), so a verb runs against it; the
    /// current selection when the name is blank or names none.</summary>
    public DotnetTarget? ResolveTarget(string? name) => _folder.FindTarget(name) ?? SelectedTarget;

    /// <summary>Runs an on-demand outdated-package check for the selected target (read-only). Always fresh (the agent asked
    /// explicitly), but refreshes the shared daily cache on success.</summary>
    public async Task<IReadOnlyList<NugetUpdateChecker.PackageUpdate>> CheckOutdatedAsync(CancellationToken ct) =>
        SelectedTarget is { } target ? await _folder.CheckUpdatesAsync(target, ct) : [];

    /// <summary>The progress label for a verb — "build" reads as "Building" while it runs.</summary>
    internal static string Gerund(string verb) => verb switch
    {
        "restore" => Str.Get("Dotnet.Progress.Restoring"),
        "build"   => Str.Get("Dotnet.Progress.Building"),
        "run"     => Str.Get("Dotnet.Progress.Running"),
        "test"    => Str.Get("Dotnet.Progress.Testing"),
        "clean"   => Str.Get("Dotnet.Progress.Cleaning"),
        _         => char.ToUpperInvariant(verb[0]) + verb[1..],
    };

    /// <summary>Clips one output line to the width the inline progress detail can show.</summary>
    internal static string Truncate(string line, int max = 80)
    {
        line = line.Trim();
        return line.Length <= max ? line : line[..(max - 1)] + "…";
    }

    private async void QueueNugetCheck()
    {
        var target = SelectedTarget;
        if (target is null)
            return;

        // Abort any in-flight check (target switch / leaving the folder) before starting a new one.
        _nugetCts?.Cancel();
        _nugetCts?.Dispose();
        _nugetCts = new CancellationTokenSource();
        var token = _nugetCts.Token;

        // A recent result (checked < 24h ago) is reused as-is — no settle delay, no `dotnet list` process.
        if (_folder.TryRecentUpdates(target, out var recent))
        {
            ApplyUpdates(recent);
            return;
        }

        // Settle delay: while the user is traversing folders the view leaves (cancelling the token) before this elapses, so we
        // never launch a check for a folder just passed through.
        try { await Task.Delay(1500, token); }
        catch (OperationCanceledException) { return; }

        var task = _folder.UpdateCheckOf(target);
        _shell.QueueBackgroundTask(task, onComplete: _ =>
        {
            // onComplete runs on the UI thread; ignore a result whose target is no longer selected.
            if (!ReferenceEquals(task.Target, SelectedTarget)) return;
            // Only a real result (the command ran) is kept and applied — a "not restored yet" failure is left unkept so the next
            // visit re-checks once the target has been restored.
            if (task.Checked)
            {
                _folder.RememberUpdates(task.Target, task.Updates);
                ApplyUpdates(task.Updates);
            }
        }, ct: token);
    }

    /// <summary>Aborts any in-flight NuGet check; called when the viewlet's view leaves (folder change). A running verb is
    /// deliberately left alone — navigating away shouldn't kill a build you started, and an app you launched with Run should keep
    /// running.</summary>
    public void CancelPending() => _nugetCts?.Cancel();

    /// <summary>
    /// Releases this viewlet's hold on the folder before it's mutated/deleted. The NuGet check runs from a neutral working
    /// directory (see <see cref="DotnetCli.RunListOutdatedAsync"/>) so it never locks the folder and only needs cancelling. A
    /// <em>verb</em> does: its working directory is the folder, which Windows locks against rename/delete, so its process tree has
    /// to go. Cancelling runs the tree-kill synchronously inside <c>Cancel()</c>, hence the hop off the UI thread.
    /// </summary>
    public Task QuiesceAsync(CancellationToken ct)
    {
        _nugetCts?.Cancel();
        var verbCts = _verbCts;
        return verbCts is null ? Task.CompletedTask : Task.Run(() =>
        {
            try { verbCts.Cancel(); } catch (ObjectDisposedException) { /* finished on its own */ }
        }, ct);
    }

    /// <summary>Publishes an outdated-package result as the caution badge + its per-package tooltip; an empty result clears it (so
    /// a target with nothing outstanding never shows a stale warning).</summary>
    internal void ApplyUpdates(IReadOnlyList<NugetUpdateChecker.PackageUpdate> updates)
    {
        if (updates.Count == 0)
        {
            HasUpdates = false;
            UpdatesTooltip = string.Empty;
            _outdatedCount = 0;
            return;
        }

        var sb = new StringBuilder();
        foreach (var u in updates)
            sb.AppendLine(Str.Format("Dotnet.Caution.PackageLineFormat", u.Name, u.Current, u.Latest));

        UpdatesTooltip = sb.ToString().TrimEnd();
        _outdatedCount = updates.Count;
        HasUpdates = true;
    }

    /// <summary>What the person reads after a verb fails: the tail of the transcript the model gets, with why the command ended
    /// early told in the person's language.</summary>
    private static string FailureDetail(DotnetCli.Result result) => DotnetCli.Tail(result.TranscriptWith(
        error => Str.Format("Dotnet.Status.StartFailedFormat", error),
        seconds => Str.Format("Dotnet.Status.SilenceKilledFormat", seconds)));
}

