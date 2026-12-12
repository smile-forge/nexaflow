using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// A host of modal content — the window's questions, its panels, the ribbon editor — that holds the keyboard while it shows something:
/// Tab goes round inside it rather than out to what it covers; what it shows takes the focus on its first tab stop, unless something in
/// it took the focus already (a prompt's box); and when it shows nothing again, the focus goes back where it was before. The ring is
/// drawn only for a user who was on the keyboard. Switch it on with <c>beh:ModalFocus.IsEnabled="True"</c> on the host's
/// <see cref="ContentControl"/>; a feature's own modal form is a <c>ModalCard</c>, which does the same.
/// </summary>
public static class ModalFocus
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ContentControl, bool>("IsEnabled", typeof(ModalFocus));

    /// <summary>Where the focus was when the host began to show something, held weakly, and whether it carried the keyboard's ring.</summary>
    private static readonly AttachedProperty<(WeakReference<InputElement> Element, bool ByKeyboard)?> CameFromProperty =
        AvaloniaProperty.RegisterAttached<ContentControl, (WeakReference<InputElement>, bool)?>("CameFrom", typeof(ModalFocus));

    public static void SetIsEnabled(AvaloniaObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(AvaloniaObject element) => element.GetValue(IsEnabledProperty);

    /// <summary>
    /// Marks where the keyboard starts in what a modal host shows — a panel's index of sections, say — when that is not its first tab
    /// stop, which is often the close mark.
    /// </summary>
    public static readonly AttachedProperty<bool> StartsHereProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("StartsHere", typeof(ModalFocus));

    public static void SetStartsHere(AvaloniaObject element, bool value) => element.SetValue(StartsHereProperty, value);

    public static bool GetStartsHere(AvaloniaObject element) => element.GetValue(StartsHereProperty);

    static ModalFocus()
    {
        IsEnabledProperty.Changed.AddClassHandler<ContentControl>(OnIsEnabledChanged);
        ContentControl.ContentProperty.Changed.AddClassHandler<ContentControl>(OnContentChanged);
    }

    private static void OnIsEnabledChanged(ContentControl host, AvaloniaPropertyChangedEventArgs e)
    {
        host.RemoveHandler(InputElement.LostFocusEvent, OnFocusLeft);
        if (e.GetNewValue<bool>())
        {
            KeyboardNavigation.SetTabNavigation(host, KeyboardNavigationMode.Cycle);
            host.AddHandler(InputElement.LostFocusEvent, OnFocusLeft, RoutingStrategies.Bubble, handledEventsToo: true);
        }
        else host.ClearValue(KeyboardNavigation.TabNavigationProperty);
    }

    private static void OnContentChanged(ContentControl host, AvaloniaPropertyChangedEventArgs e)
    {
        if (!GetIsEnabled(host)) return;

        if (e.OldValue is null && e.NewValue is not null)
        {
            var focused = TopLevel.GetTopLevel(host)?.FocusManager?.GetFocusedElement() as InputElement;
            host.SetValue(CameFromProperty, focused is null ? null : (new WeakReference<InputElement>(focused), focused.Classes.Contains(":focus-visible")));
            Dispatcher.UIThread.Post(() => FocusInside(host), DispatcherPriority.Loaded);
        }
        else if (e.NewValue is null) Dispatcher.UIThread.Post(() => FocusBack(host), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// A control inside that loses the focus to nothing — it greyed out, or was made afresh — hands it back inside, so the keyboard is
    /// never left outside a host still showing something.
    /// </summary>
    private static void OnFocusLeft(object? sender, RoutedEventArgs e)
    {
        if (sender is not ContentControl host || host.Content is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (host.Content is not null && TopLevel.GetTopLevel(host)?.FocusManager?.GetFocusedElement() is null) FocusInside(host);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// What the host shows takes the focus where it starts — the control marked <see cref="StartsHereProperty"/>, else its first tab
    /// stop — unless something in it has it already.
    /// </summary>
    private static void FocusInside(ContentControl host)
    {
        if (host.Content is null || host.IsKeyboardFocusWithin) return;
        var byKeyboard = host.GetValue(CameFromProperty) is { ByKeyboard: true };
        (StartOf(host) ?? FocusTargets.FirstTabStop(host))?.Focus(byKeyboard ? NavigationMethod.Tab : NavigationMethod.Unspecified);
    }

    /// <summary>
    /// Where the keyboard starts in <paramref name="host"/>'s content: the control marked so, or — a list, which does not take the
    /// focus itself — the row it has selected, else its first.
    /// </summary>
    private static InputElement? StartOf(ContentControl host)
    {
        if (host.GetVisualDescendants().OfType<Control>().FirstOrDefault(control => GetStartsHere(control) && control.IsEffectivelyVisible)
            is not { } marked) return null;
        if (FocusTargets.CanTakeFocus(marked)) return marked;
        if (marked is SelectingItemsControl { SelectedIndex: >= 0 } list && list.ContainerFromIndex(list.SelectedIndex) is InputElement row
            && FocusTargets.CanTakeFocus(row)) return row;
        return FocusTargets.FirstTabStop(marked);
    }

    /// <summary>The focus back where it was, while that is still there to take it and nothing else has taken the focus since.</summary>
    private static void FocusBack(ContentControl host)
    {
        var cameFrom = host.GetValue(CameFromProperty);
        host.ClearValue(CameFromProperty);
        if (cameFrom is not { } from || !from.Element.TryGetTarget(out var element) || !FocusTargets.CanTakeFocus(element)) return;

        var focused = TopLevel.GetTopLevel(host)?.FocusManager?.GetFocusedElement() as Visual;
        if (focused is not null && TopLevel.GetTopLevel(focused) is not null && !host.IsVisualAncestorOf(focused)) return;
        element.Focus(from.ByKeyboard ? NavigationMethod.Tab : NavigationMethod.Unspecified);
    }
}
