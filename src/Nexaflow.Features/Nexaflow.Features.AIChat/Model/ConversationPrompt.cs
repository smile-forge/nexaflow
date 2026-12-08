using System.Text;
using Nexaflow.Features.Common;

namespace Nexaflow.Features.AIChat.Model;

/// <summary>
/// The context a conversation hands the model with every request: each pinned page's context, the attached files' text, what stands in
/// for the older messages (<see cref="ConversationMemory"/>), then as many of the newest messages as fit — budgeted to
/// <see cref="HistoryShare"/> of the model's context window as a last bound, or the last <see cref="FallbackHistoryMessages"/> when the
/// window is not known.
/// </summary>
public static class ConversationPrompt
{
    /// <summary>The share of the model's context window the whole prompt may fill.</summary>
    public const double HistoryShare = 0.75;

    /// <summary>How many of the newest messages are replayed when the model's context window is not known.</summary>
    public const int FallbackHistoryMessages = 12;

    /// <param name="pinned">The pages pinned to the conversation, in the order the strip shows them.</param>
    /// <param name="attachments">The paths of the files attached to it.</param>
    /// <param name="messages">The conversation's messages, oldest first.</param>
    /// <param name="memory">What stands in for its older messages.</param>
    /// <param name="contextWindow">The model's context window in tokens, or null when it is not known.</param>
    /// <param name="names">The conversation's handles for its security contexts — the ones its tools route by.</param>
    public static string Build(
        IReadOnlyList<Page> pinned,
        IReadOnlyList<string> attachments,
        IReadOnlyList<ConversationMessage> messages,
        ConversationMemory memory,
        int? contextWindow,
        SecurityContextNames names)
    {
        var text = new StringBuilder();

        // When two or more pinned pages act in DISTINCT security contexts, each block is labelled with its context's handle, so the
        // assistant can match a listing to a tool's security_context selector.
        var multiContext = pinned
            .Select(p => p.ViewModel?.GetSecurityContext())
            .Where(s => s is not null)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count() >= 2;

        foreach (var page in pinned)
        {
            var part = ContextSources.PageText(page);
            if (string.IsNullOrWhiteSpace(part)) continue;

            text.AppendLine("---");
            var security = page.ViewModel?.GetSecurityContext();
            text.AppendLine(multiContext && security is not null
                ? $"[Context item: {page.Title} — security context: {names.For(security)} (scope: {security})]"
                : $"[Context item: {page.Title}]");
            text.AppendLine(part);
        }

        if (attachments.Count > 0)
        {
            text.AppendLine("---");
            text.AppendLine("[Attachments]");
            foreach (var path in attachments)
            {
                text.AppendLine($"File: {path}");
                if (ContextSources.FileText(path) is { } content)
                {
                    text.AppendLine(content);
                    text.AppendLine();
                }
            }
        }

        var hasWindow  = contextWindow is > 0;
        var budget     = hasWindow ? (long)(contextWindow!.Value * HistoryShare) : long.MaxValue;
        var remaining  = budget - TokenEstimate.Of(text.ToString());

        if (memory.Analysis is { } analysis)
        {
            var block = Describe(analysis);
            text.AppendLine("---");
            text.AppendLine("[Prior conversation analysis]");
            text.AppendLine(block);
            remaining -= TokenEstimate.Of(block);
        }

        if (memory.SessionNotes is { } notes)
        {
            text.AppendLine("---");
            text.AppendLine("[Earlier in this session, condensed]");
            text.AppendLine(notes);
            remaining -= TokenEstimate.Of(notes);
        }

        text.AppendLine("---");
        text.AppendLine("[Conversation]");

        var pool = messages.Skip(memory.ReplayFrom(messages.Count)).ToList();
        if (pool.Count == 0)
        {
            text.AppendLine(memory.Analysis is not null || memory.SessionNotes is not null ? "(no messages since)" : "(empty)");
            return text.ToString();
        }

        // The newest messages that fit the budget, always at least the latest.
        List<ConversationMessage> replayed;
        if (hasWindow)
        {
            replayed = [];
            long used = 0;
            for (var i = pool.Count - 1; i >= 0; i--)
            {
                var cost = TokenEstimate.Of(Line(pool[i]));
                if (used + cost > remaining && replayed.Count > 0) break;
                used += cost;
                replayed.Insert(0, pool[i]);
            }
        }
        else
        {
            replayed = [.. pool.TakeLast(FallbackHistoryMessages)];
        }

        if (replayed.Count < pool.Count)
            text.AppendLine("(earlier messages omitted — context budget)");
        foreach (var message in replayed)
            text.AppendLine(Line(message));

        return text.ToString();
    }

    private static string Line(ConversationMessage message) => (message.IsUser ? "User: " : "Assistant: ") + message.Text;

    /// <summary>A prior analysis as a compact block: each part it has, one to a line.</summary>
    public static string Describe(ConversationAnalysis analysis)
    {
        var text = new StringBuilder();
        Part(text, "Summary", analysis.Summary);
        Part(text, "Topic", analysis.Topic);
        Part(text, "Tone", analysis.Tone);
        Part(text, "Tone evolution", analysis.ToneEvolution);
        Part(text, "Understanding of user", analysis.UnderstandingOfUser);
        Part(text, "Understanding of agent", analysis.UnderstandingOfAgent);
        Parts(text, "Key decisions", analysis.KeyDecisionPoints);
        Parts(text, "Important facts", analysis.ImportantFacts);
        Parts(text, "Valuable attachments", analysis.ValuableAttachments);
        return text.ToString();
    }

    private static void Part(StringBuilder text, string label, string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) text.Append(label).Append(": ").AppendLine(value);
    }

    private static void Parts(StringBuilder text, string label, IReadOnlyList<string> values)
    {
        if (values.Count > 0) text.Append(label).Append(": ").AppendLine(string.Join("; ", values));
    }
}
