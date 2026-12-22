using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nexaflow.Interaction.Grid;

namespace Nexaflow.Visuals.Avalonia.Common.Tables.Automation;

/// <summary>
/// The grid as UI Automation reads it: a data grid that scrolls — through its scroll viewer — and reports what is selected. Its
/// children are the header band and then the rows it has made, top first, each a direct child, as a list's items are; a row
/// not made is not in the tree until scrolling makes it, as in any virtualizing list.
/// </summary>
public sealed class NexaGridAutomationPeer(NexaGrid owner) : ControlAutomationPeer(owner), IScrollProvider, ISelectionProvider
{
    private new NexaGrid Owner => (NexaGrid)base.Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataGrid;

    protected override string GetClassNameCore() => nameof(NexaGrid);

    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
    {
        var children = new List<AutomationPeer>();
        if (Owner.HeadersPresenter is { IsVisible: true } headers) children.Add(GetOrCreate(headers));
        foreach (var row in Owner.RealizedRows)
            if (row.IsVisible) children.Add(GetOrCreate(row));
        return children;
    }

    internal void OnRowsChanged() => InvalidateChildren();

    internal void OnSelectionChanged()
    {
        foreach (var row in Owner.RealizedRows)
            if (FromElement(row) is NexaGridRowAutomationPeer peer) peer.OnSelectionChanged();
        RaisePropertyChangedEvent(SelectionPatternIdentifiers.SelectionProperty, null, null);
    }

    internal void OnCurrentChanged() => InvalidateChildren();

    internal void OnEditingChanged(NexaGridCell cell)
    {
        if (FromElement(cell) is NexaGridCellAutomationPeer peer) peer.OnContentChanged();
    }

    // ── Scroll: the scroll viewer's ──

    private IScrollProvider? Scroller => Owner.Scroller is { } scroller ? GetOrCreate(scroller).GetProvider<IScrollProvider>() : null;

    public bool HorizontallyScrollable => Scroller?.HorizontallyScrollable ?? false;
    public double HorizontalScrollPercent => Scroller?.HorizontalScrollPercent ?? -1;
    public double HorizontalViewSize => Scroller?.HorizontalViewSize ?? 100;
    public bool VerticallyScrollable => Scroller?.VerticallyScrollable ?? false;
    public double VerticalScrollPercent => Scroller?.VerticalScrollPercent ?? -1;
    public double VerticalViewSize => Scroller?.VerticalViewSize ?? 100;

    public void Scroll(ScrollAmount horizontalAmount, ScrollAmount verticalAmount)
    {
        Scroller?.Scroll(horizontalAmount, verticalAmount);
        Owner.UpdateLayout();
    }

    public void SetScrollPercent(double horizontalPercent, double verticalPercent)
    {
        Scroller?.SetScrollPercent(horizontalPercent, verticalPercent);
        Owner.UpdateLayout();
    }

    // ── Selection ──

    public bool CanSelectMultiple => Owner.SelectionMode == GridSelectionMode.Extended;

    public bool IsSelectionRequired => false;

    /// <summary>What is selected among what is made: the rows, the cells, or the headers of the columns.</summary>
    public IReadOnlyList<AutomationPeer> GetSelection()
    {
        var selection = Owner.Selection;
        var picked = new List<AutomationPeer>();
        switch (selection.Unit)
        {
            case GridSelectionUnit.Row:
                foreach (var row in Owner.RealizedRows)
                    if (row.IsVisible && selection.IsRowSelected(row.Index)) picked.Add(GetOrCreate(row));
                break;
            case GridSelectionUnit.Column:
                foreach (var header in Owner.HeadersPresenter?.Headers ?? [])
                    if (selection.IsColumnSelected(header.Column.DisplayIndex)) picked.Add(GetOrCreate(header));
                break;
            default:
                foreach (var row in Owner.RealizedRows)
                    foreach (var cell in row.Cells)
                        if (cell.IsVisible && selection.IsCellSelected(row.Index, cell.Column.DisplayIndex)) picked.Add(GetOrCreate(cell));
                break;
        }
        return picked;
    }
}

/// <summary>The band of column headers: a header, holding one header item for each column.</summary>
public sealed class NexaGridHeadersAutomationPeer(NexaGridHeadersPresenter owner) : ControlAutomationPeer(owner)
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Header;

    protected override bool IsContentElementCore() => false;

    /// <summary>
    /// The grid, which lists the band as its first child — not the template's panel it sits in, which would otherwise claim it
    /// as Avalonia connects a peer to whichever visual ancestor lists it last, and UI Automation would read two trees.
    /// </summary>
    protected override AutomationPeer? GetParentCore()
        => ((NexaGridHeadersPresenter)Owner).Grid is { } grid ? GetOrCreate(grid) : base.GetParentCore();

    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
        => [.. ((NexaGridHeadersPresenter)Owner).Headers.Select(header => GetOrCreate(header))];
}

/// <summary>A column's header: named by its words, and invoked as a click on it is — sorting by the column or selecting it.</summary>
public sealed class NexaGridColumnHeaderAutomationPeer(NexaGridColumnHeader owner) : ControlAutomationPeer(owner), IInvokeProvider
{
    private new NexaGridColumnHeader Owner => (NexaGridColumnHeader)base.Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.HeaderItem;

    protected override string? GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? name : Owner.Words;

    public void Invoke() => Owner.Column.Grid?.OnHeaderClicked(Owner.Column, global::Avalonia.Input.KeyModifiers.None);
}

/// <summary>
/// A row: a data item named by its naming column's cell, which can be selected — and is brought into view when it is — and
/// invoked, as a double-click opens it. Its children are its cells, in column order.
/// </summary>
public sealed class NexaGridRowAutomationPeer(NexaGridRow owner) : ControlAutomationPeer(owner), ISelectionItemProvider, IInvokeProvider
{
    private bool _reportedSelected;

