using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// Focuses a control once it is loaded — and selects what a text box holds — for a control built by a data template, which no
/// code-behind can reach by name: the shell's prompt box.
/// </summary>
public static class FocusOnLoad
{
    public static readonly AttachedProperty<bool> EnabledProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("Enabled", typeof(FocusOnLoad));

    static FocusOnLoad()
    {
        EnabledProperty.Changed.AddClassHandler<Control>((control, change) =>
        {
            if (change.GetNewValue<bool>()) control.Loaded += FocusLoaded;
            else                            control.Loaded -= FocusLoaded;
        });
    }

    public static bool GetEnabled(Control control) => control.GetValue(EnabledProperty);

    public static void SetEnabled(Control control, bool value) => control.SetValue(EnabledProperty, value);

    private static void FocusLoaded(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control control) return;
        control.Focus();
        if (control is TextBox box) box.SelectAll();
    }
}
