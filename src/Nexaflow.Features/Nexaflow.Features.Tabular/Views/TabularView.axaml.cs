using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Threading;
using Nexaflow.Features.Tabular.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Tabular.Views;

/// <summary>
/// Draws a <see cref="TabularViewModel"/>: the table page. What it holds here is only what the controls alone can say — the grid's columns,
/// made for the page's columns as they are rebuilt; which places of the grid are in view, so the page reads the window there; a header's
/// click and the rows selected, handed to the page; a column's menu, asked of the page as it opens; and bringing a place into view when the
/// page asks.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes; the view-model is let go of when the shell lets
/// go of this.
/// </para>
/// </summary>
[ViewFor(typeof(TabularViewModel))]
public partial class TabularView : UserControl, IDisposable
{
    /// <summary>The widest a column is fitted to its words, so one long cell does not push the rest out of view.</summary>
    private const double FittedWidthLimit = 360;

    /// <summary>The narrowest a column is fitted, so the longer values further down a file are not all cut short.</summary>
    private const double FittedWidthFloor = 80;

    /// <summary>The room a sorted column's chevron takes beside its header's words.</summary>
    private const double SortGlyphRoom = 16;

    private TabularViewModel? _model;
    private TabularRowNumberColumn? _numbers;
    private bool _placesPending;
    private bool _fitPending;

    // The places the grid last showed, first and last.
    private int _shownFirst;
    private int _shownLast = -1;

    public TabularView() => InitializeComponent();

    internal TabularView(TabularViewModel model) : this()
    {
        _model = model;
        DataContext = model;

        model.Columns.CollectionChanged += OnColumnsChanged;
        model.PropertyChanged += OnModelChanged;
        model.ScrollRequested += OnScrollRequested;

        // Where the view is, wherever the scrolling came from — the wheel, the bar, the keys, a place brought into view — and whenever the
        // rows under it change in number.
        Table.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => NotePlaces(), handledEventsToo: true);
        Table.SortRequested += OnSortRequested;
        Table.SelectionChanged += OnTableSelectionChanged;

        BuildColumns();
    }

    /// <summary>The page closed: the view-model stops its reads and lets go of the file.</summary>
    public void Dispose()
    {
        if (_model is null) return;

        _model.Columns.CollectionChanged -= OnColumnsChanged;
        _model.PropertyChanged -= OnModelChanged;
        _model.ScrollRequested -= OnScrollRequested;
        _model.Dispose();
        _model = null;
        GC.SuppressFinalize(this);
    }

    // ── The columns ───────────────────────────────────────────────────────────

    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e) => BuildColumns();

    /// <summary>The grid's columns for the page's: the "#" column, then one for each of the page's, fitted to their words once rows are read.</summary>
    private void BuildColumns()
    {
        if (_model is null) return;

        var header  = (IDataTemplate)Resources["ColumnHeader"]!;
        var numbers = (IDataTemplate)Resources["RowNumberHeader"]!;

        _numbers = new TabularRowNumberColumn(numbers.Build(_model)!);
        var columns = new List<NexaGridColumn> { _numbers };
        foreach (var column in _model.Columns)
            columns.Add(new TabularGridColumn(column, header, ActionsMenu(column), _model.IsSmallMode));

        Table.Columns.Clear();
        Table.Columns.AddRange(columns);
        _fitPending = _model.Columns.Count > 0;
        FitRowNumbers();
        FitColumns();
    }

    /// <summary>A column's header menu: its entries asked of the page each time it opens, so they speak of the rows in view now.</summary>
    private ContextMenu ActionsMenu(TabularColumnViewModel column)
    {
        var menu = new ContextMenu();
        menu.Classes.Add("columnActions");
        menu.Opening += (_, _) => menu.ItemsSource = _model?.ActionsFor(column);
        return menu;
    }

    /// <summary>Once rows are read under new columns, each is fitted to its words, within a limit.</summary>
    private void FitColumns()
    {
        if (!_fitPending || _model is not { Window.Count: > 0 }) return;
        _fitPending = false;

        Dispatcher.UIThread.Post(() =>
        {
            foreach (var column in Table.Columns.OfType<TabularGridColumn>())
            {
                Table.AutoFit(column);
                var room  = column.IsSortable ? SortGlyphRoom : 0;
                var width = Math.Clamp(column.ActualWidth + room, FittedWidthFloor, FittedWidthLimit);
                column.Width = new Avalonia.Controls.GridLength(width);
            }
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The "#" column as wide as the longest row number the file has, so no number is cut short wherever the view goes.</summary>
    private void FitRowNumbers()
    {
        if (_numbers is null || _model is null) return;
        var digits = Math.Max(2, Math.Max(1, _model.TotalRowCount).ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
        var widest = new TextBlock { Text = new string('0', digits) };
        widest.Classes.Add("rowNumber");
        widest.Measure(Avalonia.Size.Infinity);
        var width = widest.DesiredSize.Width + widest.Margin.Left + widest.Margin.Right + 8;
        if (Math.Abs(_numbers.Width.Value - width) > 0.5) _numbers.Width = new Avalonia.Controls.GridLength(width);
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TabularViewModel.Window):
                FitColumns();
                break;
            case nameof(TabularViewModel.TotalRowCount):
                FitRowNumbers();
                break;
            case nameof(TabularViewModel.IsSmallMode):
                foreach (var column in Table.Columns.OfType<TabularGridColumn>()) column.CanSort = _model?.IsSmallMode == true;
                break;
        }
    }

    /// <summary>A header asked to order the rows: the page orders them, its own way round — up, down, then back to the file's order.</summary>
    private void OnSortRequested(object? sender, NexaGridSortEventArgs e)
    {
        e.Handled = true;
        if (_model is not null && e.Column is TabularGridColumn column) _ = _model.SortByAsync(column.Model);
    }

    // ── The places in view ────────────────────────────────────────────────────

    /// <summary>The view moved, or what is under it changed: once the grid has laid out what is now in view, the page is told where it is.</summary>
    private void NotePlaces()
    {
        if (_placesPending) return;
        _placesPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _placesPending = false;
            if (_model is null) return;

            var first = int.MaxValue;
            var last  = -1;
            foreach (var row in Table.RealizedRows)
            {
                if (row.Index < 0 || !row.IsVisible) continue;
                first = Math.Min(first, row.Index);
                last  = Math.Max(last, row.Index);
            }
            if (last < 0) return;
            _shownFirst = first;
            _shownLast  = last;
            _model.ShowPlaces(first, last);
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// The page asked for a place to be brought into view, at the top of it: a place below the view is reached by bringing the place a view's
    /// height beneath it into view first, which leaves it at the top; one above is brought into view, where it lands at the top already.
    /// </summary>
    private void OnScrollRequested(object? sender, int place) => Dispatcher.UIThread.Post(() =>
    {
        var span = Math.Max(0, _shownLast - _shownFirst - 2);
        if (place > _shownLast && span > 0) Table.ScrollIntoView(Math.Min(Table.RowCount - 1, place + span));
        Table.ScrollIntoView(place);
    }, DispatcherPriority.Loaded);

    /// <summary>The rows selected, as runs of places, are the page's selection.</summary>
    private void OnTableSelectionChanged(object? sender, SelectionChangedEventArgs e)
        => _model?.SelectPlaces(Table.Selection.Rows.Runs.Select(run => (run.First, run.Count)));
}
