using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

using Nexaflow.Features.Common.Search;
using Nexaflow.IO.Documents;
using Nexaflow.Localization;
using Nexaflow.Markdown.Engine.Stages;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Locate;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Help.Views;

/// <summary>
/// Draws a <see cref="HelpViewModel"/>: the Help page. What it holds here is what only the surface can do — find, mark and step the matches
/// on the page shown, scroll to a heading once the page is laid out, follow a link — handed to the view-model through its hooks; the
/// <c>locate:</c> links, which point at controls on screen rather than going anywhere; and the keys a search box is expected to have.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes, when it lets go of the view-model.
/// </para>
/// </summary>
[ViewFor(typeof(HelpViewModel))]
public partial class HelpView : UserControl, IDisposable
{
    /// <summary>How long the "not on screen" note stays.</summary>
    private static readonly TimeSpan HintShown = TimeSpan.FromSeconds(4);

    private readonly HelpViewModel? _model;
    private IDisposable? _hintTimer;

    public HelpView() => InitializeComponent();

    internal HelpView(HelpViewModel model) : this()
    {
        _model = model;

        // Copying this page's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));

        // A locate: link carries a pin and says what it does before it is followed. The document reads this as it lays out, so it goes in
        // before the first page arrives through the DataContext below.
        Doc.LinkDecorator = (url, _) => LocateLink.TryParse(url, out IReadOnlyList<string> _)
            ? new LinkLook(Before: LocateLink.PinGlyph, Says: Str.Get("Help.Locate.Tooltip")) { MarkFont = LocateLink.IconFont.Name }
            : null;
        Doc.LinkNavigate += (_, e) => e.Handled = Locate(e.Url) || model.FollowLink(e.Url);

        // Search: the surface marks the matches on the page shown, the view-model decides what is searched.
        model.FindInRendered = matcher =>
        {
            Doc.Find(matcher.Occurrences);
            return RenderedMatch.All(Doc.Found.Count, Doc.Preview);
        };
        model.StepRendered  = Doc.Step;
        model.ClearRendered = Doc.Stop;
        model.DocumentShown   += OnDocumentShown;
        model.AnchorRequested += OnAnchorRequested;

        // Ahead of the box's own keys: Enter and Esc are the search's, and Down goes on to the results.
        SearchBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);

        // A result opens on a click, or on Enter once the arrow keys have reached it; walking the list opens nothing.
        OtherResults.Tapped += (_, e) =>
        {
            if (e.Source is StyledElement { DataContext: OtherHelpPage result }) Open(result);
        };
        // Ahead of the rows, which take Enter for their own selecting.
        OtherResults.AddHandler(KeyDownEvent, OnResultsKeyDown, RoutingStrategies.Tunnel);

        // Ctrl+wheel zooms the page's text, ahead of the surface's own scrolling; a plain wheel still scrolls.
        AddHandler(PointerWheelChangedEvent, (_, e) => e.Handled = model.Zoom.TryWheel(e), RoutingStrategies.Tunnel);

        // Ctrl+F anywhere in the pane goes to the search box, what is in it picked out to be typed over.
        AddHandler(KeyDownEvent, OnPaneKeyDown, RoutingStrategies.Tunnel);

        DataContext = model;
    }

    /// <summary>
    /// A newly shown page lays out after the call that showed it returns. Once it has, the live search is marked on it again and a heading a
    /// link asked for is scrolled to — after the search, which moves to its own first match.
    /// </summary>
    private void OnDocumentShown() => Dispatcher.UIThread.Post(() =>
    {
        if (_model is null) return;

        _model.ReapplySearch();
        if (_model.TakePendingAnchor() is { } heading) Doc.ScrollToAnchor(heading);
    }, DispatcherPriority.Loaded);

    private void OnAnchorRequested(string heading) => Doc.ScrollToAnchor(heading);

    /// <summary>
    /// A <c>locate:</c> link points at the screen rather than going anywhere: lasso what it names, in this pane's window, preferring the page
    /// beside it to help's own controls. When none of it is on screen — its page isn't open — say so, since a link that does nothing at all
    /// reads as broken.
    /// </summary>
    private bool Locate(string url)
    {
        if (!LocateLink.TryParse(url, out var ids)) return false;
        if (TopLevel.GetTopLevel(this) is not { } window) return true;

        LocateTour.Start(window, ids, new LocateOptions { SearchLast = this })
                  .Completion.ContinueWith(tour =>
                  {
                      if (tour.Result is { Shown: 0, Cancelled: false }) ShowHint();
                  }, TaskScheduler.FromCurrentSynchronizationContext());
        return true;
    }

    private void ShowHint()
    {
        LocateHint.Classes.Set("shown", true);
        _hintTimer?.Dispose();
        _hintTimer = DispatcherTimer.RunOnce(() => LocateHint.Classes.Set("shown", false), HintShown);
    }

    /// <summary>The keys a search box is expected to have: Enter for the next match (Shift+Enter the previous), Esc to clear, Down to the
    /// other pages it found.</summary>
    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (_model is null) return;

        switch (e.Key)
        {
            case Key.Enter:
                _model.Step(back: (e.KeyModifiers & KeyModifiers.Shift) != 0);
                e.Handled = true;
                break;
            case Key.Escape when _model.HasSearchText:
                _model.ClearSearchCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Down when _model.HasOtherResults:
                OtherResults.SelectedIndex = 0;
                (OtherResults.ContainerFromIndex(0) as InputElement)?.Focus(NavigationMethod.Directional);
                e.Handled = true;
                break;
        }
    }

    /// <summary>Enter opens the result the arrow keys reached; Esc goes back to the box, the search as it was.</summary>
    private void OnResultsKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter when OtherResults.SelectedItem is OtherHelpPage result:
                Open(result);
                e.Handled = true;
                break;
            case Key.Escape:
                SearchBox.Focus();
                e.Handled = true;
                break;
        }
    }

    private void OnPaneKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.F || e.KeyModifiers != KeyModifiers.Control) return;

        SearchBox.Focus();
        SearchBox.SelectAll();
        e.Handled = true;
    }

    private void Open(OtherHelpPage result)
    {
        OtherResults.SelectedItem = null;
        _model?.OpenResultCommand.Execute(result);
    }

    /// <summary>The page closed: the view-model lets go of this view — its events, the hooks it was handed into the surface — and of its
    /// own search.</summary>
    public void Dispose()
    {
        _hintTimer?.Dispose();
        if (_model is not { } model) return;

        model.DocumentShown   -= OnDocumentShown;
        model.AnchorRequested -= OnAnchorRequested;
        model.FindInRendered = null;
        model.StepRendered   = null;
        model.ClearRendered  = null;
        model.Dispose();
        GC.SuppressFinalize(this);
    }
}
