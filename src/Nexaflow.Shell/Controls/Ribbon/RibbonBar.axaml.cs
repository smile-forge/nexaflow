using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.Utilities;
using Avalonia.VisualTree;

using Nexaflow.Interaction;
using Nexaflow.Localization;
using Nexaflow.Shell.Models;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using Nexaflow.Visuals.Avalonia.Icons;

namespace Nexaflow.Shell.Controls.Ribbon;

/// <summary>
/// The ribbon's strip of items. Three arrangements, each tried only when the one before does not fit: every item at its own size;
/// every item compact, paired two to a column; compact with an overflow list for what still does not fit. A tab dropped on it is
/// pinned where it lands, as is anything a pin handler takes. Each button's menu opens it in a new window, renames, recolours,
/// re-icons, reshapes, resizes or deletes it.
/// </summary>
public partial class RibbonBar : UserControl, IDropTarget, IWeakEventSubscriber<PropertyChangedEventArgs>
{
    private const double MinWidthBeforeOverflow = 500;

    public static readonly StyledProperty<RibbonControl?> OwnerProperty =
        AvaloniaProperty.Register<RibbonBar, RibbonControl?>(nameof(Owner));

    /// <summary>The ribbon this strip draws: its items, and what pressing, opening and deleting one does.</summary>
    public RibbonControl? Owner
    {
        get => GetValue(OwnerProperty);
        set => SetValue(OwnerProperty, value);
    }

    private RibbonViewModel? ViewModel => Owner?.ViewModel;

    private ObservableCollection<RibbonItem>? Items => ViewModel?.Items;

    // ── Per-item elements ─────────────────────────────────────────────────
    // The ribbon is drawn in every window and edited rarely, so each item's element is built once and kept; the widths each
    // arrangement takes are kept until an item or the collection changes, so a resize that keeps the arrangement costs a comparison.

    private readonly Dictionary<RibbonItem, Control> _elements = [];

    /// <summary>Each direct child of the strip, with the item or the pair of items it shows.</summary>
    private readonly Dictionary<Control, List<RibbonItem>> _childItems = [];

    /// <summary>The items that did not fit; their entries are built as the overflow list opens.</summary>
    private readonly List<RibbonItem> _overflowItems = [];

    private bool? _shownCompact;
    private double? _preferredWidth, _compactWidth;
    private bool _layoutQueued;
    private ObservableCollection<RibbonItem>? _watched;

