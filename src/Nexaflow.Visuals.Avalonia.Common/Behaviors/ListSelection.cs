using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Visuals.Avalonia.Common.Dropping;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// Clicking a list's blank space — below the last row, or beside a row's content — clears its selection, as a file list
/// does. <c>b:ListSelection.ClearOnBlankClick="True"</c> on a <see cref="ListBox"/>.
/// </summary>
/// <remarks>
/// A click with Ctrl or Shift held is left alone, since it is adding to the selection; so is one on a scroll bar or
/// anything inside a row.
/// </remarks>
public static class ListSelection
{
    public static readonly AttachedProperty<bool> ClearOnBlankClickProperty =
        AvaloniaProperty.RegisterAttached<ListBox, bool>("ClearOnBlankClick", typeof(ListSelection));

    public static bool GetClearOnBlankClick(AvaloniaObject element) => element.GetValue(ClearOnBlankClickProperty);
    public static void SetClearOnBlankClick(AvaloniaObject element, bool value) => element.SetValue(ClearOnBlankClickProperty, value);

    private static readonly EventHandler<PointerPressedEventArgs> Pressed = OnPressed;

    static ListSelection() => ClearOnBlankClickProperty.Changed.AddClassHandler<ListBox>(OnClearOnBlankClickChanged);

    private static void OnClearOnBlankClickChanged(ListBox list, AvaloniaPropertyChangedEventArgs e)
    {
        list.RemoveHandler(InputElement.PointerPressedEvent, Pressed);
        if (e.GetNewValue<bool>()) list.AddHandler(InputElement.PointerPressedEvent, Pressed, RoutingStrategies.Tunnel);
    }

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ListBox list || e.KeyModifiers != KeyModifiers.None) return;
        if (!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed) return;
        if (e.Source is not StyledElement hit || !IsBlank(list, hit)) return;

        if (list.SelectionMode.HasFlag(SelectionMode.Multiple)) list.Selection.Clear();
        else list.SelectedItem = null;
        list.Focus();
    }

    /// <summary>Whether <paramref name="hit"/> is the list's own empty space rather than a row or the list's chrome.</summary>
    public static bool IsBlank(ListBox list, StyledElement hit)
    {
        for (var at = hit; at is not null && !ReferenceEquals(at, list); at = DropHitTesting.Parent(at))
            if (at is ListBoxItem or ScrollBar or Thumb) return false;
        return true;
    }
}
