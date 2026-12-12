using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// A row or list of controls the keyboard treats as one bar, as Windows' toolbars, tab rows and drop-down lists are: Tab goes into
/// it once — to the control last used there — and out again; the arrows move along it, round from the last to the first, and
/// Home and End go to its ends. Switch it on with <c>beh:ArrowKeyBar.IsEnabled="True"</c> on the bar's container. Its items are
/// the outermost controls in it that take focus, so a tab's close button stays the tab's.
/// <para>
/// A list a popup shows names the button that opens it with <c>beh:ArrowKeyBar.OpenedFrom</c>: opened from the keyboard, it
/// takes the focus on its first item, and Escape closes it and gives the button the focus back.
/// </para>
/// </summary>
public static class ArrowKeyBar
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsEnabled", typeof(ArrowKeyBar));

    public static void SetIsEnabled(AvaloniaObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(AvaloniaObject element) => element.GetValue(IsEnabledProperty);

    static ArrowKeyBar()
    {
        IsEnabledProperty.Changed.AddClassHandler<Control>(OnIsEnabledChanged);
        OpenedFromProperty.Changed.AddClassHandler<Control>(OnOpenedFromChanged);
    }

    private static void OnIsEnabledChanged(Control bar, AvaloniaPropertyChangedEventArgs e)
    {
        bar.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        if (e.GetNewValue<bool>())
        {
            bar.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble);
            KeyboardNavigation.SetTabNavigation(bar, KeyboardNavigationMode.Once);
        }
        else bar.ClearValue(KeyboardNavigation.TabNavigationProperty);
    }

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != global::Avalonia.Input.KeyModifiers.None || sender is not Control bar) return;

        var items = ItemsOf(bar);
        var at = e.Source is Visual source ? items.FindIndex(item => item == source || item.IsVisualAncestorOf(source)) : -1;
        if (at < 0) return;

        int? to = e.Key switch
        {
            Key.Left or Key.Up    => (at + items.Count - 1) % items.Count,
            Key.Right or Key.Down => (at + 1) % items.Count,
            Key.Home              => 0,
            Key.End               => items.Count - 1,
            _                     => null,
        };
        if (to is { } next) e.Handled = items[next].Focus(NavigationMethod.Directional);
    }

    public static readonly AttachedProperty<Control?> OpenedFromProperty =
        AvaloniaProperty.RegisterAttached<Control, Control?>("OpenedFrom", typeof(ArrowKeyBar));

    public static void SetOpenedFrom(AvaloniaObject element, Control? value) => element.SetValue(OpenedFromProperty, value);

    public static Control? GetOpenedFrom(AvaloniaObject element) => element.GetValue(OpenedFromProperty);

    private static void OnOpenedFromChanged(Control list, AvaloniaPropertyChangedEventArgs e)
    {
        list.AttachedToLogicalTree -= OnListPlaced;
        list.DetachedFromLogicalTree -= OnListRemoved;
        list.RemoveHandler(InputElement.KeyDownEvent, OnListKeyDown);
        if (PopupOf(list) is { } held) held.Opened -= OnPopupOpened;
        if (e.OldValue is Control oldOpener)
        {
            oldOpener.RemoveHandler(InputElement.KeyDownEvent, OnOpenerKeyDown);
            oldOpener.RemoveHandler(InputElement.PointerPressedEvent, OnOpenerPointerPressed);
        }
        if (e.NewValue is not Control opener) return;

        opener.AddHandler(InputElement.KeyDownEvent, OnOpenerKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        opener.AddHandler(InputElement.PointerPressedEvent, OnOpenerPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);

        list.AttachedToLogicalTree += OnListPlaced;
        list.DetachedFromLogicalTree += OnListRemoved;
        list.AddHandler(InputElement.KeyDownEvent, OnListKeyDown, RoutingStrategies.Bubble);
        if (PopupOf(list) is { } popup) Watch(popup, list);
    }

    /// <summary>
    /// The popup that shows a list is watched while the list is in it: the popup keeps its content between showings, so the list
    /// joins the tree once, and only the popup's opening says it is shown again.
    /// </summary>
    private static readonly AttachedProperty<Control?> ShownListProperty =
        AvaloniaProperty.RegisterAttached<Popup, Control?>("ShownList", typeof(ArrowKeyBar));

    private static Popup? PopupOf(Control list) => list.FindLogicalAncestorOfType<Popup>();

    private static void Watch(Popup popup, Control list)
    {
        popup.Opened -= OnPopupOpened;
        popup.SetValue(ShownListProperty, list);
        popup.Opened += OnPopupOpened;
    }

    private static void OnListPlaced(object? sender, LogicalTreeAttachmentEventArgs e)
    {
        if (sender is Control list && PopupOf(list) is { } popup) Watch(popup, list);
    }

    private static void OnListRemoved(object? sender, LogicalTreeAttachmentEventArgs e)
    {
        if (sender is Control list && PopupOf(list) is { } popup)
        {
            popup.Opened -= OnPopupOpened;
            popup.ClearValue(ShownListProperty);
        }
    }

    /// <summary>A list shown by a button the keyboard pressed takes the focus once laid out; one a click showed leaves it where it is.</summary>
    private static void OnPopupOpened(object? sender, EventArgs e)
    {
        if (sender is not Popup popup || popup.GetValue(ShownListProperty) is not { } list) return;
        if (GetOpenedFrom(list) is not { IsFocused: true } opener || !opener.GetValue(PressedByKeyboardProperty)) return;
        Dispatcher.UIThread.Post(() => FocusFirst(list), DispatcherPriority.Loaded);
    }

    /// <summary>Whether the button that opens a list was last pressed from the keyboard — Enter or Space — rather than clicked.</summary>
    private static readonly AttachedProperty<bool> PressedByKeyboardProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("PressedByKeyboard", typeof(ArrowKeyBar));

    private static void OnOpenerKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is Control opener && e.Key is Key.Enter or Key.Space) opener.SetValue(PressedByKeyboardProperty, true);
    }

    private static void OnOpenerPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control opener) opener.SetValue(PressedByKeyboardProperty, false);
    }

    private static void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Escape || e.KeyModifiers != global::Avalonia.Input.KeyModifiers.None || sender is not Control list) return;
        if (list.FindLogicalAncestorOfType<Popup>() is not { IsOpen: true } popup) return;

        popup.IsOpen = false;
        GetOpenedFrom(list)?.Focus(NavigationMethod.Directional);
        e.Handled = true;
    }

    /// <summary>Gives the first item of <paramref name="bar"/> the focus, as a list opened from the keyboard does. Returns whether it took it.</summary>
    public static bool FocusFirst(Control bar) => ItemsOf(bar).FirstOrDefault() is { } first && first.Focus(NavigationMethod.Directional);

    /// <summary>The bar's items, in the order they stand: the outermost shown, enabled controls in it that take focus.</summary>
    public static List<InputElement> ItemsOf(Control bar)
    {
        var items = new List<InputElement>();
        Collect(bar, items);
        return items;
    }

    private static void Collect(Visual visual, List<InputElement> items)
    {
        foreach (var child in visual.GetVisualChildren())
        {
            if (!child.IsEffectivelyVisible || child is InputElement { IsEffectivelyEnabled: false }) continue;
            if (child is InputElement { Focusable: true } item) items.Add(item);
            else Collect(child, items);
        }
    }
}
