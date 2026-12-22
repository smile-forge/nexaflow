using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// Runs projects' tasks, one at a time in each project. A run belongs to the workspace and not to a page, so closing the project's tab
/// leaves it working. It touches no window: it is given what it needs, and leaves everything it does on disk.
/// </summary>
[FeatureService]
public sealed class AgentTaskRunner(IShellServices shell, IAIService ai)
{
    private readonly Dictionary<string, LiveTaskRun> _live = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A run began or ended, in the project's folder named. Raised on the UI thread.</summary>
    public event Action<string>? RunsChanged;

    /// <summary>The run going on in the project at <paramref name="projectDir"/> from here, or null.</summary>
    public LiveTaskRun? RunningIn(string projectDir) => _live.GetValueOrDefault(projectDir);

    /// <summary>Starts <paramref name="task"/> and returns with it under way, or null when the project has a run going already, here or in
    /// another Nexaflow. Called on the UI thread, where the pages it works on are made.</summary>
    /// <exception cref="ProjectFileException">The run's record cannot be written.</exception>
    public LiveTaskRun? Start(ProjectOperations ops, string folderName, AgentTask task)
    {
        var projectDir = Path.Combine(ops.RootPath, folderName);
        var tasks      = new AgentTasks(ops, folderName);
        if (_live.ContainsKey(projectDir) || tasks.Hold() is not { } held) return null;

        LiveTaskRun run;
        try
        {
            run = new LiveTaskRun(task, tasks, shell, ops.Now);
            tasks.Save(run.Record);
            tasks.RecordRun(run.Record, started: true);
        }
        catch { held.Dispose(); throw; }

        _live[projectDir] = run;
        _ = CarryOutAsync(run, tasks, task, projectDir, held);
        RunsChanged?.Invoke(projectDir);
        return run;
    }

    private async Task CarryOutAsync(LiveTaskRun run, AgentTasks tasks, AgentTask task, string projectDir, IDisposable held)
    {
        run.Asked += () => shell.ShowNotification(Str.Format("Projects.Tasks.AsksFormat", task.Title));
        var remote = shell.RegisterMediatedTask(new MediatedTaskRegistration(Str.Format("Projects.Tasks.RunningFormat", task.Title), new TaskRemote(run, task.Title, projectDir, shell)));
        var pages  = ai.RestoreContextPages(new ConversationRecord
        {
            Context =
            [
                new ContextRef { PageKind = "ProjectDetail", PageParams = new() { ["path"] = projectDir } },
                new ContextRef { PageKind = "FileSystem", PageParams = new() { ["mode"] = "path", ["path"] = projectDir, ["label"] = Path.GetFileName(projectDir) } },
            ],
        });
        try
        {
            var models = pages.Select(page => page.GetOrCreateViewModel()).OfType<IPageViewModel>().ToList();
            foreach (var used in models.OfType<ILoadsWhenUsed>()) await used.EnsureLoadedAsync();
            foreach (var model in models) await ReadyAsync(model, run.Stopping);
            await run.RunAsync(ai, new TaskPage(task, projectDir, models), TimeProvider.System);
        }
        catch (Exception ex) { run.Fail(ex.Message); }   // the pages could not be made or read: the run ends and says so
        finally
        {
            tasks.RecordRun(run.Record, started: false);
            foreach (var page in pages) page.RaiseClosed();
            remote?.Dispose();
            held.Dispose();
            _live.Remove(projectDir);
        }
        RunsChanged?.Invoke(projectDir);
        shell.ShowNotification(Str.Format("Projects.Tasks.EndedFormat", task.Title, ProjectWords.State(run.Record.State)));
    }

    /// <summary>How long a page is given to read what it shows.</summary>
    private static readonly TimeSpan _pageReads = TimeSpan.FromSeconds(30);

    /// <summary>Done once <paramref name="page"/> has read what it tells the assistant, as a request made on it waits: a folder's page not
    /// yet at its folder can work on no file.</summary>
    /// <exception cref="TimeoutException">It has not in good time.</exception>
    private static async Task ReadyAsync(IPageViewModel page, CancellationToken stopping)
    {
        if (page.IsContextReady || page is not System.ComponentModel.INotifyPropertyChanged says) return;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Heard(object? sender, System.ComponentModel.PropertyChangedEventArgs changed)
        {
            if (page.IsContextReady) ready.TrySetResult();
        }
        says.PropertyChanged += Heard;
        try
        {
            if (page.IsContextReady) return;
            await ready.Task.WaitAsync(_pageReads, stopping);
        }
        catch (OperationCanceledException) { }   // stopped: the run ends as it begins, saying so
        finally { says.PropertyChanged -= Heard; }
    }
}

/// <summary>What the window's status area shows of a run: which task, and a way to it and to stop it.</summary>
public sealed class TaskRemote(LiveTaskRun run, string title, string projectDir, IShellServices shell)
{
    public string Title { get; } = title;

    public System.Windows.Input.ICommand StopCommand { get; } = new CommunityToolkit.Mvvm.Input.RelayCommand(run.Stop);

    public System.Windows.Input.ICommand ShowCommand { get; } = new CommunityToolkit.Mvvm.Input.RelayCommand(() =>
        shell.OpenTab("ProjectDetail", new() { ["path"] = projectDir }));
}
