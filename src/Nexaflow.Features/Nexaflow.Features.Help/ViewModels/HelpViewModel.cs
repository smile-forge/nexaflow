using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Help;
using Nexaflow.Features.Common.Search;
using Nexaflow.Localization;
using Nexaflow.Markdown.Engine;
using Nexaflow.Search;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Features.Help;

/// <summary>
/// The help pane: one help page, rendered read-only, and a search that looks through it first and then through every
/// other help page. Opened beside a page by the shell's Help button, which keeps it
/// on whatever page the reader is using until they move within help themselves (<see cref="IsPinned"/>).
/// <para>
/// What it stands over is its model: where the pane is (<see cref="HelpPlace"/>) and the other pages a search reaches
/// (<see cref="HelpPageSearch"/>). What it holds itself is what the view shows — the page's text and title, the search as typed and
/// what it found — and the hooks the view hands it to the surface that marks matches on the page shown.
/// </para>
/// <para>
/// A searchable page, so <c>?term</c> in the AI bar searches help while it is focused; and its context is the help
/// text itself, so asked "how do I…" the assistant answers from the page in front of the reader.
/// </para>
/// </summary>
internal sealed partial class HelpViewModel : ObservableObject, IPageViewModel, ISearchable, IHelpPageModel, IDisposable
{
    /// <summary>How long typing has to pause before the search runs, so a word is searched once rather than letter by letter.</summary>
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(250);

    private readonly IHelpPages _pages;
    private readonly IShellServices _shell;
    private readonly Page _page;
    private readonly HelpPlace _place;
    private readonly HelpPageSearch _otherPages;
    private readonly IUiTimer _typing;
    private TextSearchMatcher? _matcher;
    private string? _searchedFor;          // the text the live search ran for
    private string? _lastAgentQuery;       // what search_page last looked for, for show_search_results
    private int _pendingStep;              // a match to step to once the page just shown has laid out
    private bool _settingText;

    public HelpViewModel(IHelpPages pages, HelpPictures pictures, IShellServices shell, Page page)
    {
        _pages      = pages;
        _shell      = shell;
        _page       = page;
        _place      = new HelpPlace(pages);
        _otherPages = new HelpPageSearch(pages);
        _typing     = shell.CreateUiDelay(TypingPause, () => RunSearch(SearchText));
        ShownPictures = pictures.Of(() => _place.Shown);

        var pageParams = page.PageParams ?? [];
        Show(pageParams.GetValueOrDefault("topic"), fromUser: false);
        if (pageParams.GetValueOrDefault("query") is { Length: > 0 } query) SetQuery(query);
    }

    // ── What the view shows ───────────────────────────────────────────────

    [ObservableProperty] private string _markdown = "";
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string? _searchError;
    [ObservableProperty] private bool _hasOtherResults;

    // The search chip binds these by convention (SearchStatusChip).
    [ObservableProperty] private bool _isSearchActive;
    [ObservableProperty] private int _searchMatchCount;
    [ObservableProperty] private string _currentSearchTerm = "";

    public bool HasSearchMatches => SearchMatchCount > 0;
    public bool HasSearchText => SearchText.Length > 0;

    /// <summary>The other help pages the live search matched, most matches first.</summary>
    public ObservableCollection<OtherHelpPage> OtherResults { get; } = [];

    /// <summary>The listing of the other pages the live search reached, which runs off the UI thread: complete once
    /// <see cref="OtherResults"/> holds them, or once a newer search has taken over.</summary>
    public Task OtherResultsListed { get; private set; } = Task.CompletedTask;

    /// <summary>How large the page's text is drawn: the shell's text size, zoomed for this tab (Ctrl+wheel, Ctrl+plus, Ctrl+minus).</summary>
    public TextZoom Zoom { get; } = new();

    /// <summary>The help page shown: the page kind it explains, or <see cref="IHelpPages.IndexTopic"/>.</summary>
    public string Topic => _place.Topic;

    /// <summary>What the pane was last pointed at — a page kind, possibly one with no help (the index shows then).</summary>
    public string? RequestedTopic => _place.RequestedTopic;

    /// <summary>True once the reader has moved within help themselves — a link, a result, the index. The pane then stays
    /// where they took it rather than following the page they are using; the Help button unpins it.</summary>
    public bool IsPinned => _place.IsPinned;

    /// <summary>The help page shown, which the pictures it links to are read beside.</summary>
    public HelpTopic Shown => _place.Shown;

    /// <summary>The pictures of the help page shown, as its document asks for them — read once for every window.</summary>
    public IContentPictures ShownPictures { get; }

