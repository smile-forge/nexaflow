namespace Nexaflow.Features.Common.Help;

/// <summary>
/// One help page. <see cref="Topic"/> is the page kind it explains — its file name: <c>help/Text.md</c> is the Text
/// viewer's — <see cref="Title"/> its first heading, and <see cref="LogicalName"/> where it sits in the language pack
/// (<c>Nexaflow.Features.Text/help/Text.md</c>).
/// </summary>
public sealed record HelpTopic(string Topic, string Title, string LogicalName)
{
    /// <summary>The pack folder the page's own pictures resolve against.</summary>
    public string Folder => LogicalName[..LogicalName.LastIndexOf('/')];
}

/// <summary>A help page ready to show. <see cref="MissingTopic"/> is the page kind that was asked for when it has no
/// help of its own, and the index is shown in its place.</summary>
public sealed record HelpDocument(HelpTopic Topic, string Markdown, string? MissingTopic = null);

/// <summary>One help page's share of a search: how often it matched, and the first line it matched on.</summary>
public sealed record HelpSearchResult(HelpTopic Topic, int MatchCount, string Preview);

/// <summary>One match: the page, which match it is on that page (0-based, in reading order — the ordinal the page's
/// own highlight steps through), and the line it sits on.</summary>
public sealed record HelpHit(HelpTopic Topic, int Ordinal, string Preview)
{
    /// <summary>The hit as a search names it, <c>&lt;topic&gt;#&lt;ordinal&gt;</c>: which help page, and which match on it in
    /// reading order.</summary>
    public string Id => $"{Topic.Topic}#{Ordinal}";

    /// <summary>The help page and the match on it that <paramref name="id"/> names, or null for an id that names no hit.</summary>
    public static (string Topic, int Ordinal)? ParseId(string id)
    {
        var hash = id.LastIndexOf('#');
        return hash > 0 && int.TryParse(id[(hash + 1)..], out var ordinal) ? (id[..hash], ordinal) : null;
    }
}
