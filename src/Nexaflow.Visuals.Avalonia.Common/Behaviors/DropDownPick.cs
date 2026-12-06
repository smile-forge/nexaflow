using Avalonia;
using Avalonia.Controls;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// Closes a combo box's list once something is picked in it, however it was picked. A pick by pointer or by Enter closes the
/// list already; a pick made any other way — through UI Automation, a screen reader, or the model the box is bound to — leaves
/// it open, and the next click elsewhere is then spent dismissing it instead of reaching what was clicked.
/// </summary>
/// <remarks>
/// Set by the app's combo-box theme, so every combo box closes on a pick. Moving through the open list with the keyboard moves
/// the focus, not the selection, so browsing it keeps it open.
/// </remarks>
public static class DropDownPick
{
    public static readonly AttachedProperty<bool> ClosesOnPickProperty =
        AvaloniaProperty.RegisterAttached<ComboBox, bool>("ClosesOnPick", typeof(DropDownPick));

    public static bool GetClosesOnPick(AvaloniaObject element) => element.GetValue(ClosesOnPickProperty);
    public static void SetClosesOnPick(AvaloniaObject element, bool value) => element.SetValue(ClosesOnPickProperty, value);

    private static readonly EventHandler<SelectionChangedEventArgs> Picked = OnPicked;

    static DropDownPick() => ClosesOnPickProperty.Changed.AddClassHandler<ComboBox>(OnClosesOnPickChanged);

    private static void OnClosesOnPickChanged(ComboBox box, AvaloniaPropertyChangedEventArgs e)
    {
        box.SelectionChanged -= Picked;
        if (e.NewValue is true) box.SelectionChanged += Picked;
    }

    private static void OnPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { IsDropDownOpen: true } box && e.AddedItems.Count > 0) box.IsDropDownOpen = false;
    }
}
