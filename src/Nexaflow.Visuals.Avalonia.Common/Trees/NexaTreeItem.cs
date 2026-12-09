using System.ComponentModel;

using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;

using Nexaflow.Interaction.Tree;
using Nexaflow.Visuals.Avalonia.Common.Trees.Automation;

namespace Nexaflow.Visuals.Avalonia.Common.Trees;

/// <summary>
/// A node's row in a <see cref="NexaTree"/>: indented by its depth, with an expander while the node has children, and the
/// node's content beside it — its <c>DataContext</c> is the node. A double-tap on the row opens or shuts it. Brought into
/// view, it keeps its own start in view rather than the end of a long name, so the expander and an icon beside it stay on
/// screen in a narrow pane.
/// </summary>
[TemplatePart("PART_Header", typeof(Control))]
public class NexaTreeItem : ListBoxItem
{
    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<NexaTreeItem, bool>(nameof(IsExpanded));

    public static readonly DirectProperty<NexaTreeItem, bool> HasChildrenProperty =
        AvaloniaProperty.RegisterDirect<NexaTreeItem, bool>(nameof(HasChildren), o => o.HasChildren);

    public static readonly DirectProperty<NexaTreeItem, Thickness> IndentationProperty =
        AvaloniaProperty.RegisterDirect<NexaTreeItem, Thickness>(nameof(Indentation), o => o.Indentation);

    /// <summary>How much of the row's start is kept in view when it is brought into view: the expander and an icon.</summary>
    private const double StartKeptInView = 44;

    private TreeRow? _row;
    private bool _hasChildren;
    private Thickness _indentation;

    static NexaTreeItem() => RequestBringIntoViewEvent.AddClassHandler<NexaTreeItem>((item, e) => item.OnRequestBringIntoView(e));

    /// <summary>Whether the node is open; opening or shutting the row opens or shuts the node.</summary>
    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    /// <summary>Whether the node has children to open onto — what the expander is drawn for.</summary>
    public bool HasChildren
    {
        get => _hasChildren;
        private set => SetAndRaise(HasChildrenProperty, ref _hasChildren, value);
    }

    /// <summary>The row's indent: its depth times its tree's <see cref="NexaTree.Indent"/>.</summary>
    public Thickness Indentation
    {
        get => _indentation;
        private set => SetAndRaise(IndentationProperty, ref _indentation, value);
    }

    /// <summary>The node the row is for.</summary>
    public ITreeNode? Node => _row?.Node;

    /// <summary>The row it draws.</summary>
    public TreeRow? Row => _row;

    /// <summary>The indented part of the row — where the expander, and the content beside it, begin.</summary>
    public Control? Header { get; private set; }

    /// <summary>Draws <paramref name="row"/>, following its node while it does.</summary>
    internal void Show(TreeRow row, double indent)
    {
        Release();
        _row = row;
        DataContext = row.Node;
        Content     = row.Node;
        Indentation = new Thickness(row.Depth * indent, 0, 0, 0);
        HasChildren = row.Node.HasChildren;
        SetCurrentValue(IsExpandedProperty, row.Node.IsExpanded);
        row.Node.PropertyChanged += OnNodeChanged;
    }

    /// <summary>Stops drawing its row, as the tree hands it back: the page's template goes first, so emptying the row's content
    /// never builds that template over nothing.</summary>
    internal void Release()
    {
        if (_row is null) return;
        _row.Node.PropertyChanged -= OnNodeChanged;
        _row = null;
        ClearValue(ContentTemplateProperty);
        ClearValue(ContentProperty);
    }

    private void OnNodeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_row is not { } row) return;
        if (e.PropertyName == nameof(ITreeNode.IsExpanded)) SetCurrentValue(IsExpandedProperty, row.Node.IsExpanded);
        else if (e.PropertyName == nameof(ITreeNode.HasChildren)) HasChildren = row.Node.HasChildren;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // The expander, a double-tap and UI Automation open and shut the row; the node is what opens and shuts. A node that
        // refuses — not ready to be opened — puts the row back.
        if (change.Property == IsExpandedProperty && _row is { } row && row.Node.IsExpanded != IsExpanded)
        {
            row.Node.IsExpanded = IsExpanded;
            if (row.Node.IsExpanded != IsExpanded) SetCurrentValue(IsExpandedProperty, row.Node.IsExpanded);
        }
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        Header = e.NameScope.Find<Control>("PART_Header");
    }

    /// <summary>A double-tap on the row opens or shuts it; on the expander it is the expander's own two clicks.</summary>
    protected override void OnDoubleTapped(TappedEventArgs e)
    {
        base.OnDoubleTapped(e);
        if (e.Handled || !HasChildren) return;
        if (e.Source is Visual on && (on as ToggleButton ?? on.FindAncestorOfType<ToggleButton>()) is not null) return;

        SetCurrentValue(IsExpandedProperty, !IsExpanded);
        e.Handled = true;
    }

    /// <summary>Asked of the row itself, it is asked again of the start of its indented part — heard before the tree's scroll
    /// presenter, which would otherwise scroll right to show the end of a long name.</summary>
    private void OnRequestBringIntoView(RequestBringIntoViewEventArgs e)
    {
        if (!ReferenceEquals(e.TargetObject, this) || Header is not { Bounds.Height: > 0 } header) return;

        e.Handled = true;
        header.BringIntoView(new Rect(0, 0, Math.Min(StartKeptInView, header.Bounds.Width), header.Bounds.Height));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new NexaTreeItemAutomationPeer(this);
}
