namespace Nexaflow.Features.Common;

/// <summary>
/// A page whose files the assistant may work on through their own pages: a folder tab, whose files each open in the viewer a
/// double-click opens. Declaring it is the whole opt-in: the assistant then offers, for a file the page shows, the tools that
/// file's own page offers, run on a page made for it without a tab.
/// </summary>
public interface IFilePageSource
{
    /// <summary>
    /// The page <paramref name="file"/> is shown in (a name as this page lists it, or a full path) and the file's full path;
    /// or why there is none: outside what this page shows, not there, or shown by no viewer. Answers only for a file within
    /// this page's <see cref="IPageViewModel.GetContextGrant"/>, never above it.
    /// </summary>
    Task<FilePageAnswer> PageForFileAsync(string file, CancellationToken ct);

    /// <summary>Whether files can be worked on through their pages here now: false where the page shows no folder, This PC or
    /// nothing yet.</summary>
    bool OffersFilePages { get; }
}

/// <summary>What <see cref="IFilePageSource.PageForFileAsync"/> answers: the file's full path and its page, or why there is none.</summary>
public sealed record FilePageAnswer(string? Path, PageOpening? Page, string? Refusal)
{
    public static FilePageAnswer Found(string path, PageOpening page) => new(path, page, null);

    public static FilePageAnswer Refused(string why) => new(null, null, why);
}
