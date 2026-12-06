using Nexaflow.Features.Common.Search;
using Nexaflow.Markdown.Editing;
using Nexaflow.Search;

namespace Nexaflow.Features.Text.Model;

/// <summary>
/// What the find bar's text and its three toggles ask the shared search for (<see cref="SearchRequest"/>), and what that request finds on a
/// line of the file (<see cref="LineQuery"/>) — so the bar, the shell's <c>?</c> search and the assistant all run one query, whole words,
/// wildcards and quoting read exactly as on every other searchable page.
/// </summary>
public static class FindRequests
{
    /// <summary>
    /// The whole text as one literal term: whole-word (a phrase stays a phrase), <paramref name="matchCase"/> applied, and <c>*</c>/<c>?</c>
    /// taken as written. <see cref="SearchTerm.Exact"/> is what suppresses the wildcards; the display keeps the term as it was typed.
    /// </summary>
    public static SearchRequest Literal(string text, bool matchCase) =>
        new(text, MatchCase: matchCase)
        {
            Terms = [new SearchTerm(SearchTermKind.Text, [text], matchCase, Exact: true, Display: text)],
        };

    /// <summary>
    /// The request the find box stands for: a regular expression where <paramref name="regex"/> says, the shared syntax where
    /// <paramref name="wildcards"/> does (so <c>needle*</c> and <c>"a phrase"</c> work), and otherwise the text as one literal.
    /// </summary>
    public static SearchRequest Of(string text, bool matchCase, bool wildcards, bool regex)
    {
        if (regex) return new SearchRequest(text, IsRegex: true, MatchCase: matchCase);
        if (!wildcards) return Literal(text, matchCase);

        var parsed = SearchSyntax.ParseRequest(text);
        return matchCase
            ? parsed with { MatchCase = true, Terms = parsed.Terms.Select(t => t with { MatchCase = true }).ToList() }
            : parsed;
    }

    /// <summary>
    /// What the page finds for a request: each of its words on its own — a line is found wherever any of them is written, and every one of them
    /// is marked wherever it stands. <c>dog 120000</c> finds every "dog" and every "120000", not the lines holding both with only those marked;
    /// a phrase meant as one is typed with the wildcards option off, or quoted.
    /// </summary>
    public static LineQuery Query(SearchRequest request) => new(request.Occurrences);
}
