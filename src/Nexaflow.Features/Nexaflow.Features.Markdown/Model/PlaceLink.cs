using Nexaflow.IO.Documents;

namespace Nexaflow.Features.Markdown.Model;

/// <summary>
/// A link into a Markdown document at a place: the file, and a saved reference after its <c>#</c> (<c>heading:cats</c>) — how a summary's
/// headings lead back to their sections. The reference is Markdown's own, so a page that shows Markdown follows it rather than handing it to
/// a shell that cannot read it.
/// </summary>
/// <param name="Path">The Markdown document the link leads into.</param>
/// <param name="Place">Where in it, as a saved reference.</param>
public sealed record PlaceLink(string Path, string Place)
{
    /// <summary>The link <paramref name="url"/> is, where it is an absolute file link to a Markdown document with a place after its <c>#</c>; null otherwise.</summary>
    public static PlaceLink? Read(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile && uri.Fragment.Length > 1 && MarkdownDocuments.Names(uri.LocalPath)
            ? new PlaceLink(uri.LocalPath, Uri.UnescapeDataString(uri.Fragment[1..]))
            : null;
}
