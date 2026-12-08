using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Features.Processes.ViewModels;
using Nexaflow.Visuals.Avalonia.Common;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Processes.Views;

/// <summary>
/// Draws a <see cref="ProcessDetailViewModel"/>: one process's details page. What it holds here is only what the grids cannot
/// bind — a Modules header click handed to the page's own sort, each section's row menu opened about the row it was asked
/// over, and when the page is on screen, which is when it samples (a minimized window pauses it, as the list's does).
/// </summary>
[ViewFor(typeof(ProcessDetailViewModel))]
public partial class ProcessDetailView : UserControl, IDisposable
{
    private readonly ProcessDetailViewModel? _model;
    private WindowMinimizeWatcher? _minimizeWatcher;

    public ProcessDetailView() => InitializeComponent();

    public ProcessDetailView(ProcessDetailViewModel model) : this()
    {
        _model = model;
        DataContext = model;

        ModuleList.SortRequested += OnModuleSortRequested;
        ThreadList.ContextRequested += (_, e) => OpenRowMenu(ThreadList, "ThreadMenu", e);
        ModuleList.ContextRequested += (_, e) => OpenRowMenu(ModuleList, "ModuleMenu", e);
        HandleList.ContextRequested += (_, e) => OpenRowMenu(HandleList, "HandleMenu", e);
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

    private void OnModuleSortRequested(object? sender, NexaGridSortEventArgs e)
    {
        e.Handled = true;
        if (e.Column.SortKey is { Length: > 0 } key) _model?.SortModulesCommand.Execute(key);
    }

    /// <summary>A section's row menu: about the row under the pointer, which it selects, or — from the keyboard — the selected row.</summary>
    private void OpenRowMenu(NexaGrid grid, string menuKey, ContextRequestedEventArgs e)
    {
        e.Handled = true;
        var item = e.Source is StyledElement hit ? PointerMenus.ItemUnder<NexaGridRow>(hit, grid)?.Item : null;
        if (item is not null) grid.SelectedItem = item;
        else item = grid.SelectedItem;
        if (item is null || Resources[menuKey] is not ContextMenu menu) return;

        PointerMenus.OpenAt(menu, grid, item);
    }

    /// <summary>The page closed: sampling stops for good.</summary>
    public void Dispose()
    {
        _minimizeWatcher?.Dispose();
        _model?.Dispose();
        GC.SuppressFinalize(this);
    }
}
