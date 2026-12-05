using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Interactivity;

using Nexaflow.Features.Common;
using Nexaflow.Localization;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Shell.Windows;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The first page of a workspace's Configure panel: its name, symbol and colour, edited on a copy and written to the live workspace
/// only on <see cref="Apply"/> — which moves its data folder when the name changes — so closing the panel unapplied discards them.
/// Also exports the workspace's conversations, and deletes it.
/// </summary>
public partial class WorkspaceIdentityControl : UserControl, IConfigChangeTracker, IConfigValidation, ICustomConfigApply
{
    /// <summary>The live workspace being configured (the DataContext the panel gives the page).</summary>
    private Workspace? _target;

    /// <summary>The copy the fields edit.</summary>
    private readonly Workspace _edit = new();

    /// <summary>The saved workspaces: a new name must not be another's, the last one is not deleted, and a rename is written back.</summary>
    private readonly WorkspaceManager _savedWorkspaces;

    /// <summary>The shell of the window the panel is in, whose folder picker lists its workspace's places; null without one.</summary>
    private readonly IShellServices? _windowShell;

    /// <summary>For the XAML previewer, which constructs a page without a session.</summary>
    public WorkspaceIdentityControl() : this(null!, null) { }

    /// <param name="savedWorkspaces">The saved workspaces the edited one is among.</param>
    /// <param name="windowShell">The shell of the window the panel is in, whose folder picker an export goes through.</param>
    public WorkspaceIdentityControl(WorkspaceManager savedWorkspaces, IShellServices? windowShell)
    {
        _savedWorkspaces = savedWorkspaces;
        _windowShell     = windowShell;
        InitializeComponent();
        EditPanel.DataContext  = _edit;
        _edit.PropertyChanged += OnEditChanged;
    }

    /// <summary>The shared categorical bank the colour picker offers — the one the Workspaces list draws from.</summary>
    public IReadOnlyList<WorkspaceSwatch> Swatches { get; } = WorkspaceSwatches.Build();

    private NexaWindowViewModel? Shell => (TopLevel.GetTopLevel(this) as NexaWindow)?.ViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not Workspace target) return;
        _target     = target;
        _edit.Name  = target.Name;
        _edit.Color = target.Color;
        _edit.Icon  = target.Icon;

        // The last workspace cannot be deleted: the button says so rather than failing when pressed.
        var canDelete          = _savedWorkspaces.Workspaces.Count > 1;
        DeleteButton.IsEnabled = canDelete;
        ToolTip.SetTip(DeleteButton, canDelete ? null : Str.Get("Shell.Workspace.LastOne"));

        Revalidate();
        RaiseChanged();
    }

    private void OnEditChanged(object? sender, PropertyChangedEventArgs e)
    {
        Revalidate();
        RaiseChanged();
    }

    // ── Changes: the panel's Apply is enabled while the copy differs from the workspace ──

    public bool HasChanges =>
        _target is not null && (_edit.Name != _target.Name || _edit.Color != _target.Color || _edit.Icon != _target.Icon);

    public event EventHandler? HasChangesChanged;

    private void RaiseChanged() => HasChangesChanged?.Invoke(this, EventArgs.Empty);

    // ── Validation: a name is not empty and is not another workspace's ──

    public bool IsValid { get; private set; } = true;

    public event EventHandler? IsValidChanged;

    private void Revalidate()
    {
        var valid = !string.IsNullOrWhiteSpace(_edit.Name) && !NameCollides(_edit.Name);
        if (valid == IsValid) return;
        IsValid = valid;
        IsValidChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool NameCollides(string name)
        => _savedWorkspaces.Workspaces.Any(
               p => !ReferenceEquals(p, _target) && string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Writes the edits to the live workspace and to disk.</summary>
    public void Apply()
    {
        if (_target is null || !HasChanges || !IsValid) return;

        _target.Color = _edit.Color;
        _target.Icon  = _edit.Icon;
        // Renames the workspace and moves its data folder so its settings follow, and saves the list — the colour and icon just set
        // included, the name unchanged or not.
        _savedWorkspaces.RenameWorkspace(_target, _edit.Name.Trim());

        _edit.Name = _target.Name;   // the name as committed (trimmed), so the copy matches again
        RaiseChanged();
    }

    private void OnSwatchClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: WorkspaceSwatch swatch }) _edit.Color = swatch.Hex;
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (_target is null) return;
        var shell = Shell;

        // The window's own picker, which lists its workspace's places.
        var destination = _windowShell is not null ? await _windowShell.PickFolderAsync()
                        : TopLevel.GetTopLevel(this) is Window owner ? await FolderBrowserWindow.PickAsync(owner)
                        : null;
        if (string.IsNullOrEmpty(destination)) return;

        try
        {
            var exported = ConversationStore.ExportAll(_target.ConversationsDir, destination);
            shell?.ShowInfoToast(Str.Get("Shell.Workspace.Conversations.ExportTitle"),
                exported == 0 ? Str.Get("Shell.Workspace.Conversations.None")
                : exported == 1 ? Str.Format("Shell.Workspace.Conversations.ExportedOneFormat", destination)
                : Str.Format("Shell.Workspace.Conversations.ExportedFormat", exported, destination));
        }
        catch (Exception ex)
        {
            shell?.ShowErrorToast(Str.Format("Shell.Workspace.Conversations.FailedFormat", ex.Message));
        }
    }

    /// <summary>Deleting the workspace: the window asks, and does it.</summary>
    private void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (_target is not null) Shell?.RequestDeleteWorkspace(_target);
    }
}
