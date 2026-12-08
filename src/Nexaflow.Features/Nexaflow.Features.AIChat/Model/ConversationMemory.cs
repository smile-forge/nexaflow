using Nexaflow.Features.Common;

namespace Nexaflow.Features.AIChat.Model;

/// <summary>Of a conversation's messages, the run <see cref="From"/> up to (not including) <see cref="Keep"/> to be condensed into notes.</summary>
public readonly record struct CondenseSpan(int From, int Keep);

/// <summary>
/// What stands in for a conversation's older messages when it is put to the model, so they are summarised rather than replayed or
/// dropped unread: the analysis made when an earlier session closed, covering the messages it counted, and this session's own notes,
/// made once replaying it outgrew its room. The notes are the session's alone and go with it — the analysis made when the page closes
/// covers everything.
/// </summary>
public sealed class ConversationMemory
{
    /// <summary>The share of the model's context this session's replayed messages may fill before their older part is condensed.</summary>
    public const double ReplayRoom = 0.5;

    /// <summary>The share the newest of them, kept word for word, may fill once the rest is condensed.</summary>
    public const double KeptWhole = 0.25;

    /// <summary>The analysis an earlier session left, or null when there is none.</summary>
    public ConversationAnalysis? Analysis { get; private set; }

    /// <summary>How many of the conversation's messages, from its start, <see cref="Analysis"/> covers.</summary>
    public int AnalyzedCount { get; private set; }

    /// <summary>This session's older messages, condensed; null until replaying them outgrew <see cref="ReplayRoom"/>.</summary>
    public string? SessionNotes { get; private set; }

    /// <summary>How many of the conversation's messages, from its start, <see cref="SessionNotes"/> stand in for.</summary>
    public int CondensedThrough { get; private set; }

    /// <summary>A conversation opened: the analysis it was left with (or none), and no notes of this session's yet.</summary>
    public void Resume(ConversationAnalysis? analysis)
    {
        Analysis         = analysis;
        AnalyzedCount    = analysis?.AnalyzedMessageCount ?? 0;
        SessionNotes     = null;
        CondensedThrough = 0;
    }

    /// <summary>
    /// The conversation was cut back to <paramref name="remaining"/> messages: an analysis or notes covering messages now gone would speak
    /// of things that were never said, so they are let go.
    /// </summary>
    public void Truncated(int remaining)
    {
        if (AnalyzedCount > remaining)
        {
            AnalyzedCount = 0;
            Analysis      = null;
        }
        if (CondensedThrough > remaining)
        {
            CondensedThrough = 0;
            SessionNotes     = null;
        }
    }

    /// <summary>The older messages, up to <paramref name="through"/>, now stand in as <paramref name="notes"/>.</summary>
    public void Condensed(string notes, int through)
    {
        SessionNotes     = notes;
        CondensedThrough = through;
    }

    /// <summary>The first of <paramref name="count"/> messages replayed word for word: none the analysis or the notes cover.</summary>
    public int ReplayFrom(int count)
    {
        var from = Analysis is not null ? Math.Min(AnalyzedCount, count) : 0;
        return SessionNotes is not null ? Math.Max(from, Math.Min(CondensedThrough, count)) : from;
    }

    /// <summary>
    /// Whether this session's messages — those after the analysis and any notes already made — have outgrown <see cref="ReplayRoom"/> of a
    /// <paramref name="window"/>-token context, and if so which of them to condense: everything but the newest, which are kept whole up to
    /// <see cref="KeptWhole"/> of it, always starting at a message of the user's. Null when nothing need be condensed.
    /// </summary>
    public CondenseSpan? Outgrown(IReadOnlyList<ConversationMessage> messages, int window)
    {
        if (window <= 0) return null;

        var from = Math.Max(Math.Min(AnalyzedCount, messages.Count), CondensedThrough);
        long replayed = 0;
        for (var i = from; i < messages.Count; i++) replayed += TokenEstimate.Of(messages[i].Text);
        if (replayed <= window * ReplayRoom) return null;

        var keep = messages.Count;
        long kept = 0;
        for (var i = messages.Count - 1; i > from; i--)
        {
            kept += TokenEstimate.Of(messages[i].Text);
            if (kept > window * KeptWhole && keep < messages.Count) break;
            if (messages[i].IsUser) keep = i;
        }
        return keep >= messages.Count ? null : new CondenseSpan(from, keep);
    }
}
