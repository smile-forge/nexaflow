using System.Collections.ObjectModel;

using Avalonia.Controls;
using Avalonia.Interactivity;

using Nexaflow.Features.Common;
using Nexaflow.Localization;

namespace Nexaflow.Shell.Controls;

/// <summary>One tab a fresh window opens for the workspace, as the Default tabs page lists it. <see cref="Source"/> is the live
/// descriptor, kept for the surviving set on Apply.</summary>
public sealed class DefaultTabRow
{
    public required DefaultTabDescriptor Source { get; init; }

    public required string Display { get; init; }
}

/// <summary>
/// The Default tabs page of the Configure panel: the tabs a fresh window opens for the workspace
/// (<see cref="Workspace.DefaultTabs"/>), which the user can delete, and the workspace's opt-out from the last-session restore
/// offer (<see cref="Workspace.SuppressSessionRestore"/>). A tabset is captured elsewhere (the workspace icon's "Use Tabset as
/// Default"); this page only prunes. Edits a copy and writes it to the live workspace and to disk on <see cref="Apply"/>, so
/// closing the panel unapplied discards the deletions.
/// </summary>
public partial class WorkspaceDefaultTabsControl : UserControl, IConfigChangeTracker, ICustomConfigApply
{
    private readonly ObservableCollection<DefaultTabRow> _rows = [];
    private Workspace? _target;
    private bool _dirty;

    /// <summary>True while the page is filled in, so that is not taken for an edit.</summary>
    private bool _loading;

    /// <summary>The saved workspaces, written back when the edited tabset is applied.</summary>
    private readonly WorkspaceManager _savedWorkspaces;

    /// <summary>For the XAML previewer, which constructs a page without a session.</summary>
    public WorkspaceDefaultTabsControl() : this(null!) { }

    /// <param name="savedWorkspaces">The saved workspaces the edited one is among, written back on <see cref="Apply"/>.</param>
    public WorkspaceDefaultTabsControl(WorkspaceManager savedWorkspaces)
    {
        _savedWorkspaces = savedWorkspaces;
        InitializeComponent();
        RowsList.ItemsSource = _rows;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not Workspace target) return;
        _target = target;
        LoadRows();
    }

    private void LoadRows()
    {
        _rows.Clear();
        if (_target is not null)
        {
            var split = _target.DefaultTabs.Any(t => t.Pane == 1);   // panes are named only when a split was captured
            foreach (var tab in _target.DefaultTabs)
                _rows.Add(new DefaultTabRow { Source = tab, Display = Describe(tab, split) });
        }
        EmptyText.IsVisible = _rows.Count == 0;

        _loading = true;
        NoSessionRestoreCheck.IsChecked = _target?.SuppressSessionRestore ?? false;
        _loading = false;
    }

    private static string Describe(DefaultTabDescriptor tab, bool split)
    {
        var title = string.IsNullOrWhiteSpace(tab.Title) ? tab.PageKind : tab.Title!;
        return split
            ? Str.Format("Shell.Workspace.DefaultTabs.RowFormat", title,
                         tab.Pane == 1 ? Str.Get("Shell.Workspace.DefaultTabs.RightPane") : Str.Get("Shell.Workspace.DefaultTabs.LeftPane"))
            : title;
    }

    private void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DefaultTabRow row }) return;
        _rows.Remove(row);
        EmptyText.IsVisible = _rows.Count == 0;
        MarkEdited();
    }

    /// <summary>The session-restore opt-out, held on the page until Apply like a removed row.</summary>
    private void OnNoSessionRestoreChanged(object? sender, RoutedEventArgs e)
    {
        if (!_loading) MarkEdited();
    }

    private void MarkEdited()
    {
        _dirty = true;
        HasChangesChanged?.Invoke(this, EventArgs.Empty);
    }

    // ── Changes: the panel's Apply is enabled once a row is removed or the opt-out moves ──

    public bool HasChanges => _dirty;

    public event EventHandler? HasChangesChanged;

    /// <summary>Writes the pruned list and the opt-out to the live workspace and to disk.</summary>
    public void Apply()
    {
        if (_target is null || !_dirty) return;
        _target.DefaultTabs            = _rows.Select(r => r.Source).ToList();
        _target.SuppressSessionRestore = NoSessionRestoreCheck.IsChecked == true;

        // Opting out drops a session already recorded, so applying it ends the offer rather than waiting for the next close to clear it.
        if (_target.SuppressSessionRestore) _target.LastSessionTabs = null;

        _savedWorkspaces.SaveWorkspaces();
        _dirty = false;
        HasChangesChanged?.Invoke(this, EventArgs.Empty);
    }
}
