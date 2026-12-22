using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Projects.ClientTools;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Interaction;
using Nexaflow.Localization;
using Nexaflow.Markdown.Editing;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using System.Collections.ObjectModel;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>
/// The tabbed project detail editor (Project Details + Backlog). Markdown description, a completion-criteria list, and a
/// backlog in the order it is worked through — each item with its markdown detail and a configurable status (a forward
/// "Progress" step plus an any-status dropdown), reordered by dragging. Opening a legacy (pre-2.0) project prompts to
/// upgrade; until upgraded the editor is read-only. Two AI buttons open a new conversation seeded with the item and the
/// project folder.
/// </summary>
public partial class ProjectDetailViewModel : ObservableObject, IPageViewModel
{
    private readonly ProjectOperations _svc;
    private readonly ProjectsConfig    _config;
    private readonly IShellServices?   _shell;
    private readonly IAIService?       _ai;
    private readonly string            _projectPath;

    public string FolderName { get; }

    /// <summary>The workspace config — the status dropdown lists its statuses, and each item resolves its own through it.</summary>
    public ProjectsConfig Config => _config;

    /// <summary>Whether the workspace has a model to take a task or plan one: General Intelligence. Null without an AI service.</summary>
    public IAiAbilityGate? Answering { get; }

    /// <summary>The tab closed: stops watching the project's files, and lets go of <see cref="Answering"/>, which follows the
    /// workspace's models.</summary>
    public void Release()
    {
        foreach (var watch in _watches) watch.Dispose();
        _watches.Clear();
        Overview.Leave();
        Tasks.Release();
        Answering?.Dispose();
    }

    // ── Project header ──
    [ObservableProperty] private string  _projectName  = string.Empty;

    /// <summary>The project's description, shown and written in by its editor; written in, it is saved as the header.</summary>
    public EditedDocument DescriptionDocument { get; } = new();

    /// <summary>The project's description, whole — markdown. Setting it loads the description's document in its place.</summary>
    public string Description
    {
        get => DescriptionDocument.ToString();
        set
        {
            if (!string.Equals(DescriptionDocument.ToString(), value ?? string.Empty, StringComparison.Ordinal)) DescriptionDocument.Load(value);
        }
    }

    [ObservableProperty] private string  _lastModified = string.Empty;
    [ObservableProperty] private string? _solutionFile;

    /// <summary>0 = Project Details, 1 = Backlog. Defaulted in <see cref="Load"/>.</summary>
    [ObservableProperty] private int _selectedTabIndex;

    // ── Legacy-schema upgrade gating ──
    [ObservableProperty] private bool _needsUpgrade;

    /// <summary>Why the project's file cannot be read, or null when it can. While it cannot, the page is read-only.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnreadable), nameof(ReadFailureText))]
    private string? _readFailure;

    public bool IsUnreadable => ReadFailure is not null;

