using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nexaflow.Session.Models;

public enum TaskStatus { Running, Completed, Failed, Stopped, Paused }

/// <summary>
/// A piece of work the app is doing in the background, as its activity list shows it: what it is, how it stands, and what it
/// is doing now. A job — set going by a workspace's assistant, or handed to the workspace by one of its pages — also names its
/// workspace and can be stopped. One that can pause (<see cref="Pausing"/>) is paused there, and then resumed or deleted; one
/// whose work so far can be seen (<see cref="OpenSoFar"/>) opens it while paused.
/// </summary>
public partial class BackgroundTask : ObservableObject
{
    [ObservableProperty] private string _description = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStop), nameof(CanPause), nameof(CanResume), nameof(CanOpen), nameof(CanDelete), nameof(IsPaused))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand), nameof(PauseCommand), nameof(ResumeCommand), nameof(OpenCommand), nameof(DeleteCommand))]
    private TaskStatus _status = TaskStatus.Running;

    public DateTime StartedAt { get; set; } = DateTime.Now;

    /// <summary>The workspace it is a job of; null for work the app does of its own accord.</summary>
    public WorkspaceRuntime? Workspace { get; init; }

    /// <summary>Stops it, for work that can be stopped; null for work that cannot.</summary>
    public CancellationTokenSource? Stopping { get; init; }

    /// <summary>Pauses and resumes it, for a job that can pause; null for work that cannot.</summary>
    public JobPause? Pausing { get; init; }

    /// <summary>Opens what it has done so far, for a job whose work can be seen while it is paused; null otherwise. Run on the UI thread.</summary>
    public Action? OpenSoFar { get; init; }

    /// <summary>What it is doing now, where it says: the step a picture has reached, say.</summary>
    [ObservableProperty] private string? _detail;

    /// <summary>How long it has run, as of the last <see cref="Tick"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ElapsedText))]
    private TimeSpan _elapsed;

    /// <summary>How long it has run, as a clock shows it: minutes and seconds, and hours once it reaches one.</summary>
    public string ElapsedText => Elapsed.TotalHours >= 1 ? Elapsed.ToString(@"h\:mm\:ss") : Elapsed.ToString(@"m\:ss");

    public bool CanStop => Stopping is not null && Status == TaskStatus.Running;

    public bool IsPaused => Status == TaskStatus.Paused;

    public bool CanPause => Pausing is not null && Status == TaskStatus.Running;

    public bool CanResume => Pausing is not null && Status == TaskStatus.Paused;

    public bool CanOpen => OpenSoFar is not null && Status == TaskStatus.Paused;

    public bool CanDelete => Stopping is not null && Status == TaskStatus.Paused;

    /// <summary>Brings <see cref="Elapsed"/> up to <paramref name="now"/>.</summary>
    public void Tick(DateTime now) => Elapsed = now - StartedAt;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop() => Stopping!.Cancel();

    /// <summary>Pauses it: the work it has under way is let go, to be done again when it resumes.</summary>
    [RelayCommand(CanExecute = nameof(CanPause))]
    private void Pause() => Pausing!.Pause();

    [RelayCommand(CanExecute = nameof(CanResume))]
    private void Resume() => Pausing!.Resume();

    /// <summary>Opens what it has done so far; it stays paused.</summary>
    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void Open() => OpenSoFar!();

    /// <summary>Abandons it while it is paused, and what it has done so far with it.</summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete() => Stopping!.Cancel();
}
