using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common.Search;
using Nexaflow.Search;
using Nexaflow.Localization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Nexaflow.Features.Email.ViewModels;

/// <summary>
/// The email viewer as a searchable page. It searches what the message is currently showing: the body pane
/// on screen, the raw headers only while that list is open, and every attachment — by name, by the text
/// inside it, and into any message it carries. Each hit says where it came from, and displaying one lights
/// up that place: the matched body text, the matching header row, or the attachment tile. Switching the body
/// to another view carries a displayed search over to it.
/// </summary>
internal sealed partial class EmailViewModel : ISearchable
{
    /// <summary>Hits handed to the agent in one call — enough to reason over without flooding its context.</summary>
    private const int SearchHitCap = 200;

    /// <summary>Header values and attachment text are unbounded (a Received chain, a whole document); cap
    /// the preview shown for a hit.</summary>
    private const int PreviewCap = 200;

    /// <summary>How deep to follow forwarded-message attachments. Bounds the recursion for a pathological
    /// message-in-message-in-… without needing a cycle check.</summary>
    private const int MaxNesting = 8;

    [ObservableProperty] private bool   _isSearchActive;
    [ObservableProperty] private int    _searchMatchCount;
    [ObservableProperty] private string _currentSearchTerm = string.Empty;

    public bool HasSearchMatches => SearchMatchCount > 0;

    partial void OnSearchMatchCountChanged(int value) => OnPropertyChanged(nameof(HasSearchMatches));

    // ── View collaboration ────────────────────────────────────────────────────
    // Each body view is drawn on a text surface of its own, which marks what it finds in what it shows and steps through it. Set by
    // EmailView; absent in a headless test, where the body's matches are still counted and listed.

    /// <summary>Runs the matcher against the surface drawing <see cref="EmailBodyView"/>, marking what it finds there, and returns it.</summary>
    internal System.Func<EmailBodyView, TextSearchMatcher, IReadOnlyList<RenderedMatch>>? FindInBody { get; set; }

    /// <summary>Steps the given body view's surface through what it found, by so many places.</summary>
    internal System.Action<EmailBodyView, int>? StepFoundInBody { get; set; }

    /// <summary>Takes the given body view's marks away.</summary>
    internal System.Action<EmailBodyView>? ClearFoundInBody { get; set; }

    /// <summary>The body view a displayed search marked, while one does.</summary>
    private EmailBodyView? _searchedBody;

    /// <summary>The search on display, carried over to the body view the reader switches to.</summary>
    private (TextSearchMatcher Matcher, SearchRequest Request)? _shown;

    // ── ISearchable ───────────────────────────────────────────────────────────

    public string SearchTargetDescription =>
        string.IsNullOrEmpty(Subject)
            ? $"the open email message '{Path.GetFileName(_path)}' — its body, its headers, and its attachments"
            : $"the open email '{Subject}' — its body, its headers, and its attachments";

    /// <summary>Same curve as the other document viewers: a term or two is almost certainly a search.</summary>
    public float ScoreQuery(string input) => SearchScoring.TermCount(input) switch
    {
        1 => 0.9f,
        2 => 0.8f,
        3 => 0.6f,
        4 => 0.2f,
        _ => 0f,
    };

    /// <summary>
    /// The body currently on screen — what a search of "this page" looks in. A rich-text body is searched in the words it
    /// draws, never in the RTF it is drawn from.
    /// </summary>
    private string ShownBody => BodyView switch
    {
        EmailBodyView.PlainText  => PlainText,
        EmailBodyView.HtmlSource => HtmlSource,
        _                        => _message?.RenderedWords ?? string.Empty,
    };

    public async Task<SearchOutcome> SearchAsync(SearchRequest request, bool display, CancellationToken ct)
    {
        if (!TextSearchMatcher.TryCreate(request, out var matcher, out var error))
            return SearchOutcome.Unsupported(error);

        if (!display)
            return CollectHits(matcher, ct);

        return await _shell.RunOnUiAsync(() => Task.FromResult(Show(matcher, request, ct)));
    }

    // ShowResultsAsync is left at the interface default: a message is a fixed envelope and one body, not a
    // list, so there is nothing honest to narrow an arbitrary subset to.

    // ── Agent read (no UI) ──────────────────────────────────────────────────────

