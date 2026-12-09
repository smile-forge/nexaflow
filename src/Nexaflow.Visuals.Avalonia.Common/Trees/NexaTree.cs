using System.Collections.Generic;

using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Data;

using Nexaflow.Interaction.Tree;
using Nexaflow.Visuals.Avalonia.Common.Trees.Automation;

namespace Nexaflow.Visuals.Avalonia.Common.Trees;

/// <summary>
/// A tree drawn as one list of the rows of the nodes it shows (<see cref="TreeRows"/>): a row for each node whose parents
/// are open, each of one height and indented by its depth, made only for what is on screen. So a node with thousands of
/// children costs a screenful of rows — and of UI Automation nodes — and a node scrolled to is landed on exactly, which a
/// tree of nested lists can promise neither of.
/// <para>
/// Give it its <see cref="Roots"/> (nodes that are <see cref="ITreeNode"/>s) and an <c>ItemTemplate</c> for a node's
/// content; each row brings the indent and the expander itself, and its <c>DataContext</c> is the node. The selection is
/// <see cref="SelectedNode"/>, which the tree shows and scrolls to, a node under a shut one included once it shows; a node
/// the reader picks — a click, the arrow keys, Left and Right to step out and in — becomes it, and raises
/// <see cref="NodeChosenEvent"/>, which a selection set from outside never does. Right opens a node and Left shuts it; a
/// double-tap on a row does either.
/// </para>
/// <para>
/// Told to UI Automation as a tree of tree items that expand and collapse. Its <c>ItemsSource</c> is its own — the rows —
/// and is not to be set.
/// </para>
/// </summary>
public class NexaTree : ListBox
{
    public static readonly StyledProperty<IEnumerable<ITreeNode>?> RootsProperty =
        AvaloniaProperty.Register<NexaTree, IEnumerable<ITreeNode>?>(nameof(Roots));

    public static readonly StyledProperty<object?> SelectedNodeProperty =
        AvaloniaProperty.Register<NexaTree, object?>(nameof(SelectedNode), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> IndentProperty =
        AvaloniaProperty.Register<NexaTree, double>(nameof(Indent), 16);

    /// <summary>Raised when the reader picks a node — never when <see cref="SelectedNode"/> is set from outside.</summary>
    public static readonly RoutedEvent<NodeChosenEventArgs> NodeChosenEvent =
        RoutedEvent.Register<NexaTree, NodeChosenEventArgs>(nameof(NodeChosen), RoutingStrategies.Bubble);

    /// <summary>Raised when <see cref="SelectedNode"/> changes — set from outside, or by the reader's pick.</summary>
    public static readonly RoutedEvent<RoutedEventArgs> SelectedNodeChangedEvent =
        RoutedEvent.Register<NexaTree, RoutedEventArgs>(nameof(SelectedNodeChanged), RoutingStrategies.Bubble);

    private TreeRows? _rows;

    /// <summary>Set while the list's selection is being made the tree's, so that change is not taken for a pick.</summary>
    private bool _showingSelection;

    public NexaTree() => SelectionChanged += OnRowSelected;

    /// <summary>The tree's roots; heard when they say they change.</summary>
    public IEnumerable<ITreeNode>? Roots
    {
        get => GetValue(RootsProperty);
        set => SetValue(RootsProperty, value);
    }

    /// <summary>The selected node — set from outside, or by the reader's pick.</summary>
    public object? SelectedNode
    {
        get => GetValue(SelectedNodeProperty);
        set => SetValue(SelectedNodeProperty, value);
    }

    /// <summary>How far each level is indented past the one above it.</summary>
    public double Indent
    {
        get => GetValue(IndentProperty);
        set => SetValue(IndentProperty, value);
    }

    /// <inheritdoc cref="NodeChosenEvent"/>
    public event EventHandler<NodeChosenEventArgs>? NodeChosen
    {
        add    => AddHandler(NodeChosenEvent, value);
        remove => RemoveHandler(NodeChosenEvent, value);
    }

    /// <inheritdoc cref="SelectedNodeChangedEvent"/>
    public event EventHandler<RoutedEventArgs>? SelectedNodeChanged
    {
        add    => AddHandler(SelectedNodeChangedEvent, value);
        remove => RemoveHandler(SelectedNodeChangedEvent, value);
    }

    /// <summary>The rows the tree shows, top to bottom.</summary>
    public TreeRows? Rows => _rows;

    /// <summary>The row made for <paramref name="node"/>, while it is on screen.</summary>
    public NexaTreeItem? ItemOf(object? node)
        => _rows?.RowOf(node as ITreeNode) is { } row ? ContainerFromItem(row) as NexaTreeItem : null;

    /// <summary>The rows it has made and shows, top first — what UI Automation reads.</summary>
    internal IReadOnlyList<NexaTreeItem> RowsMade()
        => [.. GetRealizedContainers().OfType<NexaTreeItem>().Where(item => item.IsVisible && item.Row is not null).OrderBy(IndexFromContainer)];

    /// <summary>Scrolls <paramref name="node"/>'s row into view, once laid out; nothing while it is under a shut node.</summary>
    public void Reveal(object? node)
    {
        if (_rows?.RowOf(node as ITreeNode) is not { } row) return;
        AfterLayout(() =>
        {
            if (_rows?.RowOf(row.Node) is { } still && ReferenceEquals(still, row)) ScrollIntoView(row);
        });
    }

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) => new NexaTreeItem();

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
        => NeedsContainer<NexaTreeItem>(item, out recycleKey);

