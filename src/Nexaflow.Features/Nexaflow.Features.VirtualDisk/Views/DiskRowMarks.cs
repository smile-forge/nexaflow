using Avalonia;
using Avalonia.Controls;

namespace Nexaflow.Features.VirtualDisk.Views;

/// <summary>
/// What a row of the contents grid says about its entry, for styles to select on: set from the row's item by a style's binding,
/// and matched by a property selector (<c>NexaGridRow[(views|DiskRowMarks.IsSearchHit)=True]</c>) that draws it — so the look stays
/// a theme's resource, reached dynamically, rather than a brush a converter hands out.
/// </summary>
public static class DiskRowMarks
{
    /// <summary>Whether a "?" search found the row's entry, rather than the row being a folder on the way to one.</summary>
    public static readonly AttachedProperty<bool> IsSearchHitProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsSearchHit", typeof(DiskRowMarks));

    public static bool GetIsSearchHit(Control row) => row.GetValue(IsSearchHitProperty);
    public static void SetIsSearchHit(Control row, bool value) => row.SetValue(IsSearchHitProperty, value);
}
