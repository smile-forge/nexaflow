using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Nexaflow.Visuals.Avalonia.Common.Tables.Automation;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

/// <summary>
/// A column's header: its words or control, a chevron while the rows are ordered by it, and a grip on its right edge that resizes
/// it. A click sorts by the column or selects it, as its grid says; it takes its AutomationId from its column.
/// </summary>
[TemplatePart("PART_Resize", typeof(Thumb))]
[PseudoClasses(":sortascending", ":sortdescending", ":sortable", ":selected", ":pressed")]
public class NexaGridColumnHeader : ContentControl
{
    private Thumb? _resize;
    private double _widthAtGrip;

    internal NexaGridColumnHeader(NexaGridColumn column)
    {
        Column = column;
        Refresh();
    }

    public NexaGridColumn Column { get; }

    /// <summary>Takes up what the column says now: its header, its id, and how it is sorted.</summary>
    internal void Refresh()
    {
        Content = Column.Header;
        AutomationProperties.SetAutomationId(this, AutomationProperties.GetAutomationId(Column));
        PseudoClasses.Set(":sortable", Column.IsSortable);
        PseudoClasses.Set(":sortascending", Column.SortDirection == ListSortDirection.Ascending);
        PseudoClasses.Set(":sortdescending", Column.SortDirection == ListSortDirection.Descending);
        if (_resize is not null) _resize.IsVisible = Column.CanResize;
    }

    internal void SetSelected(bool selected) => PseudoClasses.Set(":selected", selected);

    /// <summary>What the header says, for UI Automation: its words, or the first words its control shows.</summary>
    internal string? Words => Column.Header switch
    {
        string words => words,
        Control control when AutomationProperties.GetName(control) is { Length: > 0 } name => name,
        Control control => GridWords.First(control),
        { } other => other.ToString(),
        _ => null,
    };

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_resize is not null)
        {
            _resize.DragStarted -= OnGripStarted;
            _resize.DragDelta -= OnGripMoved;
        }

        _resize = e.NameScope.Find<Thumb>("PART_Resize");
        if (_resize is null) return;
        _resize.DragStarted += OnGripStarted;
        _resize.DragDelta += OnGripMoved;
        _resize.IsVisible = Column.CanResize;
    }

    private void OnGripStarted(object? sender, VectorEventArgs e) => _widthAtGrip = Column.ActualWidth;

    // A drag makes the width pixels: a star column dragged keeps the width it was dragged to.
    private void OnGripMoved(object? sender, VectorEventArgs e)
    {
        _widthAtGrip += e.Vector.X;
        Column.Width = new GridLength(Math.Clamp(_widthAtGrip, Column.MinWidth, Column.MaxWidth));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        PseudoClasses.Set(":pressed", true);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!PseudoClasses.Contains(":pressed")) return;
        PseudoClasses.Set(":pressed", false);
        e.Pointer.Capture(null);
        if (e.InitialPressMouseButton != MouseButton.Left || !new Rect(Bounds.Size).Contains(e.GetPosition(this))) return;
        Column.Grid?.OnHeaderClicked(Column, e.KeyModifiers);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        PseudoClasses.Set(":pressed", false);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new NexaGridColumnHeaderAutomationPeer(this);
}

/// <summary>
/// The band of column headers above a <see cref="NexaGrid"/>'s rows, laid out at the grid's column offsets and moved across with
/// the rows as they scroll sideways.
/// </summary>
public sealed class NexaGridHeadersPresenter : Panel
{
    private readonly Dictionary<NexaGridColumn, NexaGridColumnHeader> _headers = [];
    private readonly TranslateTransform _across = new();
    private NexaGrid? _grid;

    public NexaGridHeadersPresenter()
    {
        ClipToBounds = true;
    }

    internal IEnumerable<NexaGridColumnHeader> Headers =>
        _headers.Values.Where(h => h.Column.DisplayIndex >= 0).OrderBy(h => h.Column.DisplayIndex);

    internal NexaGridColumnHeader? HeaderFor(NexaGridColumn column) => _headers.GetValueOrDefault(column);

    internal void Attach(NexaGrid grid)
    {
        _grid = grid;
        OnColumnsChanged();
    }

    internal void OnColumnsChanged()
    {
        if (_grid is null) return;
        foreach (var (column, header) in _headers.ToList())
        {
            if (column.Grid == _grid) continue;
            _headers.Remove(column);
            Children.Remove(header);
        }

        foreach (var column in _grid.Columns)
        {
            if (_headers.ContainsKey(column)) continue;
            var header = new NexaGridColumnHeader(column) { RenderTransform = _across };
            _headers.Add(column, header);
            Children.Add(header);
        }
        InvalidateMeasure();
    }

    internal void ScrollAcross(double offset)
    {
        _across.X = -offset;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_grid is null) return default;
        double height = 0;
        foreach (var header in _headers.Values)
        {
            header.Measure(new Size(header.Column.ActualWidth, double.PositiveInfinity));
            height = Math.Max(height, header.DesiredSize.Height);
        }
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : _grid.ColumnsWidth;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_grid is null) return finalSize;
        foreach (var header in _headers.Values)
        {
            var index = header.Column.DisplayIndex;
            if (index < 0) continue;
            header.Arrange(new Rect(_grid.ColumnOffset(index), 0, header.Column.ActualWidth, finalSize.Height));
        }
        return finalSize;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new NexaGridHeadersAutomationPeer(this);
}
