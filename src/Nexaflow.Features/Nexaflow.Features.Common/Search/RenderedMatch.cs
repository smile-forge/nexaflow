namespace Nexaflow.Features.Common.Search;

/// <summary>
/// One place a page's search found in what it draws — its ordinal among them, which is the id a searchable page hands back and forth,
/// and the line it is on, tidied, as a preview. A page's own: the text control finds places and reads them back, and a page that asks it
/// to find what its search means lists them as these.
/// </summary>
public readonly record struct RenderedMatch(int Ordinal, string Preview)
{
    /// <summary>The <paramref name="count"/> places found, in the order a reader comes to them, each read back by <paramref name="preview"/>.</summary>
    public static IReadOnlyList<RenderedMatch> All(int count, Func<int, string> preview) =>
        [.. Enumerable.Range(0, count).Select(at => new RenderedMatch(at, preview(at)))];
}