    public RibbonBar()
    {
        InitializeComponent();
        DropSurface.SetTarget(this, this);
        // Escape puts a picker away, back to the button it was opened from.
        StyleFlyoutCard.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            StyleFlyout.IsOpen = false;
            StyleFlyout.PlacementTarget?.Focus(NavigationMethod.Directional);
        };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == OwnerProperty) Watch(Items);
    }

    /// <summary>The items shown are the ribbon view-model's, whose collection is replaced as the workspace changes.</summary>
    private void Watch(ObservableCollection<RibbonItem>? items)
    {
        if (_watched is not null) _watched.CollectionChanged -= OnItemsChanged;
        foreach (var item in _elements.Keys.ToList()) Forget(item);
        _watched = items;
        if (_watched is not null) _watched.CollectionChanged += OnItemsChanged;
        if (ViewModel is { } vm)
        {
            vm.PropertyChanged -= OnViewModelChanged;
            vm.PropertyChanged += OnViewModelChanged;
        }
        RebuildItems();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RibbonViewModel.Items) && !ReferenceEquals(Items, _watched)) Watch(Items);
    }

    private Control ElementFor(RibbonItem item)
    {
        if (_elements.TryGetValue(item, out var existing)) return existing;

        Control element;
        if (item.Kind == RibbonItemKind.Separator)
        {
            var line = new Rectangle { Width = 1, Margin = new Thickness(4, 14, 4, 10), VerticalAlignment = VerticalAlignment.Stretch };
            line.SetResourceReference(Shape.FillProperty, "BorderBrush");
            element = line;
        }
        else
        {
            // The menu's items are filled as it opens: an empty menu costs nothing until then.
            var button = new RibbonItemButton { Item = item };
            var menu = new ContextMenu();
            menu.Opening += (_, _) => FillItemMenu(menu, item, button);
            button.ContextMenu = menu;
            button.Click += (_, _) => Owner?.Run(item);
            element = button;
        }

        WeakEvents.ThreadSafePropertyChanged.Subscribe(item, this);
        _elements[item] = element;
        return element;
    }

    /// <summary>A change that can move the layout (size, text, glyph, shape) drops the kept widths and lays out again once; a colour
    /// change is the button's alone.</summary>
    void IWeakEventSubscriber<PropertyChangedEventArgs>.OnEvent(object? sender, WeakEvent ev, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RibbonItem.Foreground) or nameof(RibbonItem.Background)
                           or nameof(RibbonItem.BorderColor) or nameof(RibbonItem.IsActive)) return;
        InvalidateLayout();
    }

    private void Forget(RibbonItem item)
    {
        if (!_elements.Remove(item, out var element)) return;
        WeakEvents.ThreadSafePropertyChanged.Unsubscribe(item, this);
        (element.Parent as Panel)?.Children.Remove(element);
    }

    // ── A button's menu ───────────────────────────────────────────────────

    private void FillItemMenu(ContextMenu menu, RibbonItem item, Control anchor)
    {
        menu.Items.Clear();

        menu.Items.Add(Entry(Str.Get("Shell.Ribbon.Menu.OpenInNewWindow"), () => Owner?.RunInNewWindow(item)));
        menu.Items.Add(new Separator());

        menu.Items.Add(Entry(Str.Get("Shell.Ribbon.Menu.Rename"), () =>
            Owner?.Shell?.ShowPrompt(
                Str.Get("Shell.Ribbon.Rename.Title"), Str.Get("Shell.Ribbon.Rename.Prompt"), item.Label,
                onConfirm: name =>
                {
                    name = name.Trim();
                    if (string.IsNullOrEmpty(name) || name == item.Label) return;
                    item.Label = name;   // saved through the view-model and followed by every window
                },
                onCancel: () => { })));

        var recolour = new MenuItem { Header = Str.Get("Shell.Ribbon.Menu.Recolour") };
        recolour.Items.Add(ColourEntry(Str.Get("Shell.Ribbon.Menu.TextColour"),       item, anchor, RibbonColourSlot.Foreground));
        recolour.Items.Add(ColourEntry(Str.Get("Shell.Ribbon.Menu.BackgroundColour"), item, anchor, RibbonColourSlot.Background));
        recolour.Items.Add(ColourEntry(Str.Get("Shell.Ribbon.Menu.BorderColour"),     item, anchor, RibbonColourSlot.Border));
        menu.Items.Add(recolour);

        menu.Items.Add(Entry(Str.Get("Shell.Ribbon.Menu.ChangeIcon"), () => ShowIconFlyout(item, anchor)));

        var shape = new MenuItem { Header = Str.Get("Shell.Ribbon.Menu.Shape") };
        foreach (var (value, name) in RibbonShapeNames.All())
        {
            var entry = new MenuItem { Header = name, ToggleType = MenuItemToggleType.Radio, IsChecked = item.Shape == value };
            entry.Click += (_, _) => item.Shape = value;
            shape.Items.Add(entry);
        }
        menu.Items.Add(shape);

        menu.Items.Add(Entry(item.IsHalf ? Str.Get("Shell.Ribbon.Menu.Grow") : Str.Get("Shell.Ribbon.Menu.Shrink"), () => item.IsHalf = !item.IsHalf));
        menu.Items.Add(new Separator());

        var delete = Entry(Str.Get("Shell.Ribbon.Menu.Delete"), () => Owner?.Delete(item));
        delete.Classes.Add("danger");
        menu.Items.Add(delete);
    }

    private static MenuItem Entry(string header, Action run)
    {
        var entry = new MenuItem { Header = header };
        entry.Click += (_, _) => run();
        return entry;
    }

    private MenuItem ColourEntry(string header, RibbonItem item, Control anchor, RibbonColourSlot slot)
        => Entry(header, () => ShowColourFlyout(header, item, anchor, slot));

    // ── The pop-out pickers ───────────────────────────────────────────────

    private object? FindTheme(object key) => this.TryFindResource(key, ActualThemeVariant, out var found) ? found : null;

    private void ShowColourFlyout(string title, RibbonItem item, Control anchor, RibbonColourSlot slot)
    {
        var picker = new ColorPicker
        {
            Width            = 340,
            AutomationPrefix = "RibbonQuick_Colour",
            DefaultColor     = RibbonColourSlots.ThemeDefault(slot, FindTheme),
            [!ColorPicker.ValueProperty] = new Binding(RibbonColourSlots.PropertyName(slot)) { Source = item, Mode = BindingMode.TwoWay },
        };
        // An outline colour with no outline would change nothing; the first one picked brings a thin outline.
        if (slot == RibbonColourSlot.Border)
            picker.ValueChanged += (_, _) =>
            {
                // The picker's own value: it says it changed before its binding has given the button the colour.
                if (item.BorderWeight == RibbonBorderWeight.None && !picker.Value.IsDefault) item.BorderWeight = RibbonBorderWeight.Thin;
            };

        var caption = new TextBlock { Text = title, FontSize = 11, Margin = new Thickness(0, 0, 0, 6) };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        OpenFlyout(new StackPanel { Children = { caption, picker } }, anchor);
    }

    private void ShowIconFlyout(RibbonItem item, Control anchor)
    {
        var picker = new IconPicker { Width = 340, Height = 320, AutomationPrefix = "RibbonQuick_Icons", SelectedIcon = item.Icon };
        picker.ViewModel.Picked += icon =>
        {
            item.Icon = icon;
            StyleFlyout.IsOpen = false;
        };
        OpenFlyout(picker, anchor);
        picker.AttachedToVisualTree += (_, _) => picker.FocusSearch();
    }

    // Opened once the closing menu has let go of the pointer and focus, or the light-dismissed flyout would close as it appears.
    private void OpenFlyout(Control content, Control anchor)
    {
        StyleFlyout.IsOpen = false;
        StyleFlyoutCard.Child = content;
        StyleFlyout.PlacementTarget = anchor;
        Dispatcher.UIThread.Post(() =>
        {
            StyleFlyout.IsOpen = true;
            // The keyboard goes with it: to the picker's first control, unless the picker takes it to one of its own.
            StyleFlyoutCard.UpdateLayout();
            if (!StyleFlyoutCard.IsKeyboardFocusWithin)
                StyleFlyoutCard.GetVisualDescendants().OfType<InputElement>()
                               .FirstOrDefault(control => control is { Focusable: true, IsTabStop: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true })
                               ?.Focus(NavigationMethod.Directional);
        }, DispatcherPriority.Input);
    }

    // ── Drops ─────────────────────────────────────────────────────────────

    public IReadOnlyList<string> AcceptedKinds => [Page.DragKind, .. PinHandlers.SelectMany(handler => handler.AcceptedKinds)];

    private IReadOnlyList<IRibbonPinHandler> PinHandlers => ViewModel?.PinHandlers ?? [];

    public DropOffer? OfferDrop(DropRequest request)
    {
        var overEdit = this.TranslatePoint(new Point(request.At.X, request.At.Y), EditBtn);
        if (overEdit is { X: >= 0 } at && at.X <= EditBtn.Bounds.Width) return DropOffer.Refused;

        var effect = request.Payload.Contains(Page.DragKind) ? DropEffect.Move : DropEffect.Copy;
        return new DropOffer(effect, Str.Get("Shell.Drop.PinToRibbon"));
    }

    public Task AcceptDropAsync(DropRequest request)
    {
        int insertAt = InsertIndexAt(this.TranslatePoint(new Point(request.At.X, request.At.Y), ItemsPanel) ?? default);

        if (request.Payload.Read(Page.DragKind) is Page tab)
            ViewModel?.PinCommand.Execute(new TabPinRequest(tab, insertAt));
        else
            ViewModel?.PinFromHandlerCommand.Execute(new RibbonPinRequest(request.Payload, insertAt));
        return Task.CompletedTask;
    }

    private int InsertIndexAt(Point inPanel)
    {
        if (Items is null || ItemsPanel.Children.Count == 0) return -1;

        foreach (var child in ItemsPanel.Children)
        {
            if (!child.IsVisible) continue;
            double middle = child.Bounds.X + child.Bounds.Width / 2;
            if (inPanel.X >= middle) continue;
            // The first item the child shows.
            return _childItems.TryGetValue(child, out var shown) && shown.Count > 0 ? Items.IndexOf(shown[0]) : ItemsPanel.Children.IndexOf(child);
        }
        return -1;
    }

    // ── Layout ────────────────────────────────────────────────────────────

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        HashSet<RibbonItem> live = Items is null ? [] : new(Items);
        foreach (var item in _elements.Keys.Where(i => !live.Contains(i)).ToList()) Forget(item);
        RebuildItems();
    }

    private void RebuildItems()
    {
        InvalidateWidths();
        if (Items is null) { DetachAll(); return; }
        Arrange(compact: false);
        QueueLayout();
    }

    private void InvalidateLayout()
    {
        InvalidateWidths();
        QueueLayout();
    }

    private void InvalidateWidths()
    {
        _preferredWidth = _compactWidth = null;
        _shownCompact   = null;
    }

    /// <summary>Several changes in one dispatcher turn lay out once.</summary>
    private void QueueLayout()
    {
        if (_layoutQueued) return;
        _layoutQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _layoutQueued = false;
            MeasureLayout();
        }, DispatcherPriority.Render);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        MeasureLayout();
    }

    private void MeasureLayout()
    {
        if (Items is not { Count: > 0 }) return;

        EditBtn.Measure(Size.Infinity);
        double available = Bounds.Width - EditBtn.DesiredSize.Width;
        if (available <= 0) return;

        _preferredWidth ??= WidthOf(compact: false);
        if (_preferredWidth <= available)
        {
            Arrange(compact: false);
            HideOverflow();
            return;
        }

        _compactWidth ??= WidthOf(compact: true);
        Arrange(compact: true);
        if (_compactWidth <= available || available < MinWidthBeforeOverflow)
        {
            // It fits — or there is too little room for an overflow list to mean anything, so what shows stays.
            HideOverflow();
            return;
        }

        OverflowBtn.IsVisible = true;
        OverflowBtn.Measure(Size.Infinity);
        double usable = available - OverflowBtn.DesiredSize.Width;
        double used   = 0;
        _overflowItems.Clear();

        foreach (var child in ItemsPanel.Children)
        {
            child.IsVisible = true;
            child.Measure(Size.Infinity);
            double width = child.DesiredSize.Width;
            if (used + width <= usable) { used += width; continue; }
            child.IsVisible = false;
            if (_childItems.TryGetValue(child, out var hidden)) _overflowItems.AddRange(hidden);
        }
    }

    private double WidthOf(bool compact)
    {
        Arrange(compact);
        double total = 0;
        foreach (var child in ItemsPanel.Children)
        {
            child.Measure(Size.Infinity);
            total += child.DesiredSize.Width;
        }
        return total;
    }

    private void HideOverflow()
    {
        OverflowBtn.IsVisible = false;
        OverflowPopup.IsOpen  = false;
        _overflowItems.Clear();
        foreach (var child in ItemsPanel.Children) child.IsVisible = true;
    }

    private void DetachAll()
    {
        foreach (var column in _childItems.Keys.OfType<StackPanel>()) column.Children.Clear();
        ItemsPanel.Children.Clear();
        _childItems.Clear();
    }

    /// <summary>
    /// Puts the kept elements in the strip for one arrangement; nothing when it holds it already. Consecutive compact items are
    /// paired into a column, top and bottom; a lone compact item sits at the top of its column. Not compact, each item takes its own
    /// <see cref="RibbonItem.IsHalf"/>; compact, every button is.
    /// </summary>
    private void Arrange(bool compact)
    {
        if (Items is null || _shownCompact == compact) return;
        DetachAll();
        _shownCompact = compact;

        var items = Items.ToList();
        int i = 0;
        while (i < items.Count)
        {
            var item = items[i];
            if ((compact || item.IsHalf) && item.Kind != RibbonItemKind.Separator)
            {
                bool paired = i + 1 < items.Count && (compact || items[i + 1].IsHalf) && items[i + 1].Kind != RibbonItemKind.Separator;

                // A pair is centred as a group, so it lines up with the full-height buttons; a lone compact item is top-aligned.
                var column = new StackPanel
                {
                    Orientation       = Orientation.Vertical,
                    VerticalAlignment = paired ? VerticalAlignment.Center : VerticalAlignment.Top,
                    Margin            = new Thickness(2, 0),
                };
                column.Children.Add(Place(items[i], compactButton: true, paired ? new Thickness(0, 0, 0, 2) : new Thickness(0, 4, 0, 2)));
                if (paired) column.Children.Add(Place(items[i + 1], compactButton: true, new Thickness(0)));

                _childItems[column] = paired ? [items[i], items[i + 1]] : [item];
                ItemsPanel.Children.Add(column);
                i += paired ? 2 : 1;
            }
            else
            {
                var element = Place(item, compactButton: false, new Thickness(2, 0));
                _childItems[element] = [item];
                ItemsPanel.Children.Add(element);
                i++;
            }
        }
    }

    private Control Place(RibbonItem item, bool compactButton, Thickness buttonMargin)
    {
        var element = ElementFor(item);
        (element.Parent as Panel)?.Children.Remove(element);
        element.IsVisible = true;
        if (element is RibbonItemButton button)
        {
            button.IsCompact         = compactButton;
            button.Margin            = buttonMargin;
            button.VerticalAlignment = compactButton ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        }
        return element;
    }

    // ── Overflow and customise ────────────────────────────────────────────

    private Control BuildOverflowEntry(RibbonItem item)
    {
        var button = new Button
        {
            Classes = { "overflowEntry" },
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new ResourceIcon { Icon = item.Icon, Resource = item.IconResource, FontSize = 14, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = item.Label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center },
                },
            },
        };
        AutomationProperties.SetAutomationId(button, "RibbonOverflow_" + item.Label);
        button.Click += (_, _) =>
        {
            OverflowPopup.IsOpen = false;
            Owner?.Run(item);
        };
        return button;
    }

    private void OnOverflowClick(object? sender, RoutedEventArgs e)
    {
        if (!OverflowPopup.IsOpen)
        {
            OverflowList.Children.Clear();
            foreach (var item in _overflowItems) OverflowList.Children.Add(BuildOverflowEntry(item));
        }
        OverflowPopup.IsOpen = !OverflowPopup.IsOpen;
    }

    private void OnEditClick(object? sender, RoutedEventArgs e) => ViewModel?.ToggleEditCommand.Execute(null);

    /// <summary>Flashes the element showing <paramref name="item"/>: a duplicate drop was turned away.</summary>
    public void FlashItem(RibbonItem item)
    {
        foreach (var (child, items) in _childItems)
        {
            if (!items.Contains(item)) continue;
            _ = new Animation
            {
                Duration       = TimeSpan.FromMilliseconds(120),
                PlaybackDirection = PlaybackDirection.Alternate,
                IterationCount = new IterationCount(6),
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 1.0) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 0.15) } },
                },
            }.RunAsync(child);
            break;
        }
    }
}
