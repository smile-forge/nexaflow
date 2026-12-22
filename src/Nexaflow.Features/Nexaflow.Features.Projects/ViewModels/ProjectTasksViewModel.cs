using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Interaction;
using Nexaflow.Localization;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>A call a run made, as its review lists it.</summary>
public sealed record RunCallLine(string When, string Tool, string Summary, bool Failed);

/// <summary>A run of a task, as the page shows it: made afresh each time the run changes.</summary>
public sealed class TaskRunViewModel(AgentTaskRun run)
{
    public AgentTaskRun Run { get; } = run;
    public Guid Id => Run.Id;

    public string Heading => $"{ProjectWords.State(Run.State)}  ·  {ProjectTimes.Shown(Run.Started)}";
    public string Used    => Str.Format("Projects.Tasks.UsedFormat", (Run.Worked + 59) / 60, Run.Steps);

    public bool IsLive     => Run.IsLive;
    public bool IsWaiting  => Run.Question is not null;
    public bool NeedsReview => !Run.IsLive && !Run.Reviewed;

    public string Why   => Run.Question?.Why ?? string.Empty;
    public string Asked => string.Join("\n\n", (Run.Question?.Calls ?? []).Select(call => $"{call.Tool}\n{call.Arguments}"));

    public bool HasReport => Run.Report.Length > 0;
    public EditedDocument Report { get; } = new(run.Report);

    public IReadOnlyList<RunCallLine> Calls { get; } = [.. run.Calls.Select(call => new RunCallLine(ProjectTimes.Shown(call.At), call.Tool, call.Summary, call.Failed))];
    public bool HasCalls => Calls.Count > 0;
    public string FilesText => string.Join("\n", Run.Files);
    public bool HasFiles => Run.Files.Count > 0;
}

/// <summary>The Tasks tab: work the person hands the assistant to do by itself — what each task may do, started by hand, answered
/// where it asks, and looked over when it ends.</summary>
public sealed partial class ProjectTasksViewModel : ObservableObject
{
    private readonly ProjectDetailViewModel _page;
    private readonly ProjectOperations _ops;
    private readonly IShellServices? _shell;
    private readonly AgentTaskRunner? _runner;
    private readonly string _projectDir;
    private LiveTaskRun? _live;
    private (TaskRunState, int, bool) _shownLive;

    /// <summary>The tasks themselves, for the assistant's tools, which write them as this tab does.</summary>
    internal AgentTasks Tasks { get; }

    /// <summary>Every run listed, newest first, the one going on as it stands.</summary>
    internal IReadOnlyList<AgentTaskRun> AllRuns { get; private set; } = [];

