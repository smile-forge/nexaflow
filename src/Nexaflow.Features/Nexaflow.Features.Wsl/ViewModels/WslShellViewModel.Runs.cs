using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Interaction;
using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.IO.Terminal;
using Nexaflow.Localization;

namespace Nexaflow.Features.Wsl.ViewModels;

/// <summary>What the shell chrome holds for a WSL shell while its tab is out of sight: drawn by the view marked as drawing it.</summary>
public sealed record WslShellRemote(WslShellViewModel Shell);

// ── Long commands, out of sight ───────────────────────────────────────────────
//
// A command left running while the person works elsewhere is not forgotten: while its tab is out of sight the shell chrome holds a small
// remote for it — what runs, for how long, a way to stop it and a way back (WslShellRemote, the mediated-task mechanism Audio's
// background play uses) — and once it ends, after long enough to matter, the person is told how it ended. A command can also be run with
// no terminal at all, in the background (BackgroundRun), and the page lists those runs with what they printed.
public sealed partial class WslShellViewModel
{
    private readonly WslConfig _config;
    private readonly ShellCommandTiming _timing = new(() => DateTime.UtcNow);

    // The remote in the shell chrome while the tab is out of sight with something to show; null otherwise.
    private IDisposable? _remote;
    private IUiTimer? _remoteClock;

    /// <summary>Whether the page is in view: its tab is the one its pane shows. A page with no tab is taken as in view.</summary>
    private bool IsShown => Tab?.IsActive ?? true;

    /// <summary>The command running now, as the remote names it; null at a prompt.</summary>
    public string? RunningCommand => _timing.Running;

    /// <summary>How long the running command has run, as the remote shows it.</summary>
    public string RunningFor => TerminalAssistantText.DescribeElapsed(_timing.Elapsed);

    /// <summary>Whether a command is running — what the remote is shown for.</summary>
    public bool IsCommandRunning => _timing.Running is not null;

    private void OnCommandBegan(string command)
    {
        HideCompletions();
        _timing.Began(command);
        OnRunningChanged();
    }

    /// <summary>The prompt is back: the command that ran is told about when it ran long and its shell was out of sight.</summary>
    private void OnCommandEnded()
    {
        if (_timing.Ended(_session.LastExitCode) is { } finished
            && !IsShown && finished.Took >= TimeSpan.FromSeconds(Math.Max(0, _config.NotifyAfterSeconds)))
            Tell(finished);
        OnRunningChanged();
    }

    private void Tell(FinishedCommand finished)
    {
        var took = TerminalAssistantText.DescribeElapsed(finished.Took);
        var said = finished switch
        {
            { Failed: true }         => Str.Format("Wsl.Command.FailedFormat", finished.Command, DistroName, finished.ExitCode!, took),
            { ExitCode: null }       => Str.Format("Wsl.Command.EndedFormat", finished.Command, DistroName, took),
            _                        => Str.Format("Wsl.Command.SucceededFormat", finished.Command, DistroName, took),
        };
        if (Tab is { } tab) _shell.ShowNotification(said, tab);
        else _shell.ShowNotification(said);
    }

    private void OnRunningChanged()
    {
        OnPropertyChanged(nameof(RunningCommand));
        OnPropertyChanged(nameof(RunningFor));
        OnPropertyChanged(nameof(IsCommandRunning));
        ReconcileRemote();
    }

    /// <summary>
    /// Whether the shell chrome holds the remote: while the tab is out of sight and something runs here — a command, or folders kept in
    /// sync. Brought back into view, the page
    /// takes it back; closed, the page lets it go.
    /// </summary>
    private void ReconcileRemote()
    {
        bool wanted = !_disposed && !IsShown && (IsCommandRunning || IsSyncing);
        if (wanted && _remote is null)
        {
            _remote = _shell.RegisterMediatedTask(new MediatedTaskRegistration(Str.Format("Wsl.Remote.DescriptionFormat", DistroName),
                                                                               new WslShellRemote(this)));
            _remoteClock ??= _shell.CreateUiTimer(TimeSpan.FromSeconds(1), () => OnPropertyChanged(nameof(RunningFor)));
            _remoteClock.Start();
        }
        else if (!wanted && _remote is not null)
        {
            _remote.Dispose();
            _remote = null;
            _remoteClock?.Stop();
        }
        if (Tab is { } page) page.Icon = wanted && IsCommandRunning ? "⏳" : WslShellTabRegistration.TabIcon;
    }

