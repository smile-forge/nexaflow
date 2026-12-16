using System.Collections.Frozen;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Nexaflow.Visuals.Avalonia.Automation.Text;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

internal partial class PeerNode
{
    /// <summary>
    /// The peer properties whose changes UI Automation is told of, and the UI Automation property each is: those Avalonia's
    /// bridge tells, and a value's own (<see cref="ValuePatternIdentifiers"/>), which Avalonia's peers raise and its bridge drops.
    /// </summary>
    private static readonly FrozenDictionary<AutomationProperty, UiaProperty> ToldProperties = new Dictionary<AutomationProperty, UiaProperty>
    {
        [AutomationElementIdentifiers.AutomationIdProperty] = UiaProperty.AutomationId,
        [AutomationElementIdentifiers.BoundingRectangleProperty] = UiaProperty.BoundingRectangle,
        [AutomationElementIdentifiers.ClassNameProperty] = UiaProperty.ClassName,
        [AutomationElementIdentifiers.NameProperty] = UiaProperty.Name,
        [AutomationElementIdentifiers.HelpTextProperty] = UiaProperty.HelpText,
        [AutomationElementIdentifiers.LandmarkTypeProperty] = UiaProperty.LandmarkType,
        [AutomationElementIdentifiers.HeadingLevelProperty] = UiaProperty.HeadingLevel,
        [AutomationElementIdentifiers.ItemStatusProperty] = UiaProperty.ItemStatus,
        [ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty] = UiaProperty.ExpandCollapseExpandCollapseState,
        [RangeValuePatternIdentifiers.IsReadOnlyProperty] = UiaProperty.RangeValueIsReadOnly,
        [RangeValuePatternIdentifiers.MaximumProperty] = UiaProperty.RangeValueMaximum,
        [RangeValuePatternIdentifiers.MinimumProperty] = UiaProperty.RangeValueMinimum,
        [RangeValuePatternIdentifiers.ValueProperty] = UiaProperty.RangeValueValue,
        [ScrollPatternIdentifiers.HorizontallyScrollableProperty] = UiaProperty.ScrollHorizontallyScrollable,
        [ScrollPatternIdentifiers.HorizontalScrollPercentProperty] = UiaProperty.ScrollHorizontalScrollPercent,
        [ScrollPatternIdentifiers.HorizontalViewSizeProperty] = UiaProperty.ScrollHorizontalViewSize,
        [ScrollPatternIdentifiers.VerticallyScrollableProperty] = UiaProperty.ScrollVerticallyScrollable,
        [ScrollPatternIdentifiers.VerticalScrollPercentProperty] = UiaProperty.ScrollVerticalScrollPercent,
        [ScrollPatternIdentifiers.VerticalViewSizeProperty] = UiaProperty.ScrollVerticalViewSize,
        [SelectionPatternIdentifiers.CanSelectMultipleProperty] = UiaProperty.SelectionCanSelectMultiple,
        [SelectionPatternIdentifiers.IsSelectionRequiredProperty] = UiaProperty.SelectionIsSelectionRequired,
        [SelectionPatternIdentifiers.SelectionProperty] = UiaProperty.SelectionSelection,
        [SelectionItemPatternIdentifiers.IsSelectedProperty] = UiaProperty.SelectionItemIsSelected,
        [SelectionItemPatternIdentifiers.SelectionContainerProperty] = UiaProperty.SelectionItemSelectionContainer,
        [TogglePatternIdentifiers.ToggleStateProperty] = UiaProperty.ToggleToggleState,
        [ValuePatternIdentifiers.ValueProperty] = UiaProperty.ValueValue,
        [ValuePatternIdentifiers.IsReadOnlyProperty] = UiaProperty.ValueIsReadOnly,
    }.ToFrozenDictionary();

    private ITextPatternProvider? _text;

