using System.Text;
using Nexaflow.Features.AIChat.Model;
using Nexaflow.Features.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.AIChat;

/// <summary>
/// Background task that analyzes a conversation's transcript via the Analysis-ability model and keeps the resulting
/// <see cref="ConversationAnalysis"/> as the conversation's analysis (<see cref="ConversationAnalysisStore"/>).
/// Queued by <see cref="ViewModels.ConversationViewModel"/> when its tab is closed after content was added.
/// </summary>
public sealed class ConversationAnalysisTask : IBackgroundTask
{
    /// <summary>The artifact the analysis is kept as — <see cref="ConversationAnalysisStore.ArtifactName"/>.</summary>
    public const string ArtifactName = ConversationAnalysisStore.ArtifactName;

    private readonly IAIService _ai;
    private readonly string     _conversationId;
    private readonly string     _title;
    private readonly List<ConversationMessage> _messages;
    private readonly List<string> _attachments;

    /// <summary>The title the task list shows: the record's own, or the localized name of a fresh one. The
    /// transcript the model reads keeps the record's own, <see cref="_title"/>.</summary>
    private readonly string _displayTitle;

    public ConversationAnalysisTask(IAIService ai, ConversationRecord conversation)
    {
        _ai             = ai;
        _conversationId = conversation.Id;
        _title          = conversation.Title;
        _messages       = [.. conversation.Messages];
        _attachments    = [.. conversation.Attachments];
        _displayTitle   = ViewModels.ConversationViewModel.DisplayTitle(conversation);
    }

    public string Description => Str.Format("AIChat.Task.AnalyzingFormat", _displayTitle);

    public async Task RunAsync(CancellationToken ct)
    {
        if (_messages.Count == 0) return;

        var raw = await _ai.RunAnalysisAsync(BuildSystemPrompt(), BuildTranscript(), ct);
        if (string.IsNullOrWhiteSpace(raw)) return;

        if (ConversationAnalysisStore.ParseReply(raw) is not { } analysis) return;

        analysis.AnalyzedMessageCount = _messages.Count;
        analysis.AnalyzedAt           = DateTime.Now;

        await ConversationAnalysisStore.SaveAsync(_ai, _conversationId, analysis);
    }

    private static string BuildSystemPrompt() =>
        "You analyze a conversation between a user and an AI assistant. Respond with ONLY a JSON " +
        "object (no prose, no code fences) using exactly these keys:\n" +
        "  \"topic\": string — what the conversation was about,\n" +
        "  \"tone\": string — overall tone,\n" +
        "  \"toneEvolution\": string — how the tone changed over time,\n" +
        "  \"understandingOfUser\": string — what was learned about the user,\n" +
        "  \"understandingOfAgent\": string — what was learned about the assistant,\n" +
        "  \"keyDecisionPoints\": string[] — notable decisions reached (empty array if none),\n" +
        "  \"importantFacts\": string[] — important or unique facts discussed,\n" +
        "  \"valuableAttachments\": string[] — attachments that carried value,\n" +
        "  \"summary\": string — a concise 1-3 sentence summary of the whole analysis.";

    private string BuildTranscript()
    {
        var sb = new StringBuilder();
        sb.Append("Title: ").AppendLine(_title);
        if (_attachments.Count > 0)
        {
            sb.AppendLine("Attachments:");
            foreach (var a in _attachments) sb.Append("  - ").AppendLine(a);
        }
        sb.AppendLine("Transcript:");
        foreach (var m in _messages)
            sb.AppendLine((m.IsUser ? "User: " : "Assistant: ") + m.Text);
        return sb.ToString();
    }
}
