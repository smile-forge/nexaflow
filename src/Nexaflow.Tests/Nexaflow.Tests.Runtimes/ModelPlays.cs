using System.Text.Json.Nodes;

using Nexaflow.Assistant;
using Nexaflow.Features.Common;
using Nexaflow.Providers.Common;
using Nexaflow.Session.AI;

namespace Nexaflow.Tests.Runtimes;

/// <summary>A call a scripted model makes: the tool, and the arguments it writes for it.</summary>
internal sealed record ScriptedToolCall(string Tool, JsonObject? Arguments = null);

/// <summary>The parts a scripted model plays: what a model does when it is asked to do something on a page.</summary>
internal static class ModelPlays
{
    /// <summary>
    /// A model that works through <paramref name="calls"/> one a step — the tool, with the arguments it writes — and then says it is
    /// done. Asked which tools the step needs, it picks the one it is about to call, so a call it makes is one it was offered.
    /// </summary>
    public static ScriptedLlmProvider Calling(params ScriptedToolCall[] calls) => new(
        [.. calls.Select(call => ScriptedLlmProvider.ToolBlock(call.Tool, (call.Arguments ?? new JsonObject()).ToJsonString())), "Done."])
    {
        Ranker = request => PickedFrom(request, calls.Select(call => call.Tool)),
    };

    /// <summary>
    /// A model that decides each step from what the last call answered — a call whose arguments are what the one before returned
    /// (<c>decide</c> is given the step and that answer, and writes the reply). It picks <paramref name="tools"/> when asked which it needs.
    /// </summary>
    public static ScriptedLlmProvider Deciding(Func<int, string, string> decide, params string[] tools) => new([])
    {
        Ranker    = request => PickedFrom(request, tools),
        Responder = conversation => decide(
            conversation.Count(message => message.Role == LlmRole.Assistant),
            conversation.LastOrDefault(message => message.Role == LlmRole.User)?.Text ?? string.Empty),
    };

    /// <summary>A model that answers at once, calling nothing.</summary>
    public static ScriptedLlmProvider Answering(string answer) => new([answer]);

    /// <summary>The numbers of <paramref name="wanted"/> in a ranking request's list of tools: <c>0</c> where none is there to pick.</summary>
    private static string PickedFrom(string rankingRequest, IEnumerable<string> wanted)
    {
        var listed = ScriptedLlmProvider.ToolsListedIn(rankingRequest);
        var picked = wanted.Distinct().Select(name => listed.FirstOrDefault(tool => tool.Name == name).Number).Where(number => number > 0).ToList();
        return picked.Count == 0 ? "0" : string.Join(",", picked);
    }
}

/// <summary>An <see cref="AIService"/> as the suites configure one to answer through a model.</summary>
internal static class AgentServices
{
    /// <summary>
    /// <paramref name="svc"/> answering through <paramref name="provider"/> for every ability a turn uses, and with a model in
    /// each of the workspace's other <paramref name="rows"/> — a picture maker, a voice — for the tools those rows offer.
    /// </summary>
    public static AIService Configured(AIService svc, ILlmProvider provider, params (AiAbility Ability, IAiProvider Model)[] rows)
    {
        svc.Register("c1", provider);   // execution instances are keyed by column id
        var config = new AiConfig
        {
            Columns     = [new ProviderModelPair { Id = "c1", ProviderName = "fake", Model = "m" }],
            Assignments = { ["GeneralIntelligence"] = AbilityChain.Of("c1"), ["Disambiguation"] = AbilityChain.Of("c1") }
        };
        foreach (var (ability, model) in rows)
        {
            var column = $"row-{ability}";
            svc.Register(column, model);
            // Of the kind of model the row holds, as a workspace's grid has it: a row's column of another kind serves nothing.
            config.Columns.Add(new ProviderModelPair { Id = column, ProviderName = "fake", Model = ability.ToString(), Kind = AiAbilityNames.Kind(ability) });
            config.Assignments[ability.ToString()] = AbilityChain.Of(column);
        }
        svc.LoadAbilityConfig(config);
        return svc;
    }
}
