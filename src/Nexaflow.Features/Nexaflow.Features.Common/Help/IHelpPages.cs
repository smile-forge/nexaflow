using Nexaflow.Features.Common.Search;

namespace Nexaflow.Features.Common.Help;

/// <summary>
/// The help pages the app ships, as the session reads them out of the language packs: one <c>help/&lt;PageKind&gt;.md</c> per page kind,
/// shipped by the project that owns the page, and the shell's index — shown for a page kind with no help of its own, followed by the
/// list of every help page. A page the active language lacks comes from English, and the lot is read again when the language changes.
/// <para>
/// The session holds them; a feature is handed them by the feature injection — the Help page to show them, the assistant's help tools
/// to read them.
/// </para>
/// </summary>
public interface IHelpPages
{
    /// <summary>The topic of the index: the shell's own page, then the list of every help page.</summary>
    const string IndexTopic = "index";

    /// <summary>What help is called, in the user's language.</summary>
    string Title { get; }

    /// <summary>Every help page but the index, by title.</summary>
    IReadOnlyList<HelpTopic> Topics { get; }

    /// <summary>The help page for <paramref name="topic"/> (a page kind), if there is one.</summary>
    HelpTopic? Find(string? topic);

    /// <summary>
    /// The help for <paramref name="topic"/> (a page kind) as it is shown, with its Topics menu — or, when it has none, the index saying
    /// so. Null, blank or <see cref="IndexTopic"/> asks for the index outright.
    /// </summary>
    HelpDocument Load(string? topic);

    /// <summary>A page as written — without the Topics menu it is shown with.</summary>
    string? Source(HelpTopic topic);

    /// <summary>What the assistant reads of <paramref name="doc"/>: which page it is, and its text as a reader sees it.</summary>
    string AssistantContext(HelpDocument doc);

    /// <summary>Starts, or joins, reading every page for the search; <see cref="Search"/> and <see cref="Hits"/> wait for it.</summary>
    Task EnsureIndexedAsync();

    /// <summary>Every page but <paramref name="excludeTopic"/> that matches, most matches first.</summary>
    IReadOnlyList<HelpSearchResult> Search(TextSearchMatcher matcher, string? excludeTopic);

    /// <summary>
    /// Individual matches — <paramref name="currentTopic"/>'s first, then every other page's, most-matched page first — at most
    /// <paramref name="cap"/> of them; <paramref name="total"/> counts every one.
    /// </summary>
    IReadOnlyList<HelpHit> Hits(TextSearchMatcher matcher, string? currentTopic, int cap, out int total);

    /// <summary>The help page a link inside help points at — <c>help:Text</c>, or a page by its file name — or null for anything else.</summary>
    string? TopicFromLink(string? url);

    /// <summary>The heading a help link points at — <c>searching</c> in <c>help:Help#searching</c> — or null.</summary>
    string? AnchorFromLink(string? url);

    /// <summary>The name in the language pack of a picture <paramref name="page"/> shows as <paramref name="src"/>, or null for one it cannot hold.</summary>
    string? PictureName(HelpTopic page, string src);

    /// <summary>The bytes of the picture named <paramref name="name"/> (<see cref="PictureName"/>), or null when no pack holds it.</summary>
    byte[]? ReadPicture(string name);

    /// <summary>Raised when the pages are to be read again — the language changed — so whatever was kept of them is let go.</summary>
    event Action? Changed;
}