    // The row is given its node before the list fills in what is unset, so the content — and the template a page gives a node —
    // is the node from the start, never the row.
    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        if (container is NexaTreeItem made && item is TreeRow row) made.Show(row, Indent);
        base.PrepareContainerForItemOverride(container, item, index);
    }

    protected override void ClearContainerForItemOverride(Control container)
    {
        if (container is NexaTreeItem made) made.Release();
        base.ClearContainerForItemOverride(container);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new NexaTreeAutomationPeer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == RootsProperty)
        {
            Follow(change.GetNewValue<IEnumerable<ITreeNode>?>());
        }
        else if (change.Property == SelectedNodeProperty)
        {
            ShowSelection();
            if (!_picking) Reveal(SelectedNode);
            RaiseEvent(new RoutedEventArgs(SelectedNodeChangedEvent));
        }
    }

    /// <summary>Set while a pick is made the tree's selection, so it is not scrolled to — it is where the reader is.</summary>
    private bool _picking;

    private void Follow(IEnumerable<ITreeNode>? roots)
    {
        if (_rows is not null)
        {
            _rows.Changed -= ShowSelection;
            _rows.Dispose();
        }

        _rows = roots is null ? null : new TreeRows(roots);
        if (_rows is not null) _rows.Changed += ShowSelection;
        ItemsSource = _rows?.Rows;
        ShowSelection();
    }

    /// <summary>Selects <see cref="SelectedNode"/>'s row in the list — none while it is under a shut node.</summary>
    private void ShowSelection()
    {
        var row = _rows?.RowOf(SelectedNode as ITreeNode);
        if (ReferenceEquals(SelectedItem, row)) return;

        _showingSelection = true;
        try { SelectedItem = row; }
        finally { _showingSelection = false; }
    }

    /// <summary>A row the reader picked becomes the tree's selection. The list losing its selection because the selected row
    /// went under a shut node is not a pick: the node stays selected, and is shown so again when its row is back.</summary>
    private void OnRowSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, this) || _showingSelection || SelectedItem is not TreeRow row
            || ReferenceEquals(row.Node, SelectedNode)) return;

        _picking = true;
        try { SetCurrentValue(SelectedNodeProperty, row.Node); }
        finally { _picking = false; }

        RaiseEvent(new NodeChosenEventArgs(NodeChosenEvent, row.Node));
    }

    /// <summary>Right opens the selected node, or steps into an open one; Left shuts it, or steps out to its parent.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e.KeyModifiers == KeyModifiers.None && e.Key is (Key.Left or Key.Right)
            && _rows is not null && SelectedItem is TreeRow row)
        {
            e.Handled = true;
            var to = e.Key == Key.Right ? _rows.ExpandOrDescend(row) : _rows.CollapseOrAscend(row);
            if (to is not null)
            {
                ScrollIntoView(to);
                if (ContainerFromItem(to) is { } made) made.Focus(NavigationMethod.Directional);
                SelectedItem = to;
            }
            return;
        }

        base.OnKeyDown(e);
    }

    /// <summary>Runs <paramref name="action"/> once, after the tree's next layout pass has placed what just changed.</summary>
    private void AfterLayout(Action action)
    {
        void Once(object? sender, EventArgs e)
        {
            LayoutUpdated -= Once;
            action();
        }

        LayoutUpdated += Once;
        InvalidateArrange();
    }
}

/// <summary>The node a reader picked in a <see cref="NexaTree"/>.</summary>
public sealed class NodeChosenEventArgs(RoutedEvent routedEvent, ITreeNode node) : RoutedEventArgs(routedEvent)
{
    public ITreeNode Node { get; } = node;
}
