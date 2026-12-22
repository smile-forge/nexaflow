using System.IO;
using System.Text.Json;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Projects.Model;

/// <summary>Something decided in one of the project's conversations, which the person may keep in its memory.</summary>
public sealed record SuggestedDecision(LinkedConversation Conversation, string Decision);

/// <summary>Which decisions the person has already answered, kept or dismissed, so none is suggested twice.</summary>
[LocalDiskOnly("the .nf folder of a project under the projects folder chosen in the Projects settings")]
public static class ProjectSuggestions
{
    private static string PathIn(string projectDir) => Path.Combine(ProjectStore.FolderOf(projectDir), "answered.json");

    private static string KeyOf(SuggestedDecision suggestion) => $"{suggestion.Conversation.Id}|{suggestion.Decision}";

    /// <summary>The decisions of <paramref name="conversations"/> not yet answered, the newest conversation's first.</summary>
    public static IReadOnlyList<SuggestedDecision> Open(string projectDir, IEnumerable<LinkedConversation> conversations)
    {
        HashSet<string> answered;
        try { answered = Read(projectDir); }
        catch (ProjectFileException) { return []; }   // rather none than one already dismissed
        return [.. conversations.SelectMany(talk => talk.Decisions.Where(text => !string.IsNullOrWhiteSpace(text)).Select(text => new SuggestedDecision(talk, text)))
                                .Where(one => !answered.Contains(KeyOf(one)))];
    }

    /// <exception cref="ProjectFileException">The file cannot be read or written.</exception>
    public static void Answer(string projectDir, SuggestedDecision suggestion)
    {
        var answered = Read(projectDir);
        if (answered.Add(KeyOf(suggestion))) ProjectStore.Replace(PathIn(projectDir), JsonSerializer.Serialize(answered));
    }

    private static HashSet<string> Read(string projectDir) =>
        ProjectStore.Reading(PathIn(projectDir), text => JsonSerializer.Deserialize<HashSet<string>>(text) ?? []) ?? [];
}
