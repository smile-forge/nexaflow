namespace Nexaflow.Features.AIChat.Model;

/// <summary>
/// A short, stable handle for each security context the pages pinned to one conversation act in — "context-1", "context-2" — so the
/// assistant can match the listing a path came from to the <c>security_context</c> a same-named tool asks for. The prompt labels each
/// listing with it (<see cref="ConversationPrompt"/>) and the tool union routes by it (<see cref="PinnedToolUnion"/>), so both must
/// ask the one instance a conversation holds; a scope keeps its handle for as long as that conversation is open.
/// </summary>
public sealed class SecurityContextNames
{
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The handle of <paramref name="securityContext"/>, given it the first time it is asked for.</summary>
    public string For(string securityContext)
    {
        if (!_names.TryGetValue(securityContext, out var name))
            _names[securityContext] = name = $"context-{_names.Count + 1}";
        return name;
    }
}
