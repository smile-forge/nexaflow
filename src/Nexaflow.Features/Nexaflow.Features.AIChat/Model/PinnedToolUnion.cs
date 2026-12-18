using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Features.AIChat.Model;

/// <summary>
/// The tools a conversation offers the assistant: the union of every pinned page's client tools, since the conversation has none of its
/// own and is a way of acting on the pages pinned to it, not only of reading them. A tool name that arrives from two or more distinct
/// security contexts — two file-system tabs rooted at different folders, say — is offered once, as a <see cref="MultiContextClientTool"/>
/// whose <c>security_context</c> argument says which page it acts in, so the assistant has to name the scope rather than act in whichever
/// was pinned first. A name from one context, or from pages with none, is the first page's tool.
/// </summary>
public static class PinnedToolUnion
{
    public static IReadOnlyList<IClientTool> Of(IEnumerable<Page> pinned, SecurityContextNames names)
    {
        // Every tool across the pinned pages, beside its page's security context (null for none).
        var entries = new List<(string? Security, IClientTool Tool)>();
        foreach (var page in pinned)
        {
            if (page.ViewModel is not IPageViewModel vm) continue;
            var security = vm.GetSecurityContext();
            foreach (var tool in vm.GetClientTools().Where(tool => page.IsDrawn || !tool.OnScreenOnly))   // a page nothing draws has no screen to mean
                entries.Add((security, tool));
        }

        var union = new List<IClientTool>();
        foreach (var group in entries.GroupBy(e => e.Tool.Name, StringComparer.OrdinalIgnoreCase))
        {
            // One bound tool per distinct named security context under this tool name.
            var byContextName = new Dictionary<string, IClientTool>(StringComparer.Ordinal);
            var scopeByName   = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (security, tool) in group)
            {
                if (security is null) continue;
                var name = names.For(security);
                if (byContextName.TryAdd(name, tool)) scopeByName[name] = security;
            }

            union.Add(byContextName.Count >= 2
                ? new MultiContextClientTool(group.First().Tool, byContextName, scopeByName)
                : group.First().Tool);
        }
        return union;
    }
}