    private SearchOutcome CollectHits(TextSearchMatcher matcher, CancellationToken ct)
    {
        var hits  = new List<SearchHit>();
        var total = 0;

        // Headers — only when the raw list is open, mirroring what a "?" search would light up.
        if (HeadersExpanded)
            for (var i = 0; i < AllHeaders.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var h = AllHeaders[i];
                if (!matcher.Matches($"{h.Field}: {h.Value}")) continue;
                total++;
                Add(hits, $"header:{i}", h.Field, h.Value);
            }

        // Body — whatever pane is showing.
        foreach (var line in matcher.ScanLines(ShownBody))
        {
            ct.ThrowIfCancellationRequested();
            total++;
            Add(hits, $"body:{line.Index}", Str.Format("Email.Search.LineFormat", line.Index + 1), line.Text);
        }

        // Attachments — name, text contents, and any message they carry.
        for (var i = 0; i < Attachments.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (!Attachments[i].Source.Mentions(matcher, MaxNesting)) continue;
            total++;
            Add(hits, $"attachment:{i}", Str.Format("Email.Search.AttachmentFormat", Attachments[i].DisplayName),
                $"{Attachments[i].ContentType}, {Attachments[i].SizeText}");
        }

        return total == 0 ? SearchOutcome.None() : SearchOutcome.Found(hits, total);
    }

    private static void Add(List<SearchHit> hits, string id, string label, string preview)
    {
        if (hits.Count >= SearchHitCap) return;
        var text = preview.Trim();
        hits.Add(new SearchHit(id, label, text.Length > PreviewCap ? text[..PreviewCap] + "…" : text));
    }

    // ── Display (on the UI thread) ──────────────────────────────────────────────

    private SearchOutcome Show(TextSearchMatcher matcher, SearchRequest request, CancellationToken ct)
    {
        ClearHighlights();
        _shown            = (matcher, request);
        CurrentSearchTerm = SearchSyntax.Format(request);
        IsSearchActive    = true;   // true at zero too: "no matches for X" is a result worth showing

        var hits  = new List<SearchHit>();
        var total = 0;

        if (HeadersExpanded)
            for (var i = 0; i < AllHeaders.Count; i++)
            {
                var h = AllHeaders[i];
                if (!matcher.Matches($"{h.Field}: {h.Value}")) continue;
                h.Highlighted = true;
                total++;
                Add(hits, $"header:{i}", h.Field, h.Value);
            }

        for (var i = 0; i < Attachments.Count; i++)
        {
            if (!Attachments[i].Source.Mentions(matcher, MaxNesting)) continue;
            Attachments[i].Highlighted = true;
            total++;
            Add(hits, $"attachment:{i}", Str.Format("Email.Search.AttachmentFormat", Attachments[i].DisplayName),
                $"{Attachments[i].ContentType}, {Attachments[i].SizeText}");
        }

        total += ShowInBody(matcher, ct, hits);

        SearchMatchCount = total;
        return total == 0 ? SearchOutcome.None() : SearchOutcome.Found(hits, total);
    }

    /// <summary>
    /// Marks the body matches in the pane on screen, returning how many there were. The rendered pane's are listed as the surface finds
    /// them in what it draws; a text pane's by the lines they are on, as the agent reads them — the surface marks the same occurrences.
    /// </summary>
    private int ShowInBody(TextSearchMatcher matcher, CancellationToken ct, List<SearchHit> hits)
    {
        _searchedBody = BodyView;
        var marked = FindInBody?.Invoke(BodyView, matcher);

        if (BodyView == EmailBodyView.Rendered)
        {
            var matches = marked ?? [];
            foreach (var m in matches.Take(SearchHitCap))
                Add(hits, $"body:{m.Ordinal}", Str.Format("Email.Search.BodyMatchFormat", m.Ordinal + 1), m.Preview);
            return matches.Count;
        }

        var found = 0;
        foreach (var line in matcher.ScanLines(ShownBody))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var _ in matcher.Occurrences(line.Text))
            {
                found++;
                Add(hits, $"body:{found}", Str.Format("Email.Search.LineFormat", line.Index + 1), line.Text);
            }
        }
        return found;
    }

    /// <summary>Shows <paramref name="view"/>, and a search on display there too, so what the chip counts is what the reader sees.</summary>
    private void ShowBody(EmailBodyView view)
    {
        if (BodyView == view) return;

        BodyView = view;
        if (_shown is { } shown) Show(shown.Matcher, shown.Request, CancellationToken.None);
    }

    // ── Navigation / dismissal (the toolbar chip) ─────────────────────────────

    [RelayCommand]
    private void FindNextMatch() => StepThroughBody(+1);

    [RelayCommand]
    private void FindPreviousMatch() => StepThroughBody(-1);

    // Stepping walks the body occurrences — the positional matches. Header and attachment hits are shown as
    // steady highlights on their row/tile, not points to scroll between.
    private void StepThroughBody(int delta)
    {
        if (_searchedBody is { } searched) StepFoundInBody?.Invoke(searched, delta);
    }

    [RelayCommand]
    private void ClearSearch()
    {
        ClearHighlights();
        _shown            = null;
        SearchMatchCount  = 0;
        CurrentSearchTerm = string.Empty;
        IsSearchActive    = false;
    }

    private void ClearHighlights()
    {
        if (_searchedBody is { } searched) ClearFoundInBody?.Invoke(searched);
        _searchedBody = null;
        foreach (var h in AllHeaders)  h.Highlighted = false;
        foreach (var a in Attachments) a.Highlighted = false;
    }
}
