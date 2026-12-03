using Avalonia;
using Nexaflow.Interaction;

namespace Nexaflow.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// An area of a view given its drop target in markup: <c>dropping:DropSurface.Target="{Binding}"</c>. For a target that
/// is not the page's whole — a banner, a box — or that is a view-model rather than an element.
/// </summary>
public static class DropSurface
{
    public static readonly AttachedProperty<IDropTarget?> TargetProperty =
        AvaloniaProperty.RegisterAttached<AvaloniaObject, IDropTarget?>("Target", typeof(DropSurface));

    public static IDropTarget? GetTarget(AvaloniaObject area) => area.GetValue(TargetProperty);

    public static void SetTarget(AvaloniaObject area, IDropTarget? target) => area.SetValue(TargetProperty, target);
}