    /// <summary>
    /// Listens to what the peer says changed — its properties, its children, its text when it has some — to tell UI Automation.
    /// On the UI thread, when the element is made.
    /// </summary>
    private void Listen(AutomationPeer peer)
    {
        peer.PropertyChanged += OnPropertyChanged;
        peer.ChildrenChanged += OnChildrenChanged;

        _text = peer.GetProvider<ITextPatternProvider>();
        if (_text is not null)
        {
            _text.TextSelectionChanged += OnTextSelectionChanged;
            _text.TextChanged += OnTextChanged;
        }
    }

    /// <summary>The element let go of, and no longer listening to its peer.</summary>
    public override void Release()
    {
        if (IsReleased) return;

        var peer = Peer;
        peer.PropertyChanged -= OnPropertyChanged;
        peer.ChildrenChanged -= OnChildrenChanged;
        if (_text is not null)
        {
            _text.TextSelectionChanged -= OnTextSelectionChanged;
            _text.TextChanged -= OnTextChanged;
        }

        base.Release();
    }

    /// <summary>Whether anything is listening, and this element still there to be talked about.</summary>
    private bool Heard => !IsReleased && Window.Events.IsListening;

    private void OnPropertyChanged(object? sender, AutomationPropertyChangedEventArgs e)
    {
        if (!Heard || !ToldProperties.TryGetValue(e.Property, out var property)) return;

        var events = Window.Events;
        events.RaisePropertyChanged(this, property, Told(property, e.OldValue, isNew: false), Told(property, e.NewValue, isNew: true));

        // A live region's name is what it announces: changing it is the announcement.
        if (property == UiaProperty.Name && Peer.GetLiveSetting() != AutomationLiveSetting.Off)
            events.RaiseAutomationEvent(this, UiaEvent.LiveRegionChanged);
    }

    private void OnChildrenChanged(object? sender, EventArgs e)
    {
        if (Heard) Window.Events.RaiseStructureChanged(this, StructureChangeType.ChildrenInvalidated);
    }

    private void OnTextSelectionChanged(object? sender, EventArgs e)
    {
        if (Heard) Window.Events.RaiseAutomationEvent(this, UiaEvent.TextSelectionChanged);
    }

    private void OnTextChanged(object? sender, EventArgs e)
    {
        if (Heard) Window.Events.RaiseAutomationEvent(this, UiaEvent.TextChanged);
    }

    /// <summary>
    /// A changed value in the form UI Automation reads <paramref name="property"/> in. A bounding rectangle is told as the
    /// element now stands on the screen — the peer reports it in its window's space, which a client cannot place — and its old
    /// value is not known.
    /// </summary>
    private object? Told(UiaProperty property, object? value, bool isNew) => property switch
    {
        UiaProperty.BoundingRectangle => isNew ? Rectangle(ScreenBounds()) : null,
        UiaProperty.ExpandCollapseExpandCollapseState => value is ExpandCollapseState state ? UiaTranslation.ExpandCollapseState(state) : null,
        UiaProperty.LandmarkType => UiaTranslation.Landmark(value as AutomationLandmarkType?),
        UiaProperty.HeadingLevel => value is int level ? (int)UiaTranslation.HeadingLevel(level) : null,
        UiaProperty.SelectionSelection => value is IReadOnlyList<AutomationPeer> peers ? Nodes(peers) : null,
        UiaProperty.SelectionItemSelectionContainer => Window.NodeFor(value as AutomationPeer),
        _ => value switch
        {
            Enum named => Convert.ToInt32(named),
            bool or int or double or string => value,
            _ => null,
        },
    };

    private static double[] Rectangle(UiaRect bounds) => [bounds.Left, bounds.Top, bounds.Width, bounds.Height];

    /// <summary>The elements standing for <paramref name="peers"/>, as UI Automation takes an array of them.</summary>
    internal IRawElementProviderSimple[] Nodes(IReadOnlyList<AutomationPeer> peers)
    {
        var nodes = new IRawElementProviderSimple[peers.Count];
        for (var i = 0; i < nodes.Length; i++) nodes[i] = Window.NodeFor(peers[i]);

        return nodes;
    }
}
