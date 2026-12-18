using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Icons;
using Nexaflow.Interaction;
using Nexaflow.Localization;
using Nexaflow.Shell.Converters;
using Nexaflow.Shell.Lifetime;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Icons;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// A pane's tabs: one <see cref="TabStripItem"/> each — the icon, the title shortened for the strip, and a close mark shown on
/// hover — with those that do not fit listed under an overflow button. A tab is activated by a click, dragged to another strip or
/// the ribbon, torn off by dropping it outside every window, and offers split, pin and close from its menu. Files and links dropped
/// on the strip open in tabs of their own.
/// </summary>
public partial class TabStrip : UserControl, IDropTarget
{
    public static readonly StyledProperty<Pane?> PaneProperty =
        AvaloniaProperty.Register<TabStrip, Pane?>(nameof(Pane));

    public static readonly StyledProperty<NexaWindowViewModel?> ShellProperty =
        AvaloniaProperty.Register<TabStrip, NexaWindowViewModel?>(nameof(Shell));

    /// <summary>The pane whose tabs are shown, and the parameter of its pane-wide actions.</summary>
    public Pane? Pane
    {
        get => GetValue(PaneProperty);
        set => SetValue(PaneProperty, value);
    }

    /// <summary>The window the strip is in, whose commands its tabs act through.</summary>
    public NexaWindowViewModel? Shell
    {
        get => GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    public TabStrip()
    {
        InitializeComponent();
        DropSurface.SetTarget(this, this);

        // The empty strip's menu: Split while unsplit, Close pane while split. A tab's own menu takes a click on a tab.
        ContextMenu = new ContextMenu();
        ContextMenu.Opening += OnStripMenuOpening;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PaneProperty) return;
        if (change.OldValue is Pane old)
        {
            old.Pages.CollectionChanged -= OnTabsChanged;
            old.PropertyChanged -= OnPaneChanged;
        }
        if (change.NewValue is Pane pane)
        {
            pane.Pages.CollectionChanged += OnTabsChanged;
            pane.PropertyChanged += OnPaneChanged;
        }
        RebuildAndLayout();
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildAndLayout();

    /// <summary>The tab in front changed in place — stepped to from the keyboard — so what the overflow holds is decided again.</summary>
    private void OnPaneChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Pane.ActivePage)) MeasureOverflow();
    }

    private void RebuildAndLayout()
    {
        VisiblePanel.Children.Clear();
        OverflowList.Children.Clear();
        if (Pane is not { } pane) return;

        foreach (var tab in pane.Pages) VisiblePanel.Children.Add(BuildTab(tab));
        AnimateStripInIfFirst();
        Dispatcher.UIThread.Post(MeasureOverflow, DispatcherPriority.Render);
    }

    // The strip fades in the first time it fills (a workspace opening, a session restored), not on every tab added or closed: the
    // tabs a burst of opens adds ease in together rather than popping. It resets when the strip empties.
    private bool _tabsAnimatedIn;

    private void AnimateStripInIfFirst()
    {
        if (VisiblePanel.Children.Count == 0) { _tabsAnimatedIn = false; return; }
        if (_tabsAnimatedIn) return;
        _tabsAnimatedIn = true;
        _ = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(200),
            Easing   = new CubicEaseOut(),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.0) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1.0) } },
            },
        }.RunAsync(VisiblePanel);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        MeasureOverflow();
    }

    private void MeasureOverflow()
    {
        OverflowList.Children.Clear();
        double available = Bounds.Width;
        if (Pane is null || available <= 0) return;

        foreach (var child in VisiblePanel.Children)
        {
            child.IsVisible = true;
            child.Measure(Size.Infinity);
        }

        if (VisiblePanel.Children.Sum(c => c.DesiredSize.Width) <= available)
        {
            OverflowBtn.IsVisible = false;
            return;
        }

        OverflowBtn.IsVisible = true;
        OverflowBtn.Measure(Size.Infinity);
        double usable = available - OverflowBtn.DesiredSize.Width - VisiblePanel.Margin.Left - VisiblePanel.Margin.Right;
        // The tab in front is never in the overflow: its room is taken first, and the others fill what is left in their order.
        var front = VisiblePanel.Children.FirstOrDefault(child => child.DataContext is Page tab && tab == Pane.ActivePage);
        double used = front?.DesiredSize.Width ?? 0;

        foreach (var child in VisiblePanel.Children)
        {
            if (child == front) continue;
            var width = child.DesiredSize.Width;
            if (used + width <= usable) { used += width; continue; }
            child.IsVisible = false;
            if (child.DataContext is Page tab) OverflowList.Children.Add(BuildOverflowItem(tab));
        }
    }

    // ── A tab ─────────────────────────────────────────────────────────────

    /// <summary>A page's icon, kept as text, as the icon it names.</summary>
    private static readonly FuncValueConverter<string?, IconRef> IconOfText = new(IconRef.Parse);

    private static readonly FuncValueConverter<PageBadge?, IconRef> IconOfBadge = new(badge => badge is null ? default : IconRef.Parse(badge.Icon));
    private static readonly FuncValueConverter<PageBadge?, string?> WordsOfBadge = new(badge => badge?.Description);

    /// <summary>A page's own picture, as the tab draws it; bytes that are no picture draw nothing.</summary>
    private static readonly FuncValueConverter<byte[]?, Bitmap?> PictureOfBytes = new(bytes =>
    {
        if (bytes is not { Length: > 0 }) return null;
        try { return new Bitmap(new MemoryStream(bytes)); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or NotSupportedException) { return null; }
    });

    private TabStripItem BuildTab(Page tab)
    {
        // Drawn in the tab's own colour, as the ribbon draws its icons, never in an emoji's colours — unless the page has a picture of
        // its own, a web site's icon; while the page is at work, an arc turns in their place.
        var glyph   = new IconGlyph { FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
                                      [!IconGlyph.IconProperty] = new Binding(nameof(Page.Icon)) { Converter = IconOfText },
                                      [!IsVisibleProperty]      = new Binding(nameof(Page.IconPicture)) { Converter = ObjectConverters.IsNull } };
        var picture = new Image { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center,
                                  [!Image.SourceProperty] = new Binding(nameof(Page.IconPicture)) { Converter = PictureOfBytes },
                                  [!IsVisibleProperty]    = new Binding(nameof(Page.IconPicture)) { Converter = ObjectConverters.IsNotNull } };
        var busy    = new Avalonia.Controls.Shapes.Path
        {
            Classes         = { "tabBusy" },
            Data            = Geometry.Parse("M 6 1 A 5 5 0 1 1 1 6"),
            RenderTransform = new RotateTransform(),
            [!IsVisibleProperty] = new Binding(nameof(Page.IsBusy)),
        };
        var icon    = new Panel
        {
            Margin   = new Thickness(0, 0, 6, 0),
            MinWidth = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new Panel { Children = { glyph, picture }, [!IsVisibleProperty] = new Binding(nameof(Page.IsBusy)) { Converter = BoolConverters.Not } }, busy },
        };
        // What the page is doing that the person should know of — sound playing, say — after the title, its words its tooltip.
        var badge   = new IconGlyph
        {
            FontSize = 12, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            [!IconGlyph.IconProperty]              = new Binding(nameof(Page.Badge)) { Converter = IconOfBadge },
            [!IsVisibleProperty]                   = new Binding(nameof(Page.Badge)) { Converter = ObjectConverters.IsNotNull },
            [!ToolTip.TipProperty]                 = new Binding(nameof(Page.Badge)) { Converter = WordsOfBadge },
            [!AutomationProperties.NameProperty]   = new Binding(nameof(Page.Badge)) { Converter = WordsOfBadge },
        };
        AutomationProperties.SetAutomationId(badge, $"TabBadge_{tab.PageKind}");
        // An icon alone is no control to UI Automation, so a screen reader would pass over it: the badge is one, heard by its words.
        AutomationProperties.SetIsControlElementOverride(badge, true);
        // Shortened for the strip; the whole title is the tab's tooltip when it was shortened. Both read the page's real title, so
        // nothing downstream (quick-open, pinning, the session, the AI's context) ever sees the shortened form.
        var label = new TextBlock { FontSize = 12, [!TextBlock.TextProperty] = new Binding(nameof(Page.Title)) { Converter = TabTitleConverter.Instance } };
        var close = new Button
        {
            Classes = { "tabClose" },
            Content = new TextBlock { Text = "✕", FontSize = 12 },
            Margin  = new Thickness(6, 0, 0, 0),
        };
        AutomationProperties.SetAutomationId(close, $"CloseTab_{tab.PageKind}");
        close.Click += (_, e) => { e.Handled = true; Shell?.CloseTabCommand.Execute(tab); };

        var item = new ShellTabItem(() => Shell?.ActivateTabCommand.Execute(tab))
        {
            Classes     = { "nexaTab" },
            DataContext = tab,
            Content     = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { icon, label, badge, close } },
            [!TabStripItem.IsSelectedProperty]      = new Binding(nameof(Page.IsActive)),
            [!ToolTip.TipProperty]                  = new Binding(nameof(Page.Title)) { Converter = TabTitleTooltipConverter.Instance },
        };
        AutomationProperties.SetAutomationId(item, $"TabItem_{tab.PageKind}");

        WireDrag(item, tab, close);

        // The menu is built as it opens, so split and close-pane follow the pane as it is then.
        var menu = new ContextMenu();
        menu.Opening += (_, _) => PopulateTabMenu(menu, tab);
        item.ContextMenu = menu;
        return item;
    }

    // A press arms a drag; a release that did not become one activates the tab. Activation waits for the release so a drag that
    // starts on an inactive tab is not cut short by the strip rebuilding as the tab comes to the front. A press on the close mark is
    // the mark's own: the tab takes it in the tunnel, before the button would see it, so it is let through untouched.
    private void WireDrag(TabStripItem item, Page tab, Button close)
    {
        PointerPressedEventArgs? pressed = null;

        item.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(item).Properties.IsLeftButtonPressed) return;
            if (e.Source is Visual source && (source == close || close.IsVisualAncestorOf(source))) return;
            pressed = e;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);

        item.AddHandler(PointerReleasedEvent, (_, _) =>
        {
            if (pressed is not null) Shell?.ActivateTabCommand.Execute(tab);
            pressed = null;
        }, RoutingStrategies.Tunnel);

        item.AddHandler(PointerMovedEvent, async (_, e) =>
        {
            if (pressed is null) return;
            var moved = e.GetPosition(item) - pressed.GetPosition(item);
            if (Math.Abs(moved.X) < 4 && Math.Abs(moved.Y) < 4) return;

            var start = pressed;
            pressed = null;
            await DragOut(start, tab);
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>
    /// Drags <paramref name="tab"/>: dropped on a strip it moves there, on the ribbon it is pinned; dropped where no window of the
    /// app is, it is torn off into a window of its own.
    /// </summary>
    private async Task DragOut(PointerPressedEventArgs pressed, Page tab)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;

        using var data = await PayloadTransfer.FromAsync(ComposedPayload.Empty.With(Page.DragKind, tab), storage);
        await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Move);

        if (Pane?.Pages.Contains(tab) == true && !PointerOverAnyWindow() && Shell?.TearOffTabCommand.CanExecute(tab) == true)
            Shell.TearOffTabCommand.Execute(tab);
    }

    /// <summary>Whether the pointer is over any of the app's windows now — a drag that ended anywhere else ended on the desktop.</summary>
    private static bool PointerOverAnyWindow()
    {
        if (ShellLifetime.Running is not { } lifetime) return true;
        var (x, y) = lifetime.Platform.Monitors.Pointer();
        return lifetime.Windows.Any(window =>
            window.IsVisible
            && new Avalonia.PixelRect(window.Position, Avalonia.PixelSize.FromSize(window.FrameSize ?? window.ClientSize, window.RenderScaling))
                .Contains(new Avalonia.PixelPoint(x, y)));
    }

    // ── Menus ─────────────────────────────────────────────────────────────

    private void PopulateTabMenu(ContextMenu menu, Page tab)
    {
        menu.Items.Clear();
        if (Shell is not { } shell) return;

        int splitGroup = menu.Items.Count;
        AddIfExecutable(menu, Str.Get("Shell.Tabs.Menu.SplitRight"),  shell.SplitRightCommand,        tab);
        AddIfExecutable(menu, Str.Get("Shell.Tabs.Menu.CloseOthers"), shell.CloseOthersInPaneCommand, tab);
        if (menu.Items.Count > splitGroup) menu.Items.Add(new Separator());

        menu.Items.Add(MakeItem(Str.Get("Shell.Tabs.Menu.PinToRibbon"),     shell.PinTabToRibbonCommand, new TabPinRequest(tab)));
        menu.Items.Add(MakeItem(Str.Get("Shell.Tabs.Menu.OpenInNewWindow"), shell.TearOffTabCommand,     tab));
        AddIfExecutable(menu, Str.Get("Shell.Tabs.Menu.ClosePane"), shell.ClosePaneCommand, Pane);
    }

    private void OnStripMenuOpening(object? sender, CancelEventArgs e)
    {
        // A right-click on a tab opens the tab's own menu; this one is the empty strip's.
        if (ContextMenu is not { } menu || Shell is not { } shell) { e.Cancel = true; return; }
        if (VisiblePanel.Children.Any(child => child.IsPointerOver)) { e.Cancel = true; return; }

        menu.Items.Clear();
        AddIfExecutable(menu, Str.Get("Shell.Tabs.Menu.Split"),     shell.SplitEmptyCommand, null);
        AddIfExecutable(menu, Str.Get("Shell.Tabs.Menu.ClosePane"), shell.ClosePaneCommand,  Pane);
        if (menu.Items.Count == 0) e.Cancel = true;
    }

    private static void AddIfExecutable(ContextMenu menu, string header, System.Windows.Input.ICommand command, object? parameter)
    {
        if (command.CanExecute(parameter)) menu.Items.Add(MakeItem(header, command, parameter));
    }

    private static MenuItem MakeItem(string header, System.Windows.Input.ICommand command, object? parameter)
        => new() { Header = header, Command = command, CommandParameter = parameter };

    // ── Overflow ──────────────────────────────────────────────────────────

    private Control BuildOverflowItem(Page tab)
    {
        var button = new Button
        {
            Classes = { "overflowEntry" },
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new IconGlyph { Icon = IconRef.Parse(tab.Icon), FontSize = 13, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = tab.Title, FontSize = 12 },
                },
            },
        };
        AutomationProperties.SetAutomationId(button, $"TabOverflow_{tab.PageKind}");
        button.Click += (_, _) =>
        {
            OverflowPopup.IsOpen = false;
            Shell?.ActivateTabCommand.Execute(tab);
        };
        return button;
    }

    private void OnOverflowClick(object? sender, RoutedEventArgs e) => OverflowPopup.IsOpen = !OverflowPopup.IsOpen;

    // ── Drop target ───────────────────────────────────────────────────────

    private static readonly string[] TabKinds = [Page.DragKind, DragKinds.Files, DragKinds.FileContents, DragKinds.Link];

    public IReadOnlyList<string> AcceptedKinds => TabKinds;

    /// <summary>A tab moves here; a file, or a link, opens here.</summary>
    public DropOffer? OfferDrop(DropRequest request)
        => request.Payload.Contains(Page.DragKind)
            ? new DropOffer(DropEffect.Move)
            : new DropOffer(DropEffect.Copy, Str.Get("Shell.Drop.OpenInTab"));

    public async Task AcceptDropAsync(DropRequest request)
    {
        if (request.Payload.Read(Page.DragKind) is Page tab)
        {
            ReceiveTab(tab);
            return;
        }

        IReadOnlyList<object> dropped = request.Payload.CarriesFiles()
            ? [.. request.Payload.FilesOnDisk().Select(path => new FileViewRequest(path))]
            : request.Payload.Link() is { } link ? [link] : [];
        if (dropped.Count == 0) return;

        // Opened once the drop has returned: building a page inside its callback holds the application it came from still.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        FocusPane();
        if (Shell?.OpenDroppedCommand.CanExecute(dropped) == true) Shell.OpenDroppedCommand.Execute(dropped);
    }

    private void ReceiveTab(Page tab)
    {
        if (Pane?.Pages.Contains(tab) == true) return;
        // The receive lands in this strip's pane, whether the tab comes from the other pane or another window.
        FocusPane();
        if (Shell?.ReceiveTabCommand.CanExecute(tab) == true) Shell.ReceiveTabCommand.Execute(tab);
    }

    private void FocusPane()
    {
        if (Pane is not null && Shell?.PaneActivatedCommand.CanExecute(Pane) == true) Shell.PaneActivatedCommand.Execute(Pane);
    }
}
