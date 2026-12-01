namespace Nexaflow.Features.Common.Conversion;

/// <summary>
/// What a page offers to be converted into something else (<see cref="IContentConversion"/>): where it came from — the file, and
/// the tab showing it, which what it is converted into leads back to — and what it holds open to be read. Each kind of content
/// is a record of its own, and a conversion says which kind it takes.
/// </summary>
public abstract record ConvertibleContent(string Path, string OriginKind, IReadOnlyDictionary<string, string> OriginParams)
{
    /// <summary>
    /// What the content holds open while it is read — a document the tab that offered it may close first — let go by the
    /// conversion once it is done with it; null where it holds nothing.
    /// </summary>
    public IDisposable? Holding { get; init; }
}

/// <summary>
/// Pages of writing as pictures — a PDF's pages, a photographed page — named by <see cref="Key"/>: the same key is the same pages,
/// so what was read of them before is found again. Each page's picture, PNG or JPEG, is made as a file when <see cref="Picture"/>
/// is asked for it, and is the reader's to delete; a page whose picture cannot be made is null, and read as blank.
/// </summary>
public sealed record PagePictures(string Key, string Path, int Pages, Func<int, CancellationToken, Task<string?>> Picture,
                                  string OriginKind, IReadOnlyDictionary<string, string> OriginParams)
    : ConvertibleContent(Path, OriginKind, OriginParams);