    /// <summary>What the page's banner says while the file cannot be read.</summary>
    public string ReadFailureText => ReadFailure is { } why ? Str.Format("Projects.File.UnreadableFormat", why) : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditable))]
    [NotifyCanExecuteChangedFor(nameof(SaveItemCommand), nameof(MoveBacklogItemCommand))]
    private bool _isReadOnly;

    /// <summary>Inverse of <see cref="IsReadOnly"/> — bound to the editors' IsEnabled.</summary>
    public bool IsEditable => !IsReadOnly;

    public ObservableCollection<CompletionCriterionViewModel> CompletionCriteria { get; } = [];

    /// <summary>Every backlog item, in the backlog's order, whatever a search narrows the board to.</summary>
    public RangeObservableCollection<BacklogItemViewModel> Backlog { get; } = [];

    /// <summary>The rows the board shows: <see cref="Backlog"/> as a search narrows it, in the same order.</summary>
    public RangeObservableCollection<BacklogItemViewModel> ShownBacklog { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveItemCommand))]
    private BacklogItemViewModel? _selectedItem;

    [ObservableProperty] private string _newTodoTitle = string.Empty;

    public event Action<string>? OpenFilesRequested;

    private bool _loading;

    public ProjectDetailViewModel(ProjectOperations ops, ProjectsConfig config, string folderName,
                                  IShellServices? shell = null, IAIService? ai = null, ProjectVisits? visits = null, ProjectPreferences? preferences = null,
                                                                AgentTaskRunner? runner = null)
    {
        _svc         = ops;
        _config      = config;
        FolderName   = folderName;
        _shell       = shell;
        _ai          = ai;
        Answering    = ai?.Gate(AiAbility.GeneralIntelligence);
        Overview     = new ProjectOverviewViewModel(this, ops, shell, ai, visits);
        Plans        = new ProjectPlansViewModel(this, new ProjectPlans(ops, folderName), shell);
        Tasks        = new ProjectTasksViewModel(this, ops, shell, runner);
        Memory       = new ProjectMemoryViewModel(this, new ProjectMemory(ops, folderName, preferences), shell);
        _projectPath = System.IO.Path.Combine(ops.RootPath, folderName);
        DescriptionDocument.Changed += (_, _) => DescriptionWritten();
        Load();

        var nothingYet = string.IsNullOrWhiteSpace(Description) && Backlog.Count == 0 && CompletionCriteria.Count == 0;
        SelectedTabIndex = nothingYet ? DetailsTab : OverviewTab;
    }

    /// <summary>The tabs, in the order they stand.</summary>
    public const int OverviewTab = 0;
    public const int DetailsTab  = 1;
    public const int BacklogTab  = 2;
    public const int PlansTab    = 3;
    public const int MemoryTab   = 4;
    public const int TasksTab    = 5;

    /// <summary>What the Overview tab shows.</summary>
    public ProjectOverviewViewModel Overview { get; }

    partial void OnSelectedTabIndexChanged(int value) => ShowOverview();

    /// <summary>Brings the overview up to date, while it is the tab that shows.</summary>
    private void ShowOverview()
    {
        if (SelectedTabIndex != OverviewTab) return;
        ShowOverviewItems();
        _ = Overview.ShowConversationsAsync();
    }

    private void ShowOverviewItems()
    {
        if (SelectedTabIndex == OverviewTab) Overview.Show(IsUnreadable ? [] : Activity(), Backlog, Tasks.AllRuns);
    }

    /// <summary>Shows an item in the backlog, selected; false when the backlog has none with that id.</summary>
    internal bool ShowItem(Guid id)
    {
        if (Backlog.FirstOrDefault(row => row.Id == id) is not { } row) return false;
        if (!IsShown(row)) ClearSearch();
        SelectedItem     = row;
        SelectedTabIndex = BacklogTab;
        return true;
    }

    internal void OpenConversation(string id) => _shell?.OpenTab("Conversation", new() { ["conversationId"] = id });

    [RelayCommand]
    private void Refresh() => Load();

    /// <summary>Shown again with no parameters (its tab re-clicked): reads the project again.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (pageParams.Count == 0) Refresh();
    }

    /// <summary>Reads the project afresh: what a search narrowed is shown again, and edits not saved are let go.</summary>
    private void Load()
    {
        ClearSearch();
        SelectedItem = null;
        Backlog.Clear();
        ShowProject();
        ShowOverview();

        if (NeedsUpgrade) _ = PromptUpgradeAsync();
    }

    /// <summary>The project's files changed: shows what they now say, keeping every edit on the page not yet saved, the item
    /// selected and the search. While they cannot be read the page keeps what it shows, read-only.</summary>
    public void ReadAgain()
    {
        if (!TryRead(out var info)) return;
        Show(info);
        ShowOverviewItems();
    }

    private void ShowProject() => Show(TryRead(out var info) ? info : new ProjectInfo { Name = FolderName });   // shown while it cannot be read: never saved

    private bool TryRead(out ProjectInfo info)
    {
        info = null!;
        try { info = _svc.GetProjectInfo(FolderName); }
        catch (ProjectFileException ex) { ReadFailure = ex.Reason; }
        catch (ArgumentException)       { ReadFailure = Str.Get("Projects.File.FolderGone"); }

        if (info is not null) ReadFailure = null;
        NeedsUpgrade = info is { SchemaVersion: < ProjectInfo.CurrentSchemaVersion };
        IsReadOnly   = NeedsUpgrade || IsUnreadable;
        if (info is not null) WatchFiles();
        return info is not null;
    }

    private void Show(ProjectInfo info)
    {
        _loading = true;
        try
        {
            Overview.Of(info.Id);
            ProjectName  = string.IsNullOrWhiteSpace(info.Name) ? FolderName : info.Name;
            Description  = info.Description;
            SolutionFile = info.SolutionFile;
            LastModified = ProjectTimes.Shown(info.LastUpdate);

            if (!info.CompletionCriteria.Select(c => (c.Text, c.Status)).SequenceEqual(CompletionCriteria.Select(c => (c.Text, c.Status))))
            {
                CompletionCriteria.Clear();
                foreach (var c in info.CompletionCriteria)
                    CompletionCriteria.Add(new CompletionCriterionViewModel(c, OnCriteriaChanged));
            }

            ShowBacklog(info.Backlog);
            Plans.Refresh();
            Memory.Refresh();
            Tasks.Refresh();
        }
        finally { _loading = false; }
    }

    /// <summary>Brings the board to <paramref name="items"/>, each row it already has kept and brought up to date. A row whose item was
    /// deleted elsewhere stays while it holds edits not saved: saving puts the item back.</summary>
    private void ShowBacklog(IReadOnlyList<BacklogItem> items)
    {
        var selected = SelectedItem;
        var held     = Backlog.ToDictionary(row => row.Id);
        var rows     = new List<BacklogItemViewModel>(items.Count);
        foreach (var item in items)
        {
            if (held.Remove(item.Id, out var row)) row.TakeSaved(item);
            rows.Add(row ?? new BacklogItemViewModel(item, this));
        }
        rows.AddRange(held.Values.Where(row => row.HasUnsavedChanges));

        Backlog.MatchTo<BacklogItemViewModel>(rows, row => row, ReferenceEqualityComparer.Instance, (_, _) => true);
        Narrow(_filter);
        SelectedItem = selected is not null && Backlog.Contains(selected) ? selected : null;   // a list lets go of a row that moves
    }

    private readonly List<IDisposable> _watches = [];

    /// <summary>Follows the project's files, so what the assistant or another window changes shows here: each folder once it is there.</summary>
    private void WatchFiles()
    {
        if (_shell is null) return;
        foreach (var folder in ProjectStore.FoldersOf(_projectPath))
            if (_watched.Add(folder)) _watches.Add(_shell.WatchFolder(folder, _ => ReadAgain()));
    }

    private readonly HashSet<string> _watched = [];

    /// <summary>Saves by <paramref name="save"/> and says when the project last changed. One that has stopped being readable since
    /// the page read it is left as it is: the page keeps what it shows, read-only, and says why. What is no longer there to change —
    /// an item deleted elsewhere — is not saved, and the page is brought up to date.</summary>
    internal bool TrySave(Action save)
    {
        try
        {
            save();
            LastModified = ProjectTimes.Shown(_svc.GetLastUpdate(FolderName));
            WatchFiles();
            return true;
        }
        catch (ProjectFileException ex)
        {
            ReadFailure = ex.Reason;
            IsReadOnly  = true;
            return false;
        }
        catch (ArgumentException)
        {
            ReadAgain();
            return false;
        }
    }

    // ── Legacy upgrade ──

    private async Task PromptUpgradeAsync()
    {
        if (_shell is null) return;   // no shell (e.g. tests) → leave read-only, banner offers Upgrade
        var ok = await _shell.ConfirmAsync(
            Str.Get("Projects.Detail.UpgradeTitle"),
            Str.Get("Projects.Detail.UpgradeMessage"),
            Str.Get("Projects.Detail.Upgrade"), Str.Get("Projects.Detail.UpgradeKeep"));
        if (ok) UpgradeSchema();
    }

    [RelayCommand]
    private void Upgrade() => UpgradeSchema();

    private void UpgradeSchema()
    {
        if (TrySave(() => _svc.UpgradeSchema(FolderName)))
            Load();   // NeedsUpgrade/IsReadOnly clear
    }

    // ── Header saves ──

    partial void OnProjectNameChanged(string value) => SaveHeader();

    /// <summary>The description changed — written in, or loaded: said again, and saved with the header.</summary>
    private void DescriptionWritten()
    {
        OnPropertyChanged(nameof(Description));
        SaveHeader();
    }

    private void SaveHeader()
    {
        if (_loading || IsReadOnly) return;
        TrySave(() => _svc.ModifyProjectHeader(FolderName, ProjectName, Description));
    }

    // ── Completion criteria ──

    private void OnCriteriaChanged()
    {
        if (_loading || IsReadOnly) return;
        SaveCriteria(CompletionCriteria);
    }

    private bool SaveCriteria(IEnumerable<CompletionCriterionViewModel> criteria)
        => TrySave(() => _svc.SetCompletionCriteria(FolderName, criteria.Select(c => c.ToModel()).ToList()));

    [RelayCommand]
    private void AddCriterion()
    {
        if (IsReadOnly) return;
        var added = new CompletionCriterionViewModel(OnCriteriaChanged);
        if (SaveCriteria(CompletionCriteria.Append(added))) CompletionCriteria.Add(added);
    }

    [RelayCommand]
    private void RemoveCriterion(CompletionCriterionViewModel? c)
    {
        if (c is null || IsReadOnly) return;
        if (SaveCriteria(CompletionCriteria.Where(other => other != c))) CompletionCriteria.Remove(c);
    }

    // ── Backlog ──

    /// <summary>Saves the selected item's title and detail — offered while it holds edits not yet saved.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveItem))]
    private void SaveItem()
    {
        if (SelectedItem is not null) SaveBacklogItem(SelectedItem);
    }

    private bool CanSaveItem() => !IsReadOnly && SelectedItem is { HasUnsavedChanges: true };

    /// <summary>Saves the item's title, detail and what it waits on; false when they could not be.</summary>
    internal bool SaveBacklogItem(BacklogItemViewModel vm)
    {
        if (_loading || IsReadOnly || !TrySave(() => _svc.SaveToDo(FolderName, vm.ToModel()))) return false;
        TakeSaved(vm);
        return !vm.HasUnsavedChanges;
    }

    /// <summary>An item's title or detail changed: whether Save is offered may have too.</summary>
    internal void ItemEdited(BacklogItemViewModel vm)
    {
        if (ReferenceEquals(vm, SelectedItem)) SaveItemCommand.NotifyCanExecuteChanged();
    }

    internal bool CanProgress(string statusKey) => _svc.CanProgress(statusKey);

    internal void ProgressItem(BacklogItemViewModel vm)
    {
        if (IsReadOnly) return;
        if (TrySave(() => _svc.ProgressToDo(FolderName, vm.Id))) TakeSaved(vm);
    }

    internal void SetItemStatus(BacklogItemViewModel vm, string statusKey)
    {
        if (_loading || IsReadOnly) return;
        if (TrySave(() => _svc.SetToDoStatus(FolderName, vm.Id, statusKey))) TakeSaved(vm);
    }

    internal void SetItemAssignee(BacklogItemViewModel vm, BacklogAssignee assignee)
    {
        if (_loading || IsReadOnly) return;
        if (TrySave(() => _svc.AssignToDo(FolderName, vm.Id, assignee))) TakeSaved(vm);
    }

    /// <summary>Shows the item as it was just saved, with its dates.</summary>
    private void TakeSaved(BacklogItemViewModel vm)
    {
        try
        {
            if (_svc.GetToDo(FolderName, vm.Id) is { } saved) vm.TakeSaved(saved);
            if (vm.Plan is not null) Plans.Refresh();   // where a plan stands is where its items do
        }
        catch (ProjectFileException ex)
        {
            ReadFailure = ex.Reason;
            IsReadOnly  = true;
        }
    }

    [RelayCommand]
    private void AddTodo()
    {
        if (IsReadOnly) return;
        var title = NewTodoTitle.Trim();
        if (string.IsNullOrEmpty(title)) return;
        BacklogItem? created = null;
        if (!TrySave(() => created = _svc.GetToDo(FolderName, _svc.AddToDo(FolderName, title))) || created is null) return;
        var vm = new BacklogItemViewModel(created, this);
        Backlog.Add(vm);
        if (IsShown(vm)) ShownBacklog.Add(vm);
        SelectedItem = vm;
        NewTodoTitle = string.Empty;
    }

    [RelayCommand]
    private async Task DeleteTodo(BacklogItemViewModel? item)
    {
        if (item is null || IsReadOnly) return;
        if (_shell is null) return;   // no shell (e.g. tests) → nothing can confirm, so nothing is deleted
        if (!await _shell.ConfirmAsync(Str.Get("Projects.Detail.DeleteTitle"),
                Str.Format("Projects.Detail.DeleteMessageFormat", item.Title),
                Str.Get("Projects.Detail.Delete"), Str.Get("Projects.Detail.Cancel")))
            return;

        DeleteBacklogItem(item);
    }

    /// <summary>Takes <paramref name="item"/> out of the project and the board, without asking: what the Delete button does once confirmed.
    /// False when the project's file could not be written, and the item stays.</summary>
    internal bool DeleteBacklogItem(BacklogItemViewModel item)
    {
        if (IsReadOnly || !TrySave(() => _svc.RemoveToDo(FolderName, item.Id))) return false;
        Backlog.Remove(item);
        ShownBacklog.Remove(item);
        if (SelectedItem == item) SelectedItem = null;
        return true;
    }

    /// <summary>
    /// Moves an item dragged on the board to where it was dropped — the order the backlog is worked through, saved with the
    /// project. Offered while the whole board shows: a drop between two rows of a narrowed board would not say where the
    /// item goes among the ones hidden.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanReorderBacklog))]
    private void MoveBacklogItem(ReorderRequest? request)
    {
        if (request?.Item is not BacklogItemViewModel item || !CanReorderBacklog(request)) return;

        var from = Backlog.IndexOf(item);
        if (from < 0) return;
        var to = Math.Clamp(request.ToIndex > from ? request.ToIndex - 1 : request.ToIndex, 0, Backlog.Count - 1);
        if (to == from) return;

        if (!TrySave(() => _svc.MoveToDo(FolderName, item.Id, to))) return;
        Backlog.Move(from, to);
        ShownBacklog.Move(from, to);
    }

    private bool CanReorderBacklog(ReorderRequest? request) => !IsReadOnly && !IsSearchActive;

    [RelayCommand]
    private void OpenFiles()
        => OpenFilesRequested?.Invoke(_projectPath);

    // ── AI buttons ──

    [RelayCommand]
    private Task TaskToAi(BacklogItemViewModel? item) => StartAiConversation(item, plan: false);

    [RelayCommand]
    private Task PlanWithAi(BacklogItemViewModel? item) => StartAiConversation(item, plan: true);

    private async Task StartAiConversation(BacklogItemViewModel? item, bool plan)
    {
        item ??= SelectedItem;
        if (item is null || _shell is null || _ai is null) return;

        var project = Guid.Empty;
        if (!TrySave(() => project = _svc.GetProjectId(FolderName))) return;

        var request = BacklogAiRequest.For(plan, ProjectConversations.OriginOf(project, item.Id), ProjectName, _projectPath, item.Title, item.StatusLabel, item.Description);
        try { await _ai.SaveConversationAsync(request.Conversation); } catch { return; }

        _shell.OpenTab("Conversation", new()
        {
            ["conversationId"] = request.Conversation.Id,
            ["initialPrompt"]  = request.Prompt,
        });
    }

    // ── IPageViewModel ──

    public string GetContext() => IsUnreadable ? ProjectReadouts.UnreadableContext(ProjectName, ReadFailure!) : ProjectReadouts.DetailContext(
        ProjectName, NeedsUpgrade, Description,
        [.. CompletionCriteria.Select(c => c.ToModel())],
        [.. Backlog.Select(b => new ProjectReadouts.BacklogLine(b.Title, b.StatusLabel, b.Assignee, b.SavedWaitingOn))])
        + "\n\n" + ProjectReadouts.Plans(PlanLines()) + "\n\n" + ProjectReadouts.Steering(Memory.Notes);

    /// <summary>Scope = this project's folder path, so two Project Detail tabs stay distinguishable when pinned together
    /// and the tools act only within this project.</summary>
    public string? GetSecurityContext() => _projectPath;

    /// <summary>The project's folder, with everything under it.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFolder(_projectPath);

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new DelegateClientTool(
            "read_project",
            "Read this project in full: its description, completion criteria and every backlog item "
          + "(title, status, markdown detail).",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                try
                {
                    return Task.FromResult(ToolResult.Ok($"read '{ProjectName}'", _svc.GetProjectReadout(FolderName)));
                }
                catch (Exception ex)
                {
                    return Task.FromResult(ToolResult.Error($"Could not read the project: {ex.Message}"));
                }
            }),

        new DelegateClientTool(
            "read_backlog_item",
            "Read one backlog item's full detail (title, status and markdown description). Identify it by "
          + "title or id; defaults to the selected item.",
            [new ClientToolParameter("item",
                "Backlog item title or id. Optional — defaults to the selected item.",
                Required: false)],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                if (Backlog.Count == 0)
                    return Task.FromResult(ToolResult.Error(IsUnreadable
                        ? $"The project's file cannot be read: {ReadFailure}"
                        : "This project has no backlog items."));

                var key = ToolArgs.Str(args, "item", "title", "id");
                var vm  = key is null
                    ? SelectedItem ?? Backlog[0]
                    : Backlog.FirstOrDefault(b =>
                          string.Equals(b.Id.ToString(), key, StringComparison.OrdinalIgnoreCase)
                       || string.Equals(b.Title,         key, StringComparison.OrdinalIgnoreCase));
                if (vm is null)
                    return Task.FromResult(ToolResult.Error($"No backlog item matching '{key}'."));

                return Task.FromResult(ToolResult.Ok($"read '{vm.Title}'",
                    ProjectReadouts.BacklogItem(_svc.GetToDo(FolderName, vm.Id) ?? vm.ToModel(), vm.StatusLabel)));
            }),

        // ── Writing the project (ProjectDetailTools) ──
        .. ProjectDetailTools.For(this),
        .. ProjectPlanTools.For(this),
        .. ProjectMemoryTools.For(this),
        .. AgentTaskTools.For(this),
    ];

    /// <summary>The project's history, oldest first.</summary>
    internal IReadOnlyList<ProjectActivityEntry> Activity() => _svc.GetActivity(FolderName);

    /// <summary>Runs <paramref name="act"/>, a tool's, on the UI thread, where the page is changed from, and gives what it says. What it
    /// changes is recorded as the assistant's.</summary>
    internal Task<ToolResult> RunOnUiAsync(Func<ToolResult> act)
    {
        return _shell is null ? Task.FromResult(AsAgent()) : _shell.RunOnUiAsync(() => Task.FromResult(AsAgent()));

        ToolResult AsAgent() => _svc.ActingAs(ProjectActor.Agent, act);
    }
}
