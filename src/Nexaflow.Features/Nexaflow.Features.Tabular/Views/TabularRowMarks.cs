using Avalonia;
using Avalonia.Controls;

namespace Nexaflow.Features.Tabular.Views;

/// <summary>
/// What a row of the table says about its item, for styles to select on: set from the item by a style's binding, and matched by a property
/// selector (<c>NexaGridRow[(views|TabularRowMarks.IsSearchHit)=True]</c>) that draws it — so the look stays a theme's resource, reached
/// dynamically, rather than a brush a converter hands out.
/// </summary>
public static class TabularRowMarks
{
    /// <summary>Whether the row is one of every other row, which the grid shades.</summary>
    public static readonly AttachedProperty<bool> IsAlternateProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsAlternate", typeof(TabularRowMarks));

    /// <summary>Whether a "?" search found the row.</summary>
    public static readonly AttachedProperty<bool> IsSearchHitProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsSearchHit", typeof(TabularRowMarks));

    public static bool GetIsAlternate(Control row) => row.GetValue(IsAlternateProperty);
    public static void SetIsAlternate(Control row, bool value) => row.SetValue(IsAlternateProperty, value);

    public static bool GetIsSearchHit(Control row) => row.GetValue(IsSearchHitProperty);
    public static void SetIsSearchHit(Control row, bool value) => row.SetValue(IsSearchHitProperty, value);
}
