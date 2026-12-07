using Avalonia;
using Avalonia.Controls;

namespace Nexaflow.Features.Json.Views;

/// <summary>
/// What a row's container says about its item, for styles to select on: set from the item by a style's binding, and matched by a
/// property selector (<c>ListBoxItem[(views|JsonRowMarks.IsSearchHit)=True]</c>) that draws it — so the look stays a theme's
/// resource, reached dynamically, rather than a brush a converter hands out.
/// </summary>
public static class JsonRowMarks
{
    /// <summary>Whether a "?" search found the row's item.</summary>
    public static readonly AttachedProperty<bool> IsSearchHitProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsSearchHit", typeof(JsonRowMarks));

    public static bool GetIsSearchHit(Control row) => row.GetValue(IsSearchHitProperty);
    public static void SetIsSearchHit(Control row, bool value) => row.SetValue(IsSearchHitProperty, value);
}
