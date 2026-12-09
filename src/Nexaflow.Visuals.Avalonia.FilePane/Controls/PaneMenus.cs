using Avalonia.Automation;
using Avalonia.Controls;
using Nexaflow.FilePane;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Icons;

namespace Nexaflow.Visuals.Avalonia.FilePane.Controls;

/// <summary>
/// A pane's right-click menus, made from the <see cref="FilePaneMenuEntry"/> lines its host works out: each line an item with
/// its icon and words, a destructive one in the danger colour, a rule a separator. Opened at the pointer.
/// </summary>
public static class PaneMenus
{
    /// <summary>Opens <paramref name="entries"/> as a menu at the pointer over <paramref name="target"/>; nothing when there are
    /// none. <paramref name="closed"/> is told once the menu has gone, answered or not.</summary>
    public static ContextMenu? Open(IReadOnlyList<FilePaneMenuEntry> entries, Control target, Action? closed = null)
    {
        if (entries.Count == 0) return null;

        var menu = new ContextMenu { ItemsSource = entries.Select(ItemFor).ToList() };
        if (closed is not null) menu.Closed += (_, _) => closed();
        PointerMenus.OpenAt(menu, target, about: null);
        return menu;
    }

    private static Control ItemFor(FilePaneMenuEntry entry)
    {
        if (entry.IsSeparator) return new Separator();

        var item = new MenuItem
        {
            Header           = entry.Header,
            Command          = entry.Command,
            CommandParameter = entry.CommandParameter,
            Icon             = entry.Icon.IsEmpty && entry.IconResource is null ? null : new ResourceIcon { Icon = entry.Icon, Resource = entry.IconResource, FontSize = 14 },
        };
        if (entry.IsDestructive) item.Classes.Add("danger");
        if (entry.AutomationId is { } id) AutomationProperties.SetAutomationId(item, id);
        return item;
    }
}
