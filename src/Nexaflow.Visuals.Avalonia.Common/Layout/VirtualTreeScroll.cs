using Avalonia.Controls;

namespace Nexaflow.Visuals.Avalonia.Common.Layout;

/// <summary>
/// Brings an item of a virtualized <see cref="TreeView"/> into view when its row may not exist yet.
/// <para>
/// A virtualized tree makes rows only for what is on screen, so an item scrolled out of view, or under a folder just
/// opened, has no <see cref="TreeViewItem"/> to call <see cref="Control.BringIntoView()"/> on. This walks down the trail
/// of items from a root, asking each level to make the row for the next one before stepping into it, and brings the
/// last row into view.
/// </para>
/// </summary>
public static class VirtualTreeScroll
{
    /// <summary>
    /// Brings the last item of <paramref name="trail"/> into view. The trail starts at one of the tree's own items
    /// and names each item below it in turn; every item but the last must be expanded.
    /// </summary>
    /// <returns>The row for the last item, or null when some item in the trail is not where it says.</returns>
    public static TreeViewItem? BringIntoView(TreeView tree, IReadOnlyList<object> trail)
    {
        ItemsControl level = tree;
        TreeViewItem? row = null;

        foreach (var item in trail)
        {
            var index = level.Items.IndexOf(item);
            if (index < 0) return null;

            row = RowAt(level, index);
            if (row is null) return null;

            level = row;
        }

        row?.BringIntoView();
        return row;
    }

    /// <summary>The row for the item at <paramref name="index"/> of <paramref name="level"/>, made if it is not.</summary>
    private static TreeViewItem? RowAt(ItemsControl level, int index)
    {
        if (level.ContainerFromIndex(index) is TreeViewItem made) return made;

        // A level that has just been expanded has not been laid out, so its panel may not exist yet.
        level.ApplyTemplate();
        if (level.ItemsPanelRoot is null) level.UpdateLayout();

        level.ScrollIntoView(index);
        if (level.ContainerFromIndex(index) is null) level.UpdateLayout();

        return level.ContainerFromIndex(index) as TreeViewItem;
    }
}
