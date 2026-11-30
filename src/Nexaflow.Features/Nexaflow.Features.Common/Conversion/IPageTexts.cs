namespace Nexaflow.Features.Common.Conversion;

/// <summary>Pages read: the one Markdown document they make, and each page's own text, its figures left out.</summary>
public sealed record PagesRead(string Markdown, IReadOnlyList<string> Pages);

/// <summary>
/// The text of pictured pages, for a page's assistant to be handed — read now, or found read before: what a conversion reads is
/// kept, and found again here. Served by the feature that reads pages.
/// </summary>
[ServedByAFeature]
public interface IPageTexts
{
    /// <summary><paramref name="pages"/> read — found read before, or read now.</summary>
    /// <exception cref="InvalidOperationException">They cannot be read now, saying why: page reading is not here or cannot run
    /// on this machine, the pages are being converted, or a page could not be read.</exception>
    Task<PagesRead> ReadAsync(PagePictures pages, CancellationToken ct);

    /// <summary>Each page's text from a reading of <paramref name="pages"/> kept before — by a conversion, say — or null where none is.</summary>
    IReadOnlyList<string>? Kept(PagePictures pages);
}
