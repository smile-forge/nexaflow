using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Threading;
using Avalonia.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Shell.Models;
using Nexaflow.Shell.Services;
using Nexaflow.Localization;
using TaskStatus = Nexaflow.Session.Models.TaskStatus;

namespace Nexaflow.Shell.ViewModels;

/// <summary>
/// The jobs a window's workspace has running in the background, as its AI bar shows them: a pill that counts them, opening a
/// list of each — what it is doing and for how long — with Stop, and Pause, Resume, Open and Delete for a job that allows them. Drawn
/// from the app's background tasks: the workspace's jobs, set going by its assistant or handed over by its pages, running or paused.
/// The list's clocks tick while there is something on it. It listens to the
/// app-wide list weakly, so a window that closes leaves nothing behind.
/// </summary>
public sealed partial class WorkspaceBackgroundTasks : ObservableObject,
    IWeakEventSubscriber<NotifyCollectionChangedEventArgs>, IWeakEventSubscriber<PropertyChangedEventArgs>
{
    private readonly BackgroundActivityManager _tasks;
    private readonly Func<WorkspaceRuntime?> _workspace;
    private readonly DispatcherTimer _clock;

    /// <param name="tasks">The app's background tasks.</param>
    /// <param name="workspace">The window's workspace now.</param>
    public WorkspaceBackgroundTasks(BackgroundActivityManager tasks, Func<WorkspaceRuntime?> workspace)
    {
        _tasks     = tasks;
        _workspace = workspace;
        _clock     = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => Tick();

        WeakEvents.CollectionChanged.Subscribe(tasks.Tasks, this);
        foreach (var task in tasks.Tasks) Watch(task);
        Refresh();
    }

    /// <summary>The workspace's jobs, running or paused, newest first.</summary>
    public ObservableCollection<BackgroundTask> Jobs { get; } = [];

    /// <summary>Whether the list is open.</summary>
    [ObservableProperty] private bool _isOpen;

    /// <summary>Whether the workspace has any job running: the pill shows only then.</summary>
    public bool Any => Jobs.Count > 0;

    /// <summary>What the pill says.</summary>
    public string Label => Jobs.Count == 1
        ? Str.Get("Shell.BackgroundTasks.CountOne")
        : Str.Format("Shell.BackgroundTasks.CountFormat", Jobs.Count);

    /// <summary>Takes the list again: a task started, ended, or the window's workspace changed.</summary>
    public void Refresh()
    {
        var workspace = _workspace();
        var had       = Any;
        Jobs.Clear();
        if (workspace is not null)
        foreach (var task in _tasks.JobsOf(workspace))
        Jobs.Add(task);

        if (Jobs.Count == 0) IsOpen = false;
        Tick();
        _clock.IsEnabled = Jobs.Count > 0;
        if (Any != had) OnPropertyChanged(nameof(Any));
        OnPropertyChanged(nameof(Label));
    }

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen && Any;

    private void Tick()
    {
        var now = DateTime.Now;
        foreach (var task in Jobs) task.Tick(now);
    }

    void IWeakEventSubscriber<NotifyCollectionChangedEventArgs>.OnEvent(object? sender, WeakEvent ev, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is { } added)
            foreach (BackgroundTask task in added) Watch(task);
        Refresh();
    }

    /// <summary>Follows a job's status, so the list drops it when it ends. Work the app does of its own accord is never listed.</summary>
    private void Watch(BackgroundTask task)
    {
        if (task.Workspace is not null)
            WeakEvents.ThreadSafePropertyChanged.Subscribe(task, this);
    }

    void IWeakEventSubscriber<PropertyChangedEventArgs>.OnEvent(object? sender, WeakEvent ev, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BackgroundTask.Status)) Refresh();
    }
}
