using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Projects.ClientTools;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Interaction;
using Nexaflow.Localization;
using System.Collections.ObjectModel;
using System.IO;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>
/// The Projects page: one bucket's projects (Projects, Shelf or Archives) listed from its folder, the one selected shown in
/// the summary pane, and the ways out of it — open its detail tab or its folder, archive or shelve an active project, or
/// reactivate one put away, which moves its folder in the background and lists the bucket again once it lands.
/// </summary>
public partial class ProjectsViewModel : ObservableObject, IPageViewModel
{
    private readonly ProjectsConfig  _config;
    private readonly IShellServices? _shell;

    /// <summary>Every project in the bucket, whatever a search narrows the list to.</summary>
    public ObservableCollection<ProjectSummaryItem> Projects { get; } = [];

    /// <summary>The rows the list shows: <see cref="Projects"/> as a search narrows them, in the same order.</summary>
    public RangeObservableCollection<ProjectSummaryItem> ShownProjects { get; } = new();

    [ObservableProperty] private ProjectSummaryItem? _selectedProject;
    [ObservableProperty] private int _projectCount;
    [ObservableProperty] private bool _isEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanArchiveOrShelf), nameof(CanReactivate))]
    private ProjectBucket _selectedBucket = ProjectBucket.Projects;

    /// <summary>A project's folder is being moved: the summary pane says so in its place until the move lands.</summary>
    [ObservableProperty] private bool _isMoving;
    [ObservableProperty] private string _movingMessage = string.Empty;

    /// <summary>In the Projects bucket a project can be archived or shelved…</summary>
    public bool CanArchiveOrShelf => SelectedBucket.IsActive();

    /// <summary>…in Shelf or Archives it can be reactivated.</summary>
    public bool CanReactivate => !SelectedBucket.IsActive();

    /// <summary>Open Project was asked for: the project's absolute folder path. Wired by the registration.</summary>
    public event Action<string>? OpenProjectRequested;

    /// <summary>Open Files was asked for: the project's absolute folder path. Wired by the registration.</summary>
    public event Action<string>? OpenFilesRequested;

    public ProjectsViewModel(ProjectsConfig config, IShellServices? shell = null)
    {
        _config   = config;
        _shell    = shell;
        IsEnabled = config.EnableProjects;
        if (IsEnabled) Load();
    }

    partial void OnSelectedBucketChanged(ProjectBucket value)
    {
        if (IsEnabled) Load();
    }

    /// <summary>The folder the bucket on screen reads from.</summary>
    private string Root => _config.RootOf(SelectedBucket);

    private ProjectOperations Operations => new(_config, Root);

    [RelayCommand]
    private void Refresh()
    {
        if (IsEnabled) Load();
    }

    /// <summary>Shown again with no parameters (its tab re-clicked): reads the projects again.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (pageParams.Count == 0) Refresh();
    }

    /// <summary>
    /// Lists the bucket from its folder. A reload replaces every row — on a bucket switch too, where a search of the old
    /// bucket would describe projects no longer on screen — so a search is dropped with it.
    /// </summary>
    private void Load()
    {
        ClearSearch();

        IReadOnlyList<ProjectSummary> summaries;
        try { summaries = Operations.GetProjectSummaries(); }
        catch (IOException)                 { summaries = []; }   // the bucket's folder cannot be listed
        catch (UnauthorizedAccessException) { summaries = []; }

        SelectedProject = null;
        Projects.Clear();
        foreach (var summary in summaries) Projects.Add(new ProjectSummaryItem(summary));
        ShownProjects.ReplaceAll(Projects);

        ProjectCount    = Projects.Count;
        SelectedProject = Projects.FirstOrDefault();
    }

    // ── Open ──

    [RelayCommand]
    private void OpenProject(ProjectSummaryItem? item)
    {
        if ((item ?? SelectedProject)?.FolderPath is { } path) OpenProjectRequested?.Invoke(path);
    }

    [RelayCommand]
    private void OpenFiles(ProjectSummaryItem? item)
    {
        if ((item ?? SelectedProject)?.FolderPath is { } path) OpenFilesRequested?.Invoke(path);
    }

    // ── Move (archive / shelf / reactivate) ──

    [RelayCommand]
    private void Archive(ProjectSummaryItem? item) => _ = MoveProjectAsync(item, ProjectBucket.Archive);

    [RelayCommand]
    private void Shelf(ProjectSummaryItem? item) => _ = MoveProjectAsync(item, ProjectBucket.Shelf);

    [RelayCommand]
    private void Reactivate(ProjectSummaryItem? item) => _ = MoveProjectAsync(item, ProjectBucket.Projects);

    /// <summary>Moves the project's folder into <paramref name="bucket"/>'s with the shell's safe background copy-then-delete,
    /// then lists the bucket on screen again. Says whether the folder arrived; false at once when nothing can be moved (no project,
    /// no shell, one move already under way, or no folder set for the bucket).</summary>
    internal Task<bool> MoveProjectAsync(ProjectSummaryItem? item, ProjectBucket bucket)
    {
        item ??= SelectedProject;
        if (item is null || _shell is null || IsMoving) return Task.FromResult(false);

        var targetRoot = _config.RootOf(bucket);
        if (string.IsNullOrWhiteSpace(targetRoot)) { _shell.ShowError(Str.Get("Projects.Move.TargetNotConfigured")); return Task.FromResult(false); }

        MovingMessage = Str.Get("Projects.Move.InProgress");
        IsMoving      = true;
        var landed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _shell.MoveFolderInBackground(item.FolderPath, Path.Combine(targetRoot, item.FolderName), MovingMessage, ok =>
        {
            IsMoving = false;
            if (!ok) _shell.ShowError(Str.Format("Projects.Move.FailedFormat", item.DisplayName));
            Load();
            landed.SetResult(ok);
        });
        return landed.Task;
    }

    // ── IPageViewModel ──

    public string GetContext() =>
        ProjectReadouts.ListContext(IsEnabled, SelectedBucket, Summaries(), SelectedProject?.Summary);

    /// <summary>Scope = the folder root the current bucket reads from, so two Projects tabs on different buckets stay
    /// distinguishable when pinned together.</summary>
    public string? GetSecurityContext() => Root;

    /// <summary>The folder of the projects shown, with everything under it.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFolder(Root);

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new DelegateClientTool(
            "list_projects",
            "List every project in the current bucket (active / shelf / archive) with its display name, "
          + "folder, backlog count and last-modified time.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                if (!IsEnabled)
                    return Task.FromResult(ToolResult.Error("The Projects feature is disabled for this workspace."));
                if (Projects.Count == 0)
                    return Task.FromResult(ToolResult.Ok("no projects", $"No projects in the {SelectedBucket} bucket."));

                return Task.FromResult(ToolResult.Ok($"{Projects.Count} project(s)", ProjectReadouts.ProjectList(Summaries())));
            }),

        new DelegateClientTool(
            "read_project",
            "Read one project in full: its description, completion criteria and every backlog item "
          + "(title, status, detail). Identify it by folder name or display name; defaults to the "
          + "selected project.",
            [new ClientToolParameter("project",
                "Folder name or display name of the project. Optional — defaults to the selected project.",
                Required: false)],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                if (!IsEnabled)
                    return Task.FromResult(ToolResult.Error("The Projects feature is disabled for this workspace."));

                var key  = ToolArgs.Str(args, "project", "name", "folder", "id");
                var item = key is null
                    ? SelectedProject
                    : Projects.FirstOrDefault(p =>
                          string.Equals(p.FolderName,  key, StringComparison.OrdinalIgnoreCase)
                       || string.Equals(p.DisplayName, key, StringComparison.OrdinalIgnoreCase));
                if (item is null)
                    return Task.FromResult(ToolResult.Error(
                        key is null ? "No project is selected."
                                    : $"No project named '{key}' in the {SelectedBucket} bucket."));
                try
                {
                    return Task.FromResult(ToolResult.Ok($"read '{item.DisplayName}'", Operations.GetProjectReadout(item.FolderName)));
                }
                catch (Exception ex)
                {
                    return Task.FromResult(ToolResult.Error($"Could not read '{item.DisplayName}': {ex.Message}"));
                }
            }),

        // ── Refreshing and opening (ProjectListTools) ──
        .. ProjectListTools.For(this),
    ];

    private IReadOnlyList<ProjectSummary> Summaries() => [.. Projects.Select(p => p.Summary)];

    /// <summary>Runs <paramref name="act"/> on the UI thread, where the page is changed from.</summary>
    internal Task RunOnUiAsync(Action act)
    {
        if (_shell is not null) return _shell.RunOnUiAsync(act);
        act();
        return Task.CompletedTask;
    }

    /// <summary>Runs <paramref name="act"/> on the UI thread, where the page is changed from, and gives what it comes to.</summary>
    internal Task<T> RunOnUiAsync<T>(Func<Task<T>> act) => _shell is not null ? _shell.RunOnUiAsync(act) : act();
}
