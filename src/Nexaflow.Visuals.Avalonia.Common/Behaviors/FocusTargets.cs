using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>Where the keyboard's focus can go, as the shell's focus behaviours agree on it.</summary>
internal static class FocusTargets
{
    /// <summary>Whether <paramref name="element"/> can take the focus now: it takes focus, is shown and enabled, and is in a window.</summary>
    public static bool CanTakeFocus(InputElement element)
        => element.Focusable && element.IsEffectivelyEnabled && element.IsEffectivelyVisible && TopLevel.GetTopLevel(element) is not null;

    /// <summary>The first control inside <paramref name="within"/>, in the order they stand, that Tab stops at.</summary>
    public static InputElement? FirstTabStop(Visual within)
        => within.GetVisualDescendants().OfType<InputElement>()
                 .FirstOrDefault(element => CanTakeFocus(element) && KeyboardNavigation.GetIsTabStop(element));
}
