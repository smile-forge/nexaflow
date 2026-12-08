using System.Text.Json;
using Nexaflow.Features.Common;

namespace Nexaflow.Features.AIChat.Model;

/// <summary>
/// Where a conversation's <see cref="ConversationAnalysis"/> is kept: the "analysis" artifact beside its transcript, written by the
/// background analysis when a conversation closes and read by the browser's row (its summary) and by the conversation itself when it is
/// resumed (what stands in for the messages it covers). One reading for both, so a stored analysis means the same thing to each.
/// </summary>
public static class ConversationAnalysisStore
{
    /// <summary>The artifact's name beside the transcript.</summary>
    public const string ArtifactName = "analysis";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented               = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>The analysis kept for conversation <paramref name="conversationId"/>, or null when there is none or it cannot be read.</summary>
    public static async Task<ConversationAnalysis?> LoadAsync(IAIService ai, string conversationId)
    {
        try
        {
            var json = await ai.LoadConversationArtifactAsync(conversationId, ArtifactName);
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ConversationAnalysis>(json, Json);
        }
        catch { return null; }
    }

    /// <summary>Keeps <paramref name="analysis"/> as conversation <paramref name="conversationId"/>'s, in place of any it had.</summary>
    public static Task SaveAsync(IAIService ai, string conversationId, ConversationAnalysis analysis)
        => ai.SaveConversationArtifactAsync(conversationId, ArtifactName, JsonSerializer.Serialize(analysis, Json));

    /// <summary>
    /// The analysis a model wrote back, read leniently — the outermost JSON object in its reply, whatever fences or prose surround it — or
    /// null when there is none to read.
    /// </summary>
    public static ConversationAnalysis? ParseReply(string reply)
    {
        var start = reply.IndexOf('{');
        var end   = reply.LastIndexOf('}');
        if (start < 0 || end <= start) return null;

        try { return JsonSerializer.Deserialize<ConversationAnalysis>(reply[start..(end + 1)], Json); }
        catch (JsonException) { return null; }
    }
}
