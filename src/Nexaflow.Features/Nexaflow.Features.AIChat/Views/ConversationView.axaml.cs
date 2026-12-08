using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexaflow.Features.AIChat.ViewModels;
using Nexaflow.Features.AIChat.ViewModels.Timeline;
using Nexaflow.IO.Documents;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Page = Nexaflow.Features.Common.Page;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

namespace Nexaflow.Features.AIChat.Views;

/// <summary>
/// Draws a <see cref="ConversationViewModel"/>: one conversation. What it holds here is only what the view-model cannot say in a binding —
/// the add-context menu, built as it opens from what can be pinned then; the preview column's width, which collapses to nothing and comes
/// back at the width it was dragged to; bringing a search's hit into view, and the thread down to its end when a message of the user's
/// joins it; the thread's text copied as IO.Documents writes a copy; and whether the reader's Windows lets controls animate.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes, when it lets go of the view-model's events.
/// The conversation itself closes with its page (<see cref="Page.Closed"/>), not with this.
/// </para>
/// </summary>
[ViewFor(typeof(ConversationViewModel))]
internal partial class ConversationView : UserControl, IDisposable
{
    /// <summary>The preview's share of the width the first time it opens.</summary>
    private static readonly GridLength FirstPreviewWidth = new(35, GridUnitType.Star);

    /// <summary>The narrowest an open preview may be dragged to.</summary>
    private const double PreviewMinWidth = 220;

    /// <summary>The drag handle's width while the preview is open.</summary>
    private const double SplitterWidth = 5;

    private ConversationViewModel? _model;

    /// <summary>The width the preview had when it last closed, so a drag survives closing and reopening it.</summary>
    private GridLength _lastPreviewWidth = FirstPreviewWidth;

    public ConversationView() => InitializeComponent();

    public ConversationView(ConversationViewModel model) : this()
    {
        _model = model;

        // Copying the thread's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));

        // The add-context menu: the [+] opens it on a press or Enter, the banner on a right-click.
        AddContextButton.Click         += (_, _) => ShowContextSourceMenu(AddContextButton, atPointer: false);
        ContextBanner.ContextRequested += OnBannerContextRequested;

        model.PropertyChanged            += OnModelChanged;
        model.Timeline.CollectionChanged += OnTimelineChanged;

        ShowMotion(this, EventArgs.Empty);
        MotionPolicy.Changed += ShowMotion;

        DataContext = model;
        ShowPreviewColumn();
    }

    /// <summary>First shown: the thread opens at its newest message, as a conversation is picked up where it was left.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        ScrollToEndOnceLaidOut();
    }

    // ── The add-context menu ──────────────────────────────────────────────

    private void OnBannerContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        ShowContextSourceMenu(ContextBanner, atPointer: true);
        e.Handled = true;
    }

    /// <summary>
    /// Opens a menu made for this opening, so it lists what can be pinned now — tabs open and close while it is shut — whole before it is
    /// measured. It is <paramref name="anchor"/>'s attached flyout while it is open.
    /// </summary>
    private void ShowContextSourceMenu(Control anchor, bool atPointer)
    {
        if (_model is not { } model) return;
        var menu = ContextSourceMenu(model);
        FlyoutBase.SetAttachedFlyout(anchor, menu);
        menu.ShowAt(anchor, atPointer);
    }

    /// <summary>
    /// What can be pinned now, read as the menu opens since tabs open and close while it is shut: the open tabs (a submenu — the route
    /// without a drag to what the banner's drop already takes), then the pages this workspace can make with no tab of their own.
    /// </summary>
    private static MenuFlyout ContextSourceMenu(ConversationViewModel model)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };

        var tabs = model.AvailableOpenTabs;
        var openTabs = new MenuItem { Header = Str.Get("AIChat.Conversation.Context.OpenTabs"), IsEnabled = tabs.Count > 0 };
        foreach (var tab in tabs)
            openTabs.Items.Add(new MenuItem { Header = Label(tab), Command = model.AddOpenTabCommand, CommandParameter = tab });
        menu.Items.Add(openTabs);

        var pages = model.AvailableContextPages;
        if (pages.Count == 0) return menu;

        menu.Items.Add(new Separator());
        foreach (var page in pages)
            menu.Items.Add(new MenuItem { Header = Label(page), Command = model.AddContextPageCommand, CommandParameter = page });
        return menu;
    }

    private static string Label(Page page)
        => string.IsNullOrEmpty(page.Icon) ? page.Title : $"{page.Icon}  {page.Title}";

    // ── What the view-model says that a binding cannot ───────────────────

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ConversationViewModel.IsPreviewOpen):         ShowPreviewColumn(); break;
            case nameof(ConversationViewModel.ScrollToTimelineIndex): BringSearchHitIntoView(); break;
        }
    }

    /// <summary>A message of the user's joined the thread — sent, or a loaded conversation's — so the thread goes down to it, wherever
    /// the reader had scrolled. Growth that is not theirs (a reply being written) follows the end only if they were at it.</summary>
    private void OnTimelineChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems?.OfType<TimelineUserMessage>().Any() == true)
            ScrollToEndOnceLaidOut();
    }

    /// <summary>The thread's end is known only once what joined it has been measured.</summary>
    private void ScrollToEndOnceLaidOut()
    {
        MessageScroller.LayoutUpdated -= ScrollToEndNow;
        MessageScroller.LayoutUpdated += ScrollToEndNow;
    }

    private void ScrollToEndNow(object? sender, EventArgs e)
    {
        MessageScroller.LayoutUpdated -= ScrollToEndNow;
        MessageScroller.ScrollToEnd();
    }

    /// <summary>The thread is drawn whole — every message has its container — so the hit's is there to bring into view.</summary>
    private void BringSearchHitIntoView()
    {
        var index = _model?.ScrollToTimelineIndex ?? -1;
        if (index >= 0) MessageList.ContainerFromIndex(index)?.BringIntoView();
    }

    /// <summary>
    /// Opens or closes the preview column. A closed column must reach 0 and an open one resist being dragged to nothing, so its minimum
    /// goes with it; the width a drag left it at is kept for the next time it opens.
    /// </summary>
    private void ShowPreviewColumn()
    {
        var splitter = Layout.ColumnDefinitions[1];
        var preview  = Layout.ColumnDefinitions[2];

        if (_model?.IsPreviewOpen == true)
        {
            splitter.Width   = new GridLength(SplitterWidth);
            preview.MinWidth = PreviewMinWidth;
            preview.Width    = _lastPreviewWidth;
        }
        else
        {
            if (preview.Width.Value > 0) _lastPreviewWidth = preview.Width;
            splitter.Width   = new GridLength(0);
            preview.MinWidth = 0;
            preview.Width    = new GridLength(0);
        }
    }

    /// <summary>What moves — the pulse of a chip pinned twice, the arrow turning, the typing dots — moves only while Windows lets it.</summary>
    private void ShowMotion(object? sender, EventArgs e) => Classes.Set("motion", MotionPolicy.Enabled);

    /// <summary>The page closed: the view lets go of the view-model's events and the motion setting's.</summary>
    public void Dispose()
    {
        MotionPolicy.Changed -= ShowMotion;
        ContextBanner.ContextRequested -= OnBannerContextRequested;
        MessageScroller.LayoutUpdated -= ScrollToEndNow;
        if (_model is null) return;

        _model.PropertyChanged            -= OnModelChanged;
        _model.Timeline.CollectionChanged -= OnTimelineChanged;
        _model = null;
    }
}
