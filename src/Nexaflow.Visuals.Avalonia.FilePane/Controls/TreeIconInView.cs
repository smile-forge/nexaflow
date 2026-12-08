using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.FilePane.Controls;

/// <summary>
/// Keeps a tree node's icon in view when it scrolls into focus — never scrolls right to chase a long name, and never down past
/// its row for the sake of the folders open beneath it. Every bring-into-view a node asks for, its own selection's or the
/// tree's, is narrowed to the node's own row and the left edge of it the disclosure arrow and icon sit at; reaching the end of
/// a long name would otherwise push the icon off the left of the narrow tree pane.
/// Switch it on with <c>controls:TreeIconInView.IsEnabled="True"</c> on the tree.
/// </summary>
public static class TreeIconInView
{
    /// <summary>How much of the row's left edge is kept in view: the arrow and the icon at the row's own indent.</summary>
    private const double IconAnchorWidth = 44;

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<TreeView, bool>("IsEnabled", typeof(TreeIconInView));

    public static bool GetIsEnabled(TreeView tree) => tree.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(TreeView tree, bool value) => tree.SetValue(IsEnabledProperty, value);

    // A class handler, so it is heard at the node itself — before the tree's own scroll presenter, which a handler on the tree
    // would hear only after the scroll had been made.
    static TreeIconInView()
        => Control.RequestBringIntoViewEvent.AddClassHandler<TreeViewItem>(OnRequestBringIntoView);

    private static void OnRequestBringIntoView(TreeViewItem item, RequestBringIntoViewEventArgs e)
    {
        if (!ReferenceEquals(e.TargetObject, item)) return;
        if (item.FindAncestorOfType<TreeView>() is not { } tree || !GetIsEnabled(tree)) return;
        if (HeaderOf(item) is not { Bounds.Height: > 0 } row) return;

        // Asked again of the row, which this does not hear: it answers only for the node itself.
        e.Handled = true;
        row.BringIntoView(new Rect(0, 0, Math.Min(IconAnchorWidth, row.Bounds.Width), row.Bounds.Height));
    }

    /// <summary>The node's own row, not the item: the item spans its whole open subtree.</summary>
    public static Control? HeaderOf(TreeViewItem item)
        => item.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "PART_LayoutRoot");
}
