using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

using CommunityToolkit.Mvvm.Input;

using Nexaflow.Features.Common;
using Nexaflow.Localization;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Shell.Windows;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The Workspaces section of Options: the saved list, edited as row copies and written back on Apply. Draws a
/// <see cref="WorkspacesConfigViewModel"/>, which carries the saved workspaces, which of them a window shows, and the setup a
/// workspace added here is taken through.
/// </summary>
[ViewFor(typeof(WorkspacesConfigViewModel))]
public partial class WorkspaceConfigControl : UserControl, ICustomConfigApply, IConfigChangeTracker
{
    private ObservableCollection<Workspace>? _editWorkspaces;
    private WorkspacesConfig? _config;

    /// <summary>What the page draws: the saved list, which of it a window shows, and the setup a workspace added here is taken through.</summary>
    private WorkspacesConfigViewModel? _model;

    /// <summary>Each editable copy's saved workspace, so Apply writes the edited name, colour and icon onto it without disturbing a
    /// live one.</summary>
    private readonly Dictionary<Workspace, Workspace> _editToOriginal = [];

    /// <summary>Each copy standing for an unsaved clone, and the workspace it is cloned from on Apply (its AI and provider settings).</summary>
    private readonly Dictionary<Workspace, Workspace> _editCloneSource = [];

    public WorkspaceConfigControl()
    {
        InitializeComponent();
        DragReorder.SetCommand(WorkspaceItems, new RelayCommand<ReorderRequest>(Reorder));
    }

    /// <summary>The page drawing <paramref name="model"/>, as the view registry makes it.</summary>
    internal WorkspaceConfigControl(WorkspacesConfigViewModel model) : this() => DataContext = model;

    /// <summary>The shared categorical bank the colour picker offers — the one the ribbon's picker and the project pie draw from.</summary>
    public IReadOnlyList<WorkspaceSwatch> Swatches { get; } = WorkspaceSwatches.Build();

