using System.Text.Json;
using Nexaflow.Features.Common;

namespace Nexaflow.Features.Projects.Model;

/// <summary>A conversation started from a project, with what the assistant noted of it once it ended.</summary>
/// <param name="Item">The backlog item it is about.</param>
/// <param name="Summary">Empty until the conversation has been summarised.</param>
public sealed record LinkedConversation(
    string Id, string Title, DateTime StartedAt, Guid? Item, string Summary, IReadOnlyList<string> Decisions);

/// <summary>The conversations started from a project: found by the project's id, so moving its folder loses none.</summary>
public static class ProjectConversations
{
    /// <summary>How many are shown, newest first.</summary>
    private const int Shown = 10;

    private const string OriginKind = "project";

    /// <summary>The name the chat keeps a conversation's analysis under, beside its transcript.</summary>
    private const string AnalysisArtifact = "analysis";

    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>What is read of that analysis.</summary>
    private sealed record Noted(string? Summary, IReadOnlyList<string>? KeyDecisionPoints);

    public static ConversationOrigin OriginOf(Guid project, Guid item) => new(OriginKind, project.ToString("D"), item.ToString("D"));

    /// <summary>The conversations started from <paramref name="project"/>, newest first. Every saved conversation is read to find them,
    /// so they are read away from the caller's thread.</summary>
    public static async Task<IReadOnlyList<LinkedConversation>> LoadAsync(IAIService ai, Guid project)
    {
        if (project == Guid.Empty) return [];
        var records = await Task.Run(async () => (await ai.LoadConversationsAsync()).ToList()
            .Where(record => record.Origin is { Kind: OriginKind } origin && Guid.TryParse(origin.Id, out var id) && id == project)
            .OrderByDescending(record => record.StartedAt).Take(Shown).ToList());

        var linked = new List<LinkedConversation>(records.Count);
        foreach (var record in records)
        {
            var noted = await NotedAsync(ai, record.Id);
            linked.Add(new LinkedConversation(record.Id, record.Title, record.StartedAt,
                                              Guid.TryParse(record.Origin?.Part, out var item) ? item : null,
                                              noted?.Summary ?? string.Empty, noted?.KeyDecisionPoints ?? []));
        }
        return linked;
    }

    private static async Task<Noted?> NotedAsync(IAIService ai, string conversation)
    {
        var json = await ai.LoadConversationArtifactAsync(conversation, AnalysisArtifact);
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<Noted>(json, _json); }
        catch (JsonException) { return null; }   // as one not summarised yet
    }
}
