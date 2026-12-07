using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexaflow.Icons;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// A group of an edit panel's controls under its title — Light, Colour, Brush — that folds away at a press on the title, or
/// Space or Enter on it, so a person keeps open only what they are working with and the panel needs no scrolling for the rest.
/// An <see cref="Expander"/>: whether it is open is <see cref="Expander.IsExpanded"/>, bound to what remembers it
/// (<c>PanelFolds</c>), and to UI Automation it expands and collapses, named by its title.
/// </summary>
public class FoldingGroup : Expander
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<FoldingGroup, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<IconRef> IconProperty =
        AvaloniaProperty.Register<FoldingGroup, IconRef>(nameof(Icon));

    /// <summary>Raised as the group opens — and as it is first shown open — for a group whose controls are read when wanted.</summary>
    public static readonly RoutedEvent<RoutedEventArgs> OpenedEvent =
        RoutedEvent.Register<FoldingGroup, RoutedEventArgs>(nameof(Opened), RoutingStrategies.Bubble);

    /// <summary>What the group is called, at its head.</summary>
    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>The icon beside the title, as the icon set names it.</summary>
    public IconRef Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>The group opened, or was first shown open.</summary>
    public event EventHandler<RoutedEventArgs>? Opened
    {
        add => AddHandler(OpenedEvent, value);
        remove => RemoveHandler(OpenedEvent, value);
    }

    protected override Type StyleKeyOverride => typeof(FoldingGroup);

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (IsExpanded) RaiseEvent(new RoutedEventArgs(OpenedEvent, this));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsExpandedProperty) return;
        bool open = change.GetNewValue<bool>();
        if (open && IsLoaded) RaiseEvent(new RoutedEventArgs(OpenedEvent, this));
        (ControlAutomationPeer.FromElement(this) as FoldingGroupAutomationPeer)?.Changed(open);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FoldingGroupAutomationPeer(this);
}

/// <summary>A <see cref="FoldingGroup"/> to UI Automation: a group named by its title that expands and collapses.</summary>
internal sealed class FoldingGroupAutomationPeer(FoldingGroup owner) : ControlAutomationPeer(owner), IExpandCollapseProvider
{
    private FoldingGroup Group => (FoldingGroup)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

    protected override string GetClassNameCore() => nameof(FoldingGroup);

    protected override string? GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? name : Group.Title;

    public ExpandCollapseState ExpandCollapseState => Group.IsExpanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    public bool ShowsMenu => false;

    public void Expand() => Group.IsExpanded = true;

    public void Collapse() => Group.IsExpanded = false;

    /// <summary>Tells UI Automation the group opened or folded.</summary>
    internal void Changed(bool open) =>
        RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
                                  open ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded,
                                  open ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);
}
