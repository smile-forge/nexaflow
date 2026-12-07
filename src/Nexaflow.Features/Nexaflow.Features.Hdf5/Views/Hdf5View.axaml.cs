using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;

using Nexaflow.Features.Hdf5.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Layout;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Hdf5.Views;

/// <summary>
/// Draws a <see cref="Hdf5ViewModel"/>: the HDF5 viewer. What it holds here is only what the controls alone can say — which rows of
/// the table are in view, so the window around them is read; bringing an object the page went to into sight in the tree, and a row
/// the page went to in the table; how wide the drawer was dragged, so closing and opening it keeps that; and which attribute a
/// right-click was over.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes; the view-model is let go of when the shell
/// lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(Hdf5ViewModel))]
public partial class Hdf5View : UserControl, IDisposable
{
    private const double DefaultDrawerWidth = 320;

    private Hdf5ViewModel? _model;
    private Hdf5TableViewModel? _table;
    private double _drawerWidth = DefaultDrawerWidth;

    public Hdf5View() => InitializeComponent();

    internal Hdf5View(Hdf5ViewModel model) : this()
    {
        _model      = model;
        DataContext = model;
        model.PropertyChanged += OnModelPropertyChanged;

        // Where the table is, wherever the scrolling came from — the wheel, the bar, the keys, a row brought into sight.
        TableGrid.AddHandler(ScrollViewer.ScrollChangedEvent, OnTableScrolled, handledEventsToo: true);
        Watch(model.Table);
        ApplyDrawer();
    }

    /// <summary>The page closed: the view-model stops its reads and lets go of the file.</summary>
    public void Dispose()
    {
        if (_model is null) return;

        _model.PropertyChanged -= OnModelPropertyChanged;
        Watch(null);
        _model.Dispose();
        _model = null;
        GC.SuppressFinalize(this);
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Hdf5ViewModel.DetailsOpen): ApplyDrawer(); break;
            case nameof(Hdf5ViewModel.Table):       Watch(_model?.Table); break;
        }
    }

    // ── The tree ──────────────────────────────────────────────────────────

    /// <summary>An object the page went to — a path it opened at, the assistant's choice — is brought into view, however deep it is.</summary>
    private void OnTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_model?.SelectedNode is { } node) VirtualTreeScroll.BringIntoView(Tree, node.Trail());
    }

    // ── The table ─────────────────────────────────────────────────────────

    private void Watch(Hdf5TableViewModel? table)
    {
        if (_table is not null) _table.ScrollRequested -= OnScrollRequested;
        _table = table;
        if (table is not null) table.ScrollRequested += OnScrollRequested;
    }

    /// <summary>The table scrolled: the rows it holds now are the ones to have read.</summary>
    private void OnTableScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (_table is null) return;

        int first = int.MaxValue, last = -1;
        foreach (var row in TableGrid.RealizedRows)
        {
            if (row.Index < 0) continue;
            first = Math.Min(first, row.Index);
            last  = Math.Max(last, row.Index);
        }
        if (last >= 0) _table.ShowRows(first, last);
    }

    private void OnScrollRequested(int row) => TableGrid.ScrollIntoView(row);

    // ── The drawer ────────────────────────────────────────────────────────

    /// <summary>Closing the drawer remembers how wide the user had dragged it.</summary>
    private void ApplyDrawer()
    {
        if (_model is null) return;
        var drawer = Panes.ColumnDefinitions[4];
        if (!_model.DetailsOpen && drawer.ActualWidth > 0) _drawerWidth = drawer.ActualWidth;
        drawer.Width = new GridLength(_model.DetailsOpen ? _drawerWidth : 0);
    }

    // ── An attribute's menu ───────────────────────────────────────────────

    private static Hdf5AttributeRow? AttributeOf(object? sender) => (sender as Control)?.DataContext as Hdf5AttributeRow;

    private void OnCopyAttributeValue(object? sender, RoutedEventArgs e) => _model?.CopyAttributeValueCommand.Execute(AttributeOf(sender));

    private void OnCopyAttributeName(object? sender, RoutedEventArgs e) => _model?.CopyAttributeNameCommand.Execute(AttributeOf(sender));

    private void OnCopyAttributeRow(object? sender, RoutedEventArgs e) => _model?.CopyAttributeRowCommand.Execute(AttributeOf(sender));
}
