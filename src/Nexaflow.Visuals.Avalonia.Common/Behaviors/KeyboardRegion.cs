using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// The parts of a window F6 and Shift+F6 go between, as they do in Windows' own windows: the ribbon, a pane's breadcrumb and
/// tabs, the page, the AI bar. A control is made one with <c>beh:KeyboardRegion.IsRegion="True"</c>. A region holding regions
/// is stood in for by them, so a page that marks its own parts — the file pane's folder tree and file list — is gone through
/// part by part; a region hidden, disabled or with nothing in it to focus is passed over. Regions follow in the order they
/// are declared, round to the first again.
/// <para>
/// Going into a region gives the focus to the region itself when it takes focus — a list, which goes on to its current row —
/// otherwise to where the focus last was in it, otherwise to its first tab stop. The window decides when to move
/// (<see cref="MoveFocus"/>), so a control that takes F6 for itself, a terminal's program, keeps it.
/// </para>
/// </summary>
public static class KeyboardRegion
{
    public static readonly AttachedProperty<bool> IsRegionProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsRegion", typeof(KeyboardRegion));

    /// <summary>Where the focus last was inside a region, held weakly so a page closed is not kept alive by it.</summary>
    private static readonly AttachedProperty<WeakReference<InputElement>?> LastFocusedProperty =
        AvaloniaProperty.RegisterAttached<Control, WeakReference<InputElement>?>("LastFocused", typeof(KeyboardRegion));

    public static void SetIsRegion(AvaloniaObject element, bool value) => element.SetValue(IsRegionProperty, value);

    public static bool GetIsRegion(AvaloniaObject element) => element.GetValue(IsRegionProperty);

    static KeyboardRegion() => IsRegionProperty.Changed.AddClassHandler<Control>(OnIsRegionChanged);

    private static void OnIsRegionChanged(Control region, AvaloniaPropertyChangedEventArgs e)
    {
        region.RemoveHandler(InputElement.GotFocusEvent, OnFocusWithin);
        if (e.GetNewValue<bool>()) region.AddHandler(InputElement.GotFocusEvent, OnFocusWithin, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private static void OnFocusWithin(object? sender, FocusChangedEventArgs e)
    {
        if (sender is Control region && e.Source is InputElement focused)
            region.SetValue(LastFocusedProperty, new WeakReference<InputElement>(focused));
    }

    /// <summary>
    /// Moves the focus into the region after the one holding <paramref name="focused"/>, or the one before it, among the regions
    /// under <paramref name="root"/>; from outside every region, into the first or the last. Returns whether the focus went
    /// somewhere.
    /// </summary>
    public static bool MoveFocus(Visual root, IInputElement? focused, bool backwards)
    {
        var regions = RegionsUnder(root);
        if (regions.Count == 0) return false;

        var at = focused is Visual inside ? regions.FindIndex(region => region == inside || region.IsVisualAncestorOf(inside)) : -1;
        var next = at < 0
            ? (backwards ? regions.Count - 1 : 0)
            : (at + (backwards ? regions.Count - 1 : 1)) % regions.Count;
        return EntryOf(regions[next]) is { } entry && entry.Focus(NavigationMethod.Tab);
    }

    /// <summary>The regions under <paramref name="root"/> F6 goes between, in the order they are declared.</summary>
    public static List<Control> RegionsUnder(Visual root)
    {
        var regions = new List<Control>();
        Collect(root, regions);
        return regions;
    }

    /// <summary>Adds the regions within <paramref name="visual"/>: those inside it, or else itself when it is one with something to focus.</summary>
    private static void Collect(Visual visual, List<Control> regions)
    {
        if (!visual.IsEffectivelyVisible || visual is InputElement { IsEffectivelyEnabled: false }) return;

        var before = regions.Count;
        foreach (var child in visual.GetVisualChildren()) Collect(child, regions);
        if (regions.Count == before && visual is Control control && GetIsRegion(control) && EntryOf(control) is not null)
            regions.Add(control);
    }

    /// <summary>
    /// Where going into <paramref name="region"/> puts the focus: the region itself when it takes it, as a list does and knows
    /// its own place; where the focus last was there, while that can still take it; else the first tab stop inside it.
    /// </summary>
    private static InputElement? EntryOf(Control region)
    {
        if (CanTakeFocus(region)) return region;

        if (region.GetValue(LastFocusedProperty) is { } last && last.TryGetTarget(out var was)
            && region.IsVisualAncestorOf(was) && CanTakeFocus(was))
            return was;

        return region.GetVisualDescendants().OfType<InputElement>()
                     .FirstOrDefault(element => CanTakeFocus(element) && KeyboardNavigation.GetIsTabStop(element));
    }

    private static bool CanTakeFocus(InputElement element)
        => element.Focusable && element.IsEffectivelyEnabled && element.IsEffectivelyVisible && TopLevel.GetTopLevel(element) is not null;
}
