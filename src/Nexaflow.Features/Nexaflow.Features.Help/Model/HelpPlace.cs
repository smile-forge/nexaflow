using Nexaflow.Features.Common.Help;

namespace Nexaflow.Features.Help;

/// <summary>
/// Where the help pane stands: the help page it shows, the page kind it was last pointed at (one with no help of its own shows the
/// index), whether the reader took it there themselves, and the heading a link asked for on the page it has just turned to. The pages are
/// the session's (<see cref="IHelpPages"/>); nothing here is drawn.
/// </summary>
/// <param name="pages">The help pages it reads the page shown from.</param>
internal sealed class HelpPlace(IHelpPages pages)
{
    private HelpDocument? _document;
    private string? _pendingHeading;

    /// <summary>The help page shown, as the pages read it.</summary>
    public HelpDocument Document => _document ?? throw new InvalidOperationException("Help has not been pointed at a page yet.");

    /// <summary>The help page shown: the page kind it explains, or the index.</summary>
    public HelpTopic Shown => Document.Topic;

    /// <summary>The page kind the page shown explains, or <see cref="IHelpPages.IndexTopic"/>.</summary>
    public string Topic => Shown.Topic;

    /// <summary>Whether the page shown is the list of every help page.</summary>
    public bool IsIndex => string.Equals(Topic, IHelpPages.IndexTopic, StringComparison.Ordinal);

    /// <summary>What the pane was last pointed at — a page kind, possibly one with no help (the index shows then); null for the index.</summary>
    public string? RequestedTopic { get; private set; }

    /// <summary>True once the reader has moved within help themselves; a re-point from the shell lets go of it.</summary>
    public bool IsPinned { get; private set; }

    /// <summary>The tab's parameters for what it shows: the page kind asked for, so the tab opens on it again.</summary>
    public Dictionary<string, string> PageParams =>
        string.IsNullOrWhiteSpace(RequestedTopic) ? [] : new() { ["topic"] = RequestedTopic };

    /// <summary>Whether <paramref name="topic"/> is what the pane already points at — the shell sends a tab's own parameters again when its
    /// tab is clicked, and nothing has changed then.</summary>
    public bool IsPointedAt(string? topic) => string.Equals(topic ?? "", RequestedTopic ?? "", StringComparison.OrdinalIgnoreCase);

    /// <summary>Turns to the help for <paramref name="topic"/> (a page kind; null or the index topic for the index), at
    /// <paramref name="heading"/> once it is laid out. <paramref name="fromUser"/> marks a move the reader made inside help, which pins
    /// the pane; a re-point from the shell does not.</summary>
    public void Show(string? topic, bool fromUser, string? heading = null)
    {
        var requested = string.Equals(topic, IHelpPages.IndexTopic, StringComparison.OrdinalIgnoreCase) ? null : topic;
        _document       = pages.Load(requested);
        RequestedTopic  = requested;
        IsPinned        = fromUser;
        _pendingHeading = heading;
    }

    /// <summary>The heading a link asked for on the page just shown — taken once, by whatever scrolls to it when the page is laid out.</summary>
    public string? TakePendingHeading()
    {
        var heading = _pendingHeading;
        _pendingHeading = null;
        return heading;
    }

    /// <summary>Where a link in the page leads within help — another help page, perhaps at a heading, or a heading on this one; null for a
    /// link out of help, which is the browser's.</summary>
    public HelpLinkTarget? Resolve(string url)
    {
        if (pages.TopicFromLink(url) is not { } topic) return null;

        var heading = pages.AnchorFromLink(url);
        var onThisPage = heading is not null && string.Equals(topic, Topic, StringComparison.OrdinalIgnoreCase);
        return new HelpLinkTarget(topic, heading, onThisPage);
    }

    /// <summary>What the assistant is told the reader is looking at: the page's text, not its markup.</summary>
    public string AssistantContext() => pages.AssistantContext(Document);
}

/// <summary>Where a help link leads: a page kind's help, perhaps at a heading; <paramref name="OnThisPage"/> when it is a heading on the
/// page already shown, which is only scrolled to.</summary>
internal sealed record HelpLinkTarget(string Topic, string? Heading, bool OnThisPage);