    public RangeObservableCollection<AgentTaskViewModel> Rows { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveTaskCommand), nameof(StartTaskCommand))]
    private AgentTaskViewModel? _selected;

    /// <summary>The selected task's runs, newest first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRuns))]
    private IReadOnlyList<TaskRunViewModel> _runs = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRun))]
    private TaskRunViewModel? _selectedRun;

    public bool HasRuns => Runs.Count > 0;
    public bool HasRun  => SelectedRun is not null;

    /// <summary>The selected task's run while it waits to be answered, or null.</summary>
    [ObservableProperty] private TaskRunViewModel? _waiting;

    /// <summary>What the run going on is doing and what it has used, or empty.</summary>
    [ObservableProperty] private string _progress = string.Empty;

    [ObservableProperty] private string _unreadableText = string.Empty;
    [ObservableProperty] private bool _isEmpty = true;

    internal ProjectTasksViewModel(ProjectDetailViewModel page, ProjectOperations ops, IShellServices? shell, AgentTaskRunner? runner)
    {
        (_page, _ops, _shell, _runner) = (page, ops, shell, runner);
        Tasks       = new AgentTasks(ops, page.FolderName);
        _projectDir = System.IO.Path.Combine(ops.RootPath, page.FolderName);
        if (_runner is not null) _runner.RunsChanged += OnRunsChanged;
    }

    /// <summary>The page closed; a run going on carries on.</summary>
    internal void Release()
    {
        if (_runner is not null) _runner.RunsChanged -= OnRunsChanged;
        Follow(null);
    }

    private void OnRunsChanged(string projectDir)
    {
        if (string.Equals(projectDir, _projectDir, StringComparison.OrdinalIgnoreCase)) _page.ReadAgain();
    }

    private void Follow(LiveTaskRun? run)
    {
        if (ReferenceEquals(run, _live)) return;
        if (_live is not null) _live.Changed -= OnLiveChanged;
        _live = run;
        if (_live is not null) _live.Changed += OnLiveChanged;
    }

    private void OnLiveChanged()
    {
        if (_live is not { } run) return;
        ShowProgress();
        if ((run.Record.State, run.Record.Calls.Count, run.Record.Question is null) != _shownLive) Refresh();
        StartTaskCommand.NotifyCanExecuteChanged();
    }

    private void ShowProgress() => Progress = _live is not { Record.IsLive: true } run ? string.Empty
        : Str.Format("Projects.Tasks.ProgressFormat", ProjectWords.State(run.Record.State), run.Record.Worked / 60, run.Record.Steps, run.Record.State == TaskRunState.Waiting ? string.Empty : run.Doing).TrimEnd(' ', '·');

    /// <summary>Reads the tasks and runs again and shows them, keeping what is typed and not saved.</summary>
    public void Refresh()
    {
        Follow(_runner?.RunningIn(_projectDir));
        var selected = Selected;
        var run      = SelectedRun?.Id;
        var (tasks, unreadable) = Tasks.Read();
        UnreadableText = unreadable.Count == 0 ? string.Empty : Str.Format("Projects.Tasks.UnreadableFormat", string.Join(", ", unreadable));
        AllRuns = [.. Tasks.Runs().Select(one => _live?.Record.Id == one.Id ? _live.Record : one)];
        if (_live is { } live) _shownLive = (live.Record.State, live.Record.Calls.Count, live.Record.Question is null);

        var held = Rows.ToDictionary(row => row.Id);
        var rows = new List<AgentTaskViewModel>();
        foreach (var task in tasks)
        {
            if (held.Remove(task.Id, out var row)) row.TakeSaved(task);
            row ??= new AgentTaskViewModel(task, isNew: false, TaskEdited);
            row.RowNote = AllRuns.FirstOrDefault(one => one.Task == task.Id) is { } last
                ? $"{ProjectWords.State(last.State)}  ·  {ProjectTimes.Shown(last.Started)}" : Str.Get("Projects.Tasks.NeverRun");
            rows.Add(row);
        }
        rows.InsertRange(0, held.Values.Where(row => row.HasUnsavedChanges));
        Rows.MatchTo<AgentTaskViewModel>(rows, row => row, ReferenceEqualityComparer.Instance, (_, _) => true);
        IsEmpty  = rows.Count == 0;
        Selected = selected is not null && rows.Contains(selected) ? selected : null;
        ShowRuns(run);
        ShowProgress();
        StartTaskCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedChanged(AgentTaskViewModel? value) => ShowRuns(null);

    private void ShowRuns(Guid? selected)
    {
        Runs        = Selected is not { } task ? [] : [.. AllRuns.Where(run => run.Task == task.Id).Select(run => new TaskRunViewModel(run))];
        SelectedRun = Runs.FirstOrDefault(run => run.Id == selected) ?? Runs.FirstOrDefault();
        Waiting     = Runs.FirstOrDefault(run => run.IsWaiting);
    }

    private void TaskEdited(AgentTaskViewModel row)
    {
        if (!ReferenceEquals(row, Selected)) return;
        SaveTaskCommand.NotifyCanExecuteChanged();
        StartTaskCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Selects a task; false when there is none with that id.</summary>
    internal bool ShowTask(Guid id)
    {
        if (Rows.FirstOrDefault(row => row.Id == id) is not { } row) return false;
        Selected = row;
        return true;
    }

    // ── Tasks ──

    [RelayCommand]
    private void NewTask() => Begin(new AgentTask());

    /// <summary>Begins a task, for the person to look over and save.</summary>
    internal void Begin(AgentTask task)
    {
        if (_page.IsReadOnly) return;
        var row = new AgentTaskViewModel(task, isNew: true, TaskEdited);
        Rows.Insert(0, row);
        IsEmpty  = false;
        Selected = row;
    }

    [RelayCommand(CanExecute = nameof(CanSaveTask))]
    private void SaveTask()
    {
        if (Selected is not { } row) return;
        AgentTask? saved = null;
        if (_page.TrySave(() => saved = Tasks.Save(row.ToModel())) && saved is not null) row.TakeSaved(saved, justSaved: true);
        Refresh();
    }

    private bool CanSaveTask() => !_page.IsReadOnly && Selected is { HasUnsavedChanges: true } row && !string.IsNullOrWhiteSpace(row.Title);

    [RelayCommand]
    private async Task DeleteTask()
    {
        if (Selected is not { } row || _page.IsReadOnly) return;
        if (!row.IsNew)
        {
            if (_shell is null || !await _shell.ConfirmAsync(Str.Get("Projects.Tasks.DeleteTitle"), Str.Format("Projects.Tasks.DeleteFormat", row.Saved.Title),
                                                             Str.Get("Projects.Detail.Delete"), Str.Get("Projects.Detail.Cancel"))) return;
            if (!_page.TrySave(() => Tasks.Delete(row.Id))) return;
        }
        Rows.Remove(row);
        Refresh();
    }

    // ── Runs ──

    /// <summary>Starts the selected task as it is saved.</summary>
    [RelayCommand(CanExecute = nameof(CanStartTask))]
    private void StartTask()
    {
        if (Selected is not { } row || _runner is null) return;
        LiveTaskRun? started = null;
        if (!_page.TrySave(() => started = _runner.Start(_ops, _page.FolderName, row.Saved))) return;
        if (started is null) _shell?.ShowNotification(Str.Get("Projects.Tasks.OneAtATime"));
        Refresh();
        if (started is not null) SelectedRun = Runs.FirstOrDefault(run => run.Id == started.Record.Id) ?? SelectedRun;
    }

    /// <summary>A task saved as the page shows it, with something to do, while the project has no run going on.</summary>
    private bool CanStartTask() => !_page.IsReadOnly && _runner is not null && _live is not { Record.IsLive: true }
                                && Selected is { HasUnsavedChanges: false } row && !string.IsNullOrWhiteSpace(row.Saved.Text);

    [RelayCommand] private void StopRun() => _live?.Stop();
    [RelayCommand] private void Allow() => _live?.Answer(allow: true);
    [RelayCommand] private void AllowAlways() => _live?.Answer(allow: true, always: true);
    [RelayCommand] private void Refuse() => _live?.Answer(allow: false);

    /// <summary>The person has looked the shown run over.</summary>
    [RelayCommand]
    private void MarkReviewed()
    {
        if (SelectedRun is not { NeedsReview: true } shown || _page.IsReadOnly) return;
        shown.Run.Reviewed = true;
        _page.TrySave(() => Tasks.Save(shown.Run));
        _page.ReadAgain();
    }
}
