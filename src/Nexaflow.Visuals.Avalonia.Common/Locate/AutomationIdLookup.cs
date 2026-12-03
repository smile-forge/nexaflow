using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.Common.Locate;

/// <summary>
/// Finds the control on screen that carries an <c>AutomationProperties.AutomationId</c> — in-process, by walking the
/// visual tree and reading the attached property, so there is no UI Automation round trip and nothing a release build
/// lacks. Only what a reader could see counts: a branch that is not visible is skipped whole, and an element with no
/// size is passed over.
/// </summary>
public static class AutomationIdLookup
{
    /// <summary>
    /// The first shown control under <paramref name="root"/> whose AutomationId is <paramref name="id"/>, in tree order —
    /// except that one inside <paramref name="searchLast"/> is chosen only when nothing outside it matches (help pointing
    /// at "the search box" means the page's, not its own). Null when none is on show.
    /// </summary>
    public static Control? Find(Visual root, string id, Visual? searchLast = null)
    {
        Control? inLast = null;
        var pending = new Stack<(Visual Node, bool InLast)>();
        pending.Push((root, ReferenceEquals(root, searchLast)));

        while (pending.Count > 0)
        {
            var (node, isInLast) = pending.Pop();
            if (!node.IsVisible) continue;

            if (node is Control control && IsSized(control) && AutomationProperties.GetAutomationId(control) == id)
            {
                if (!isInLast) return control;
                inLast ??= control;
            }

            foreach (var child in node.GetVisualChildren().Reverse())   // reversed, so they pop in order
                pending.Push((child, isInLast || ReferenceEquals(child, searchLast)));
        }
        return inLast;
    }

    /// <summary>Whether <paramref name="control"/> is still on show under <paramref name="root"/>: in its tree, with
    /// every element between them visible, and a size of its own.</summary>
    public static bool IsShown(Control control, Visual root)
    {
        if (!IsSized(control)) return false;
        for (Visual? node = control; node is not null; node = node.GetVisualParent())
        {
            if (!node.IsVisible) return false;
            if (ReferenceEquals(node, root)) return true;
        }
        return false;   // left the tree
    }

    private static bool IsSized(Control control) => control.Bounds.Width > 0 && control.Bounds.Height > 0;
}
