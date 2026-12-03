using Avalonia;
using Avalonia.Input;
using Avalonia.VisualTree;
using Nexaflow.Interaction;

namespace Nexaflow.Visuals.Avalonia.Common.Dropping;

/// <summary>For a target that needs to know what of its own is under a drop: the row, the node, the area.</summary>
public static class DropHitTesting
{
    /// <summary>What of <paramref name="surface"/> is at <paramref name="at"/>, in its own coordinates, or null.</summary>
    public static Visual? ElementUnder(this InputElement surface, DropPoint at)
        => surface.InputHitTest(new Point(at.X, at.Y)) as Visual;

    /// <summary>The nearest <typeparamref name="T"/> that is <paramref name="element"/> or holds it.</summary>
    public static T? Holding<T>(StyledElement? element) where T : class
    {
        for (; element is not null; element = Parent(element))
            if (element is T found) return found;
        return null;
    }

    /// <summary>Whether <paramref name="element"/> is <paramref name="area"/> or in it.</summary>
    public static bool IsInside(StyledElement? element, StyledElement area)
    {
        for (; element is not null; element = Parent(element))
            if (ReferenceEquals(element, area)) return true;
        return false;
    }

    /// <summary>What holds <paramref name="element"/> on screen, or failing that in the logical tree — the popup a popup's content is in.</summary>
    internal static StyledElement? Parent(StyledElement element)
        => (element as Visual)?.GetVisualParent() as StyledElement ?? element.Parent;
}