    partial void OnSearchMatchCountChanged(int value) => OnPropertyChanged(nameof(HasSearchMatches));

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchText));
        if (_settingText) return;

        // Emptied: nothing is left to wait for, so the marks and the list go at once. Typed in: searched once typing pauses.
        if (value.Length == 0)
        {
            _typing.Stop();
            RunSearch(value);
            return;
        }
        _typing.Restart();
    }

    // ── View collaboration ────────────────────────────────────────────────
    // The page's surface finds, marks and steps the matches, so these are the view's; set by HelpView. Absent in a headless test,
    // where only the agent path and the other-pages list are exercised.

    public Func<TextSearchMatcher, IReadOnlyList<RenderedMatch>>? FindInRendered { get; set; }
    public Action<int>? StepRendered { get; set; }
    public Action? ClearRendered { get; set; }

    /// <summary>Raised when a new page is shown, so the view can re-apply the live search once it has laid out.</summary>
    public event Action? DocumentShown;

    /// <summary>A heading on the page shown to scroll to, now.</summary>
    public event Action<string>? AnchorRequested;

    // ── Navigation ────────────────────────────────────────────────────────

    public void Reinitialize(Dictionary<string, string> pageParams)
        => Navigate(pageParams.GetValueOrDefault("topic"), pageParams.GetValueOrDefault("query"), fromUser: false);

    /// <summary>Shows the help for <paramref name="topic"/> (a page kind; null for the index), then searches it for
    /// <paramref name="query"/> if one is given. <paramref name="fromUser"/> marks a move the reader made inside help,
    /// which pins the pane; a re-point from the shell unpins it.</summary>
    public void Navigate(string? topic, string? query, bool fromUser) => Navigate(topic, query, fromUser, heading: null);

    private void Navigate(string? topic, string? query, bool fromUser, string? heading)
    {
        // The shell re-sends a tab's own params when its tab is clicked again: nothing has changed.
        if (!fromUser && query is null && _place.IsPointedAt(topic)) return;

        Show(topic, fromUser, heading);
        if (query is { Length: > 0 }) SetQuery(query);
        else if (_matcher is not null) OtherResultsListed = RefreshOtherResultsAsync(_matcher);   // same search, a different page to leave out
        DocumentShown?.Invoke();
    }

    private void Show(string? topic, bool fromUser, string? heading = null)
    {
        _place.Show(topic, fromUser, heading);
        Title    = _place.Shown.Title;
        Markdown = _place.Document.Markdown;
        OnPropertyChanged(nameof(Topic));

        _page.Title      = Str.Format("Help.Tab.TitleFormat", Title);
        _page.PageParams = _place.PageParams;
        _page.Breadcrumbs.Clear();
        _page.Breadcrumbs.Add(new BreadcrumbSegment { Label = _pages.Title, Navigate = () => Navigate(null, null, fromUser: true) });
        if (!_place.IsIndex)
            _page.Breadcrumbs.Add(new BreadcrumbSegment { Label = Title });
    }

    /// <summary>A link clicked in the page that the document didn't resolve itself (an in-page <c>#anchor</c> it does):
    /// another help page opens here — at a heading, for <c>help:Text#searching</c>; anything else goes to the browser.</summary>
    public bool FollowLink(string url)
    {
        if (_place.Resolve(url) is not { } link) return false;

        if (link.OnThisPage) AnchorRequested?.Invoke(link.Heading!);   // already on that page: just move to the heading
        else Navigate(link.Topic, null, fromUser: true, link.Heading);
        return true;
    }

    /// <summary>The heading a link asked for on the page just shown — taken, once, by the view when that page has laid
    /// out.</summary>
    public string? TakePendingAnchor() => _place.TakePendingHeading();

    [RelayCommand]
    private void ShowIndex() => Navigate(null, null, fromUser: true);

    [RelayCommand]
    private void OpenResult(OtherHelpPage? result)
    {
        if (result is not null) Navigate(result.Topic.Topic, null, fromUser: true);
    }

    // ── Search ────────────────────────────────────────────────────────────

    [RelayCommand]
    private void FindNextMatch() => StepRendered?.Invoke(+1);

    [RelayCommand]
    private void FindPreviousMatch() => StepRendered?.Invoke(-1);

    [RelayCommand]
    private void ClearSearch()
    {
        _typing.Stop();
        SetTextQuietly("");
        ResetSearch();
    }

    /// <summary>Enter in the search box: search now if the text has changed since the last search, else step to the
    /// next (<paramref name="back"/>: previous) match.</summary>
    public void Step(bool back)
    {
        if (!string.Equals(SearchText, _searchedFor, StringComparison.Ordinal))
        {
            _typing.Stop();
            RunSearch(SearchText);
            return;
        }
        StepRendered?.Invoke(back ? -1 : +1);
    }

    /// <summary>Re-runs the live search on the page just shown, now that it has laid out, and steps to the match a
    /// result asked for.</summary>
    public void ReapplySearch()
    {
        if (_matcher is null) return;
        SearchMatchCount = FindInRendered?.Invoke(_matcher).Count ?? 0;
        if (_pendingStep > 0 && SearchMatchCount > 1)
            StepRendered?.Invoke(Math.Min(_pendingStep, SearchMatchCount - 1));
        _pendingStep = 0;
    }

    private void SetQuery(string query)
    {
        SetTextQuietly(query);
        RunSearch(query);
    }

    private void SetTextQuietly(string text)
    {
        _settingText = true;
        try { SearchText = text; }
        finally { _settingText = false; }
    }

    // This page first — highlighted in place — then every other help page, listed below the box.
    private void RunSearch(string text)
    {
        _searchedFor = text;
        if (string.IsNullOrWhiteSpace(text))
        {
            ResetSearch();
            return;
        }

        if (!HelpQuery.TryRead(text, out var query, out var error))
        {
            ResetSearch();
            SearchError = error;
            return;
        }

        SearchError       = null;
        _matcher          = query.Matcher;
        CurrentSearchTerm = query.Term;
        IsSearchActive    = true;   // true at zero too: "no matches for X" is an answer worth showing
        SearchMatchCount  = FindInRendered?.Invoke(query.Matcher).Count ?? 0;
        OtherResultsListed = RefreshOtherResultsAsync(query.Matcher);
    }

    private async Task RefreshOtherResultsAsync(TextSearchMatcher matcher)
    {
        var results = await _otherPages.OtherPagesAsync(matcher, Topic);
        await _shell.RunOnUiAsync(() =>
        {
            if (!ReferenceEquals(matcher, _matcher)) return;   // a newer search has taken over
            OtherResults.Clear();
            foreach (var result in results) OtherResults.Add(new OtherHelpPage(result));
            HasOtherResults = OtherResults.Count > 0;
        });
    }

    private void ResetSearch()
    {
        _matcher     = null;
        _pendingStep = 0;
        ClearRendered?.Invoke();
        IsSearchActive    = false;
        SearchMatchCount  = 0;
        CurrentSearchTerm = "";
        SearchError       = null;
        OtherResults.Clear();
        HasOtherResults = false;
    }

    // ── ISearchable ───────────────────────────────────────────────────────

    public string SearchTargetDescription => "Nexaflow's help pages: the one shown first, then every other";

    /// <summary>Same curve as the document viewers: a term or two is almost certainly a search.</summary>
    public float ScoreQuery(string input) => SearchScoring.TermCount(input) switch
    {
        1 => 0.9f,
        2 => 0.8f,
        3 => 0.6f,
        4 => 0.2f,
        _ => 0f,
    };

    public async Task<SearchOutcome> SearchAsync(SearchRequest request, bool display, CancellationToken ct)
    {
        if (!HelpQuery.TryRead(request, out var query, out var error))
            return SearchOutcome.Unsupported(error);

        _lastAgentQuery = query.Term;
        if (display)
            await _shell.RunOnUiAsync(() => SetQuery(query.Term));

        return await _otherPages.HitsAsync(query.Matcher, Topic, ct);
    }

    public async Task<bool> ShowResultsAsync(IReadOnlyList<SearchHit> hits, CancellationToken ct)
    {
        if (hits.Count == 0 || HelpHit.ParseId(hits[0].Id) is not { } target) return false;
        await _shell.RunOnUiAsync(() =>
        {
            _pendingStep = target.Ordinal;
            if (string.Equals(target.Topic, Topic, StringComparison.OrdinalIgnoreCase))
            {
                if (_lastAgentQuery is not null && _matcher is null) SetQuery(_lastAgentQuery);
                ReapplySearch();
            }
            else
            {
                Navigate(target.Topic, _lastAgentQuery, fromUser: true);
            }
        });
        return true;
    }

    // ── IPageViewModel ────────────────────────────────────────────────────

    public string GetContext() => _place.AssistantContext();

    public string? GetAiSystemPromptGuidance() =>
        "This pane is Nexaflow's built-in help, open beside the page it explains. Answer questions about what that page " +
        "can do, and how, from the help text in your context; search the other help pages (search_page) when this one " +
        "does not cover it. Quote the steps the help gives rather than inventing controls.";

    /// <summary>The page closed: the search waiting on a pause in typing never runs.</summary>
    public void Dispose() => _typing.Dispose();
}