    /// <summary>Brings the shell's tab into view — the remote's way back.</summary>
    [RelayCommand]
    private void ShowShell()
    {
        if (Tab?.PageParams is { } reopen) _shell.OpenTab(WslShellTabRegistration.StaticPageKind, reopen, Tab);
    }

    /// <summary>Interrupts the running command (Ctrl+C) — the remote's way to stop it from wherever the person is.</summary>
    [RelayCommand]
    private void InterruptCommand() => SendCtrlC();

    // ── Commands run in the background ────────────────────────────────────

    /// <summary>The commands run in the background from this page, newest first.</summary>
    public ObservableCollection<BackgroundRun> BackgroundRuns { get; } = [];

    /// <summary>Whether any have been run — the panel lists them only then.</summary>
    public bool HasBackgroundRuns => BackgroundRuns.Count > 0;

    /// <summary>
    /// Runs <paramref name="command"/> in the distro with no terminal, in the shell's folder, as a job of the workspace's — the shell stays
    /// free, and the person is told when it ends. Whether it was started: a folder the distro cannot run programs in starts nothing.
    /// </summary>
    public bool RunInBackground(string command)
    {
        command = command.Trim();
        if (command.Length == 0) return false;
        if (_session.Route.Files.GetProgramHost(CurrentPath) is not { } host)
        {
            _shell.ShowError(Str.Format("Wsl.Run.NoHostFormat", ShownPath));
            return false;
        }

        var run = new BackgroundRun(_shell, host, command, CurrentPath, DistroName, Tab);
        BackgroundRuns.Insert(0, run);
        _shell.StartWorkspaceJob(run);
        return true;
    }

    /// <summary>Runs a history entry again, in the background.</summary>
    [RelayCommand]
    private void RerunInBackground(string? command)
    {
        if (!string.IsNullOrWhiteSpace(command)) RunInBackground(command);
    }

    /// <summary>Stops a run from its page.</summary>
    [RelayCommand]
    private void StopRun(BackgroundRun? run) => run?.Stop();

    /// <summary>The finished runs, cleared from the list.</summary>
    [RelayCommand]
    private void ClearFinishedRuns()
    {
        foreach (var run in BackgroundRuns.Where(r => !r.IsRunning).ToList()) BackgroundRuns.Remove(run);
    }

    /// <summary>The run whose output is shown in its card; null while none is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RunOutputVisible), nameof(ShownRunTitle))]
    private BackgroundRun? _shownRun;

    /// <summary>What the shown run printed, as its card shows it.</summary>
    [ObservableProperty] private string _shownRunOutput = string.Empty;

    /// <summary>Whether a run's output card is up.</summary>
    public bool RunOutputVisible => ShownRun is not null;

    /// <summary>What the run's card is headed with: the command it ran.</summary>
    public string ShownRunTitle => ShownRun?.Command ?? string.Empty;

    partial void OnShownRunChanged(BackgroundRun? oldValue, BackgroundRun? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= OnShownRunPrinted;
        if (newValue is not null) newValue.PropertyChanged += OnShownRunPrinted;
        ShownRunOutput = newValue?.ReadOutput() ?? string.Empty;
    }

    private void OnShownRunPrinted(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BackgroundRun.LastLine) or nameof(BackgroundRun.State) && ShownRun is { } run)
            ShownRunOutput = run.ReadOutput();
    }

    [RelayCommand]
    private void ShowRun(BackgroundRun? run) => ShownRun = run;

    [RelayCommand]
    private void CloseRun() => ShownRun = null;

    /// <summary>What the shown run printed, copied.</summary>
    [RelayCommand]
    private async Task CopyRunOutput()
    {
        if (ShownRun is { } run) await _shell.Clipboard.WriteAsync(ComposedPayload.OfText(run.ReadOutput()));
    }
}
