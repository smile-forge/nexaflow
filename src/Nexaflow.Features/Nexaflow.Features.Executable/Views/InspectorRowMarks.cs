using Avalonia;
using Avalonia.Controls;

namespace Nexaflow.Features.Executable.Views;

/// <summary>
/// A table row's search mark, carried on the grid's own row so a style can wash it. A grid row is handed one item after another as it
/// is reused, so its style reads the mark off whatever item it holds now (a reflection binding) rather than off the first it saw.
/// </summary>
public static class InspectorRowMarks
{
    public static readonly AttachedProperty<bool> IsSearchHitProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsSearchHit", typeof(InspectorRowMarks));

    public static bool GetIsSearchHit(Control row) => row.GetValue(IsSearchHitProperty);

    public static void SetIsSearchHit(Control row, bool value) => row.SetValue(IsSearchHitProperty, value);
}
