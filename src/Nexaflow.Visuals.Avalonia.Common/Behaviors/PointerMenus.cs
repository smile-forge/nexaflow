using Avalonia;
using Avalonia.Controls;
using Nexaflow.Visuals.Avalonia.Common.Dropping;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// Right-click menus picked by what is under the pointer — a row's, a folder's, the blank space's — as a file browser
/// offers them. A view handles <c>ContextRequested</c>, finds what was clicked with <see cref="ItemUnder{T}"/> and opens
/// the menu for it with <see cref="OpenAt"/>.
/// </summary>
/// <remarks>
/// The menu keeps the view's data context, so its items bind to the view model's commands as the view's own controls
/// do; what it was opened on is its <see cref="Control.Tag"/>, which an item passes on as
/// <c>CommandParameter="{Binding $parent[ContextMenu].Tag}"</c>.
/// </remarks>
public static class PointerMenus
{
    /// <summary>Opens <paramref name="menu"/> at the pointer over <paramref name="target"/>, about <paramref name="about"/>.</summary>
    public static void OpenAt(ContextMenu menu, Control target, object? about)
    {
        menu.DataContext = target.DataContext;
        menu.Tag = about;
        menu.Placement = PlacementMode.Pointer;
        menu.Open(target);
    }

    /// <summary>The nearest <typeparamref name="T"/> at or above <paramref name="hit"/>, short of <paramref name="stop"/>.</summary>
    public static T? ItemUnder<T>(StyledElement hit, StyledElement stop) where T : class
    {
        for (StyledElement? at = hit; at is not null && !ReferenceEquals(at, stop); at = DropHitTesting.Parent(at))
            if (at is T found) return found;
        return null;
    }
}
