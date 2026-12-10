using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>
/// The Projects settings page: the enable switch, the three project-folder locations (each with a folder picker), and the
/// backlog statuses — each one's label, colour and whether it is the terminal "cancelled" state — in the order Progress
/// steps through them. Everything is a working copy, written to the <see cref="ProjectsConfig"/> only by <see cref="Apply"/>,
/// so leaving Options without saving discards it. <see cref="BacklogStatusRules"/> says when the statuses can be saved.
/// </summary>
public sealed partial class ProjectsConfigEditorViewModel : ObservableObject
{
    private readonly ProjectsConfig _config;
    private IShellServices? _shell;
    private bool _loading;

    [ObservableProperty] private bool _enableProjects;
    [ObservableProperty] private string _projectDirectory = string.Empty;
    [ObservableProperty] private string _shelfDirectory = string.Empty;
    [ObservableProperty] private string _archiveDirectory = string.Empty;

    /// <summary>The statuses, top to bottom in the order the Progress button steps through them.</summary>
    public ObservableCollection<BacklogStatusRow> Statuses { get; } = [];

    /// <summary>The <c>Swatch.*</c> keys of the theme's shared colour bank, each status's colour picked from them.</summary>
    public IReadOnlyList<string> SwatchKeys => SwatchPalette.Keys;

    /// <summary>Whether anything differs from the settings as they were opened.</summary>
    public bool HasChanges { get; private set; }

    /// <summary>Whether the statuses can be saved as they stand.</summary>
    public bool IsValid { get; private set; } = true;

    /// <summary><see cref="HasChanges"/> or <see cref="IsValid"/> may have changed.</summary>
    public event EventHandler? Changed;

    public ProjectsConfigEditorViewModel(ProjectsConfig config)
    {
        _config = config;
        _loading = true;
        try
        {
            EnableProjects   = config.EnableProjects;
            ProjectDirectory = config.ProjectDirectory;
            ShelfDirectory   = config.ShelfDirectory;
            ArchiveDirectory = config.ArchiveDirectory;

            Statuses.CollectionChanged += OnStatusesChanged;
            foreach (var status in config.BacklogStatuses) Statuses.Add(new BacklogStatusRow(status));
        }
        finally { _loading = false; }

        Revalidate();
        HasChanges = false;
    }

    /// <summary>The shell whose themed folder picker the Browse buttons open; none (a test), and they open nothing.</summary>
    public void AttachShell(IShellServices shell) => _shell = shell;

    partial void OnEnableProjectsChanged(bool value) => MarkChanged();
    partial void OnProjectDirectoryChanged(string value) => MarkChanged();
    partial void OnShelfDirectoryChanged(string value) => MarkChanged();
    partial void OnArchiveDirectoryChanged(string value) => MarkChanged();

    // ── Folder pickers ──

    [RelayCommand]
    private async Task BrowseProject()
    {
        if (await PickFolder(ProjectDirectory) is { } picked) ProjectDirectory = picked;
    }

    [RelayCommand]
    private async Task BrowseShelf()
    {
        if (await PickFolder(ShelfDirectory) is { } picked) ShelfDirectory = picked;
    }

    [RelayCommand]
    private async Task BrowseArchive()
    {
        if (await PickFolder(ArchiveDirectory) is { } picked) ArchiveDirectory = picked;
    }

    private async Task<string?> PickFolder(string? initial) =>
        _shell is null ? null : await _shell.PickFolderAsync(string.IsNullOrWhiteSpace(initial) ? null : initial, reach: FileReach.ThisComputer);

    // ── Statuses ──

    [RelayCommand]
    private void AddStatus()
    {
        var keys = Statuses.Select(s => s.Key).Concat(_config.BacklogStatuses.Select(s => s.Key)).ToHashSet();
        Statuses.Add(new BacklogStatusRow(BacklogStatusRules.UniqueKey("status", keys))
        {
            Label     = BacklogStatusRules.UniqueLabel(Str.Get("Projects.Config.Projects.NewStatus"), [.. Statuses.Select(s => s.Label)]),
            SwatchKey = "Swatch.Slate",
        });
    }

    [RelayCommand]
    private void RemoveStatus(BacklogStatusRow? row)
    {
        if (row is not null) Statuses.Remove(row);
    }

    [RelayCommand]
    private void MoveStatusUp(BacklogStatusRow? row)
    {
        var at = row is null ? -1 : Statuses.IndexOf(row);
        if (at > 0) Statuses.Move(at, at - 1);
    }

    [RelayCommand]
    private void MoveStatusDown(BacklogStatusRow? row)
    {
        var at = row is null ? -1 : Statuses.IndexOf(row);
        if (at >= 0 && at < Statuses.Count - 1) Statuses.Move(at, at + 1);
    }

    private void OnStatusesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (BacklogStatusRow row in e.OldItems) row.PropertyChanged -= OnStatusChanged;
        if (e.NewItems is not null)
            foreach (BacklogStatusRow row in e.NewItems) row.PropertyChanged += OnStatusChanged;
        Revalidate();
        MarkChanged();
    }

    private void OnStatusChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BacklogStatusRow.HasLabelError)) return;   // the rules' own answer, not an edit

        // Only one terminal state at a time: marking one unmarks whichever was.
        if (e.PropertyName == nameof(BacklogStatusRow.IsTerminalCancelled) && sender is BacklogStatusRow { IsTerminalCancelled: true } marked)
            foreach (var other in Statuses)
                if (!ReferenceEquals(other, marked)) other.IsTerminalCancelled = false;

        if (e.PropertyName is nameof(BacklogStatusRow.Label) or nameof(BacklogStatusRow.IsTerminalCancelled)) Revalidate();
        MarkChanged();
    }

    private void Revalidate()
    {
        var labels = Statuses.Select(s => (string?)s.Label).ToList();
        var faults = BacklogStatusRules.LabelFaults(labels);
        for (var i = 0; i < Statuses.Count; i++) Statuses[i].HasLabelError = faults[i];

        var valid = BacklogStatusRules.CanSave(labels, Statuses.Count(s => s.IsTerminalCancelled));
        if (valid == IsValid) return;
        IsValid = valid;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void MarkChanged()
    {
        if (_loading || HasChanges) return;
        HasChanges = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Writes the working copy into the settings.</summary>
    public void Apply()
    {
        _config.EnableProjects   = EnableProjects;
        _config.ProjectDirectory = ProjectDirectory ?? string.Empty;
        _config.ShelfDirectory   = ShelfDirectory ?? string.Empty;
        _config.ArchiveDirectory = ArchiveDirectory ?? string.Empty;
        _config.BacklogStatuses  = [.. Statuses.Select(s => s.ToModel())];

        HasChanges = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
