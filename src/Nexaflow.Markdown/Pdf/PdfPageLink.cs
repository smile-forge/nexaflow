using System.Globalization;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// A place in the same document a link goes to, written as a link target: <c>#page=N</c>, the fragment PDF readers already open,
/// with <c>&amp;top=y</c> where the link names a height on the page.
/// </summary>
/// <param name="Page">The page, counted from one.</param>
/// <param name="Top">How high on it, in its own space (PDF's, y up); null for wherever the page is.</param>
public readonly record struct PdfPageLink(int Page, double? Top)
{
    private const string Prefix = "#page=";
    private const string TopKey = "top=";

    /// <summary>The link written as a target.</summary>
    public string Href =>
        Top is { } top
            ? $"{Prefix}{Page.ToString(CultureInfo.InvariantCulture)}&{TopKey}{top.ToString("R", CultureInfo.InvariantCulture)}"
            : Prefix + Page.ToString(CultureInfo.InvariantCulture);

    /// <summary>The place <paramref name="href"/> names, where it names a page; anything else it says is left to whoever wrote it.</summary>
    public static bool TryRead(string? href, out PdfPageLink link)
    {
        link = default;
        if (href is null || !href.StartsWith(Prefix, StringComparison.Ordinal)) return false;

        var pieces = href[Prefix.Length..].Split('&');
        if (!int.TryParse(pieces[0], NumberStyles.None, CultureInfo.InvariantCulture, out var page) || page < 1) return false;

        double? top = null;
        foreach (var piece in pieces.Skip(1))
            if (piece.StartsWith(TopKey, StringComparison.Ordinal)
                && double.TryParse(piece.AsSpan(TopKey.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out var height))
                top = height;

        link = new PdfPageLink(page, top);
        return true;
    }
}
