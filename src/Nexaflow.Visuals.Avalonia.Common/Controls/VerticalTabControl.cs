using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// A tab control whose tabs run down a left-hand rail instead of across the top — the shape a
/// multi-section inspector page wants (process details, executable inspection) where each tab is a
/// whole panel rather than a peer document.
/// <para>
/// Defaults to <see cref="TabControl.TabStripPlacement"/> Left and, more importantly, to a
/// <see cref="SelectingItemsControl.SelectedValueBinding"/> of the tab's <c>Tag</c>: sections are bound by
/// a stable tag string rather than by index, so reordering the tabs never silently re-points
/// anything keyed off the selection (scoped search, most of all). Its template is <c>Themes/Generic.axaml</c>'s, whose
/// selected-content host stretches the page across the panel.
/// </para>
/// </summary>
[TemplatePart("PART_Layout", typeof(Grid))]
public class VerticalTabControl : TabControl
{
    /// <summary>Width of the tab rail. A <see cref="GridLength"/> so a caller can use Auto or a star.</summary>
    public static readonly StyledProperty<GridLength> RailWidthProperty =
        AvaloniaProperty.Register<VerticalTabControl, GridLength>(nameof(RailWidth), new GridLength(150));

    private Grid? _layout;

    public VerticalTabControl()
    {
        TabStripPlacement    = Dock.Left;
        SelectedValueBinding = new ReflectionBinding(nameof(Tag));
    }

    public GridLength RailWidth
    {
        get => GetValue(RailWidthProperty);
        set => SetValue(RailWidthProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _layout = e.NameScope.Find<Grid>("PART_Layout");
        ApplyRailWidth();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == RailWidthProperty) ApplyRailWidth();
    }

    private void ApplyRailWidth()
    {
        if (_layout is { ColumnDefinitions.Count: > 0 } layout) layout.ColumnDefinitions[0].Width = RailWidth;
    }

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) => new VerticalTabItem();

    /// <summary>Accepts any <see cref="TabItem"/> so hand-written tabs still work; generated
    /// containers are the styled <see cref="VerticalTabItem"/>.</summary>
    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
        => NeedsContainer<TabItem>(item, out recycleKey);
}

/// <summary>
/// A tab in a <see cref="VerticalTabControl"/>: a full-width row with a selection accent bar down
/// its leading edge.
/// </summary>
public class VerticalTabItem : TabItem
{
}