    private new NexaGridRow Owner => (NexaGridRow)base.Owner;

    private NexaGrid Grid => Owner.Grid;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataItem;

    protected override string GetClassNameCore() => nameof(NexaGridRow);

    /// <summary>The grid, which lists its rows as its own children — never the rows panel or the scroll viewer they sit in.</summary>
    protected override AutomationPeer? GetParentCore() => GetOrCreate(Grid);

    protected override string? GetNameCore()
    {
        if (AutomationProperties.GetName(Owner) is { Length: > 0 } set) return set;
        if (Owner.Item is IGridSection section) return section.Heading;
        return Grid.NamingColumn is { } naming && Owner.CellFor(naming) is { } cell ? cell.Words : null;
    }

    /// <summary>The row turned into a heading or back: the cells it hands a reader are asked for again.</summary>
    internal void OnHeadingChanged() => InvalidateChildren();

    /// <summary>The row's cells changed — its grid's columns are others, or others are on screen: they are asked for again.</summary>
    internal void OnCellsChanged() => InvalidateChildren();

    // A heading's row reads as its heading alone: the cells it put away stand for no item, so a reader is never handed one.
    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
        => Owner.Item is IGridSection
            ? []
            : [.. Owner.Cells.Where(cell => cell.IsVisible && cell.Column.DisplayIndex >= 0)
                             .OrderBy(cell => cell.Column.DisplayIndex)
                             .Select(cell => GetOrCreate(cell))];

    protected override object? GetProviderCore(Type providerType)
    {
        // A row is picked out on its own only where the grid's selection picks out rows.
        if (providerType == typeof(ISelectionItemProvider) && Grid.SelectionUnit != GridSelectionUnit.Row) return null;
        return base.GetProviderCore(providerType);
    }

    protected override void BringIntoViewCore() => Grid.ScrollIntoView(Owner.Index);

    internal void OnSelectionChanged()
    {
        var selected = IsSelected;
        if (selected == _reportedSelected) return;
        _reportedSelected = selected;
        RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, !selected, selected);
    }

    // ── Selection item ──

    public bool IsSelected => Owner.Index >= 0 && Grid.Selection.IsRowSelected(Owner.Index);

    public ISelectionProvider? SelectionContainer => GetOrCreate(Grid) as ISelectionProvider;

    public void Select() => Grid.SelectFromAutomation(Owner.Index, -1, NexaGrid.AutomationSelect.Only);

    public void AddToSelection() => Grid.SelectFromAutomation(Owner.Index, -1, NexaGrid.AutomationSelect.Add);

    public void RemoveFromSelection() => Grid.SelectFromAutomation(Owner.Index, -1, NexaGrid.AutomationSelect.Remove);

    // ── Invoke ──

    public void Invoke() => Grid.ActivateRow(Owner.Index, NexaGridActivation.Automation);
}

/// <summary>
/// A cell: named by its value, which it carries as a Value — read-only unless its column edits, and then setting it commits an
/// edit, so a screen reader can change a cell as a keyboard can. Its children are its content's own.
/// </summary>
public sealed class NexaGridCellAutomationPeer(NexaGridCell owner) : ControlAutomationPeer(owner), IValueProvider, ISelectionItemProvider
{
    private new NexaGridCell Owner => (NexaGridCell)base.Owner;

    private NexaGrid? Grid => Owner.Column.Grid;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

    protected override string GetLocalizedControlTypeCore() => "cell";

    protected override string GetClassNameCore() => nameof(NexaGridCell);

    /// <summary>The row, which lists its cells as its children — never the panel that lays them out.</summary>
    protected override AutomationPeer? GetParentCore() => Owner.Row is { } row ? GetOrCreate(row) : base.GetParentCore();

    protected override string? GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? name : Owner.Words;

    protected override object? GetProviderCore(Type providerType)
    {
        // A cell is picked out on its own only where the grid's selection picks out cells.
        if (providerType == typeof(ISelectionItemProvider) && Grid?.SelectionUnit != GridSelectionUnit.Cell) return null;
        return base.GetProviderCore(providerType);
    }

    protected override void BringIntoViewCore()
    {
        if (Owner.Row is { Index: >= 0 } row) Grid?.ScrollIntoView(row.Index, Owner.Column);
    }

    internal void OnContentChanged() => InvalidateChildren();

    // ── Value ──

    public bool IsReadOnly => Grid is not { IsReadOnly: false } || !Owner.Column.IsEditable;

    public string? Value => Owner.Words;

    public void SetValue(string? value)
    {
        if (IsReadOnly) throw new InvalidOperationException("The cell cannot be edited.");
        if (Owner.Row is { Index: >= 0 } row) Grid?.CommitValue(row.Index, Owner.Column, value);
    }

    // ── Selection item, where cells are selected ──

    public bool IsSelected => Owner.Row is { Index: >= 0 } row && Grid?.Selection.IsCellSelected(row.Index, Owner.Column.DisplayIndex) == true;

    public ISelectionProvider? SelectionContainer => Grid is { } grid ? GetOrCreate(grid) as ISelectionProvider : null;

    public void Select() => Pick(NexaGrid.AutomationSelect.Only);

    public void AddToSelection() => Pick(NexaGrid.AutomationSelect.Add);

    public void RemoveFromSelection() => Pick(NexaGrid.AutomationSelect.Remove);

    private void Pick(NexaGrid.AutomationSelect how)
    {
        if (Owner.Row is { Index: >= 0 } row) Grid?.SelectFromAutomation(row.Index, Owner.Column.DisplayIndex, how);
    }
}
