using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

using Nexaflow.Providers.Common;

namespace Nexaflow.Tests.Runtimes;

/// <summary>
/// The model's side of a conversation, scripted: each request the agent loop sends is answered with the next of
/// <c>responses</c>, a reply being what a model writes — prose, a <c>client_tool</c> block, or both. What it was sent is kept, so a test
/// reads what the model was given (the instructions, the page's context, the tools it was offered, what its last call answered).
/// <para>
/// Asked which tools the next step needs, it answers <see cref="Ranker"/> with the request it was sent, or the fixed
/// <c>rankReply</c>: a model that picks well is one that picks the tools it is going to call (<see cref="ModelPlays.Calling"/>).
/// </para>
/// </summary>
internal sealed class ScriptedLlmProvider(IEnumerable<string> responses, string rankReply = "1,2,3,4") : ILlmProvider
{
    private readonly Queue<string> _responses = new(responses);

    /// <summary>The instructions of every request the conversation model was sent.</summary>
    public List<string> SystemPrompts { get; } = [];

    /// <summary>Every conversation this model was asked to continue, tool ranking aside.</summary>
    public List<IReadOnlyList<LlmMessage>> Conversations { get; } = [];

    /// <summary>Every request this model was sent, tool ranking included.</summary>
    public int Calls { get; private set; }

    public string        ProviderName { get; init; } = "fake";
    public DataResidency Residency    { get; init; } = DataResidency.LeavesMachine;
    public bool          IsAvailable  { get; init; } = true;

        /// <summary>Whether this model sees pictures, which a tool whose answer is a picture needs of the model that reads it.</summary>
        public bool SupportsImages { get; set; }

        public bool SupportsAudio { get; set; }

    /// <summary>Which model this one, judging, sends a request to.</summary>
    public string Judgement { get; init; } = "large";

    /// <summary>The numbers of the tools to offer for a ranking request, given its text; null answers the fixed reply.</summary>
    public Func<string, string>? Ranker { get; init; }

    /// <summary>What the model writes next, given the conversation so far — where its reply depends on what a call answered; null
    /// from it leaves the reply to <c>responses</c>.</summary>
    public Func<IReadOnlyList<LlmMessage>, string?>? Responder { get; init; }

    public string Name => ProviderName;

    public IAsyncEnumerable<LlmStreamEvent> StreamAsync(IReadOnlyList<LlmMessage> messages, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Calls++;
        var lastUser = messages.LastOrDefault(m => m.Role == LlmRole.User)?.Text ?? string.Empty;
        if (lastUser.Contains("Most relevant tool numbers"))
            return Streamed(Ranker?.Invoke(lastUser) ?? rankReply, ct);
        if (lastUser.Contains("Which assistant should take it?"))
            return Streamed(Judgement, ct);

        SystemPrompts.Add(messages.FirstOrDefault(m => m.Role == LlmRole.System)?.Text ?? string.Empty);
        Conversations.Add([.. messages]);
        return Streamed(Responder?.Invoke(messages) ?? (_responses.Count > 0 ? _responses.Dequeue() : "done"), ct);
    }

    public Task<IReadOnlyList<string>> GetAvailableModelsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<string>>(["m"]);

    /// <summary>A reply the way a model sends it: a few characters at a time, so a fence can be cut anywhere.</summary>
    public static async IAsyncEnumerable<LlmStreamEvent> Streamed(string text, [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < text.Length; i += 5)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return new LlmTextDelta(text.Substring(i, Math.Min(5, text.Length - i)));
        }
    }

    /// <summary>A call of <paramref name="tool"/> as a model writes one.</summary>
    public static string ToolBlock(string tool, string args = "{}")
        => $"```client_tool\n{{\"tool\":\"{tool}\",\"arguments\":{args}}}\n```";

    /// <summary>The tools a ranking request lists, by number: <c>3. read_json — Return the full…</c>.</summary>
    internal static IReadOnlyList<(int Number, string Name)> ToolsListedIn(string rankingRequest) =>
        [.. Regex.Matches(rankingRequest, @"^(\d+)\. (\S+) — ", RegexOptions.Multiline).Select(m => (int.Parse(m.Groups[1].Value), m.Groups[2].Value))];
}
