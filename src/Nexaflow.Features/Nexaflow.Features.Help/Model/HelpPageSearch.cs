using Nexaflow.Features.Common.Help;
using Nexaflow.Features.Common.Search;

namespace Nexaflow.Features.Help;

/// <summary>
/// The help pages beside the one shown, searched: the other pages a search matches, listed under the box, and the hits the assistant's
/// search_page lists — the page shown first. The page shown is marked where it is drawn, since what it shows is the surface's to find in,
/// so this reads only the pages' own index (<see cref="IHelpPages"/>).
/// </summary>
/// <param name="pages">The help pages, and the index of their text.</param>
internal sealed class HelpPageSearch(IHelpPages pages)
{
    /// <summary>Hits listed for one search_page: enough for the assistant to pick from, few enough not to crowd its turn.</summary>
    private const int HitCap = 200;

    /// <summary>Every help page but <paramref name="shownTopic"/> that <paramref name="matcher"/> matches, most matches first. Read off the
    /// caller's thread: the first search indexes every page.</summary>
    public async Task<IReadOnlyList<HelpSearchResult>> OtherPagesAsync(TextSearchMatcher matcher, string shownTopic)
    {
        await pages.EnsureIndexedAsync();
        return await Task.Run(() => pages.Search(matcher, shownTopic));
    }

    /// <summary>What <paramref name="matcher"/> finds across the help, the page <paramref name="shownTopic"/> first, each hit named so it can
    /// be shown again (<see cref="HelpHit.ParseId"/>).</summary>
    public async Task<SearchOutcome> HitsAsync(TextSearchMatcher matcher, string shownTopic, CancellationToken ct)
    {
        await pages.EnsureIndexedAsync();
        ct.ThrowIfCancellationRequested();

        var hits = pages.Hits(matcher, shownTopic, HitCap, out var total);
        return total == 0
            ? SearchOutcome.None()
            : SearchOutcome.Found(hits.Select(hit => new SearchHit(hit.Id, hit.Topic.Title, hit.Preview)).ToList(), total);
    }
}
