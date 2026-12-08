using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nexaflow.Features.Processes.ViewModels;
using Nexaflow.Visuals.Avalonia.Common;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Processes.Views;

/// <summary>
/// Draws a <see cref="ProcessesViewModel"/>: the process list page. What it holds here is only what the grid cannot bind — a
/// header click handed to the page's own sort, the row menu opened about the row it was asked over, the tree's keys, and when
/// the page is on screen, which is when it samples.
/// <para>
/// On screen means loaded and in a window that is not minimized: a page behind another tab leaves the visual tree, but a
/// minimized window keeps its tree, so a watcher on the window pauses the once-a-second sampling while it is down.
/// </para>
/// </summary>
[ViewFor(typeof(ProcessesViewModel))]
public partial class ProcessesView : UserControl, IDisposable
{
    private readonly ProcessesViewModel? _model;
    private WindowMinimizeWatcher? _minimizeWatcher;

    public ProcessesView() => InitializeComponent();

    public ProcessesView(ProcessesViewModel model) : this()
    {
        _model = model;
        DataContext = model;

        ProcList.SortRequested    += OnSortRequested;
        ProcList.ContextRequested += OnRowContextRequested;
        // Ahead of the grid's own keys: in the tree, Right and Left open and close a branch rather than moving across.
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_model is null) return;
        _model.OnActivated();
        _minimizeWatcher = WindowMinimizeWatcher.Attach(this,
            minimized => { if (minimized) _model.OnDeactivated(); else _model.OnActivated(); });
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        _model?.OnDeactivated();
        _minimizeWatcher?.Dispose();
        _minimizeWatcher = null;
    }

    /// <summary>The page orders its rows itself — a tree sorts within each branch — so a header click is handed to it.</summary>
    private void OnSortRequested(object? sender, NexaGridSortEventArgs e)
    {
        e.Handled = true;
        if (e.Column.SortKey is { Length: > 0 } key) _model?.SortByCommand.Execute(key);
    }

    /// <summary>The row menu: about the row under the pointer, which it selects, or — from the keyboard — the selected row.</summary>
    private void OnRowContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_model is null) return;
        e.Handled = true;

        var row = e.Source is StyledElement hit ? PointerMenus.ItemUnder<NexaGridRow>(hit, ProcList)?.Item as ProcessRowViewModel : null;
        if (row is not null) _model.SelectedRow = row;
        else row = _model.SelectedRow;
        if (row is null || Resources["RowMenu"] is not ContextMenu menu) return;

        PointerMenus.OpenAt(menu, ProcList, row);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_model is null || e.KeyModifiers != KeyModifiers.None) return;
        if (e.Source is not Visual source || !ProcList.IsVisualAncestorOf(source) && !ReferenceEquals(source, ProcList)) return;
        if (_model.SelectedRow is not { } row) return;

        switch (e.Key)
        {
            case Key.Right when _model.TreeMode:
                _model.ExpandOrEnterCommand.Execute(row);
                e.Handled = true;
                break;
            case Key.Left when _model.TreeMode:
                _model.CollapseOrLeaveCommand.Execute(row);
                e.Handled = true;
                break;
            case Key.Delete:
                _model.KillCommand.Execute(row);
                e.Handled = true;
                break;
        }
        if (e.Handled && _model.SelectedRow is { } now) ProcList.ScrollIntoView(now);
    }

    /// <summary>The page closed: sampling stops for good.</summary>
    public void Dispose()
    {
        _minimizeWatcher?.Dispose();
        _model?.Dispose();
        GC.SuppressFinalize(this);
    }
}