    private NexaWindowViewModel? Shell => (TopLevel.GetTopLevel(this) as NexaWindow)?.ViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not WorkspacesConfigViewModel model) return;
        _model  = model;
        _config = model.Config;
        RebuildEditWorkspaces();
    }

    /// <summary>A colour from the swatch bank, or the legacy palette's where the bank did not resolve.</summary>
    private string RandomSwatchColor()
        => Swatches.Count > 0 ? Swatches[Random.Shared.Next(Swatches.Count)].Hex : WorkspaceStyle.Random().Color;

    /// <summary>(Re)builds the editable row copies from the saved list.</summary>
    private void RebuildEditWorkspaces()
    {
        if (_config is null) return;
        if (_editWorkspaces is not null)
        {
            _editWorkspaces.CollectionChanged -= OnRowsChanged;
            foreach (var row in _editWorkspaces) row.PropertyChanged -= OnRowEdited;
        }

        _editToOriginal.Clear();
        _editCloneSource.Clear();
        _editWorkspaces = [];
        foreach (var saved in _config.Contexts)
        {
            var edit = new Workspace
            {
                Name    = saved.Name,
                Color   = saved.Color,
                Icon    = saved.Icon,
                IsInUse = _model?.Runtimes.HasWindows(saved) == true,   // no Delete for a workspace a window shows
            };
            _editToOriginal[edit] = saved;
            _editWorkspaces.Add(edit);
            edit.PropertyChanged += OnRowEdited;
        }
        _editWorkspaces.CollectionChanged += OnRowsChanged;
        WorkspaceItems.ItemsSource = _editWorkspaces;
        RaiseHasChanges();
    }

    // ── Changes: the panel's Apply is enabled once a row is added, removed, moved or edited ──

    public bool HasChanges => RowsDifferFromSaved();

    public event EventHandler? HasChangesChanged;

    private void RaiseHasChanges() => HasChangesChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>True when the rows no longer stand for the saved list one for one, in order, with the same name, colour and icon.</summary>
    private bool RowsDifferFromSaved()
    {
        if (_config is null || _editWorkspaces is null) return false;

        var saved = _config.Contexts;
        if (saved.Count != _editWorkspaces.Count) return true;

        for (var i = 0; i < saved.Count; i++)
        {
            var edit = _editWorkspaces[i];
            if (!_editToOriginal.TryGetValue(edit, out var original) || !ReferenceEquals(original, saved[i])) return true;
            if (edit.Name != original.Name || edit.Color != original.Color || edit.Icon != original.Icon) return true;
        }
        return false;
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null) foreach (Workspace row in e.NewItems) row.PropertyChanged += OnRowEdited;
        if (e.OldItems is not null) foreach (Workspace row in e.OldItems) row.PropertyChanged -= OnRowEdited;
        RaiseHasChanges();
    }

    private void OnRowEdited(object? sender, PropertyChangedEventArgs e) => RaiseHasChanges();

    public void Apply()
    {
        if (_config is null || _editWorkspaces is null || _model is null) return;

        var saved     = _model.Saved;
        var runtimes  = _model.Runtimes;
        var survivors = new HashSet<Workspace>();
        var ordered   = new List<Workspace>();

        foreach (var edit in _editWorkspaces)
        {
            Workspace original;
            if (_editToOriginal.TryGetValue(edit, out var existing))
            {
                existing.Name  = edit.Name;
                existing.Color = edit.Color;
                existing.Icon  = edit.Icon;
                original = existing;
            }
            else if (_editCloneSource.TryGetValue(edit, out var source))
            {
                original       = saved.CloneWorkspace(source, edit.Name);
                original.Color = edit.Color;
                original.Icon  = edit.Icon;
                _editToOriginal[edit] = original;   // a saved row now, which Configure can resolve
                _editCloneSource.Remove(edit);
            }
            else
            {
                original       = saved.AddWorkspace(edit.Name);
                original.Color = edit.Color;
                original.Icon  = edit.Icon;
                _editToOriginal[edit] = original;
            }
            survivors.Add(original);
            ordered.Add(original);
        }

        // The workspaces deleted here go — never one a window shows, and never the last. One left dormant ends with it.
        foreach (var workspace in saved.Workspaces.ToList())
            if (!survivors.Contains(workspace) && !runtimes.HasWindows(workspace) && saved.RemoveWorkspace(workspace))
                runtimes.Close(workspace);

        // The saved order follows the rows', so the selector and the file agree.
        for (var i = 0; i < ordered.Count; i++)
        {
            var at = saved.Workspaces.IndexOf(ordered[i]);
            if (at >= 0 && at != i) saved.Workspaces.Move(at, i);
        }

        // Writing the list is WorkspaceManager's: it keeps a workspace still in use, which the removal above refused to drop.
        saved.SaveWorkspaces();
        RaiseHasChanges();
    }

    /// <summary>Add Workspace: what was edited is applied first, the new workspace is made, and the setup takes it through its
    /// provider, key and models; the list then shows it at the top.</summary>
    private async void OnAddClick(object? sender, RoutedEventArgs e)
    {
        if (_config is null || _model is null) return;

        Apply();

        var (icon, _) = WorkspaceStyle.Random();
        // A unique name is a fresh, empty config folder, so nothing of a workspace once named the same is picked up.
        var saved     = _model.Saved;
        var workspace = saved.AddWorkspace(saved.UniqueWorkspaceName(Str.Get("Shell.Workspace.DefaultName")));
        workspace.Icon  = icon;
        workspace.Color = RandomSwatchColor();
        saved.Workspaces.Move(saved.Workspaces.Count - 1, 0);
        saved.SaveWorkspaces();

        if (TopLevel.GetTopLevel(this) is Window owner)
            await new SetupWizardWindow(_model.SetupFor(workspace)).ShowDialog(owner);

        RebuildEditWorkspaces();
    }

    /// <summary>The workspace a row's button stands for.</summary>
    private static Workspace? RowOf(object? sender)
        => (sender as Control)?.GetLogicalAncestors().OfType<Control>().Select(c => c.DataContext).OfType<Workspace>().FirstOrDefault();

    private void OnSwatchClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: WorkspaceSwatch swatch } && RowOf(sender) is { } row) row.Color = swatch.Hex;
    }

    /// <summary>Configure the row's workspace: every edit is applied first, so a new or cloned row exists on disk and nothing else
    /// edited is lost, then Options gives way to the workspace's Configure panel.</summary>
    private void OnConfigureClick(object? sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } edit || _config is null) return;

        Apply();
        if (_editToOriginal.TryGetValue(edit, out var original)) Shell?.OpenConfigureFromOptions(original);
    }

    private void OnCloneClick(object? sender, RoutedEventArgs e)
    {
        if (_editWorkspaces is null || RowOf(sender) is not { } edit) return;

        var source = _editToOriginal.TryGetValue(edit, out var original) ? original
                   : _editCloneSource.TryGetValue(edit, out var from)    ? from
                   : null;
        if (source is null) return;   // a new, unsaved workspace has no settings to copy

        var (icon, _) = WorkspaceStyle.Random();
        var clone = new Workspace { Name = edit.Name + " copy", Color = RandomSwatchColor(), Icon = icon };
        _editCloneSource[clone] = source;
        _editWorkspaces.Insert(_editWorkspaces.IndexOf(edit) + 1, clone);
    }

    private void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if (_editWorkspaces is not { Count: > 1 } rows || RowOf(sender) is not { } edit) return;

        var shell = Shell;
        if (_editToOriginal.TryGetValue(edit, out var original) && _model?.Runtimes.HasWindows(original) == true)
        {
            shell?.ShowErrorToast(Str.Get("Shell.Workspace.InUse"));
            return;
        }

        if (shell is null) rows.Remove(edit);
        else shell.ShowConfirmation(Str.Get("Shell.Workspace.Remove.Title"), Str.Format("Shell.Workspace.Remove.AskFormat", edit.Name),
                                    () => rows.Remove(edit), null);
    }

    /// <summary>A row dropped into another gap of the list.</summary>
    private void Reorder(ReorderRequest? request)
    {
        if (_editWorkspaces is null || request?.Item is not Workspace dragged) return;
        var from = _editWorkspaces.IndexOf(dragged);
        if (from < 0) return;
        var to = request.ToIndex > from ? request.ToIndex - 1 : request.ToIndex;
        to = Math.Clamp(to, 0, _editWorkspaces.Count - 1);
        if (to != from) _editWorkspaces.Move(from, to);
    }
}
