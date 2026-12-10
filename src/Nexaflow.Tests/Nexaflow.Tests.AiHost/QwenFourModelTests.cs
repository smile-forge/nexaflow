using System.Text;
using Nexaflow.AiHost.Client;
using Nexaflow.AiHost.Contracts;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.AiHost;

/// <summary>
/// Qwen 4 35B-A3B in the real host — where a machine has it: <c>qwen-4-35b-a3b</c> from the test store (<see cref="TestStore"/>), held
/// where the host places it, its GGUF in three shards, its n-gram table read from disk on demand and its MTP head drafting where it is
/// wholly on its card. What is checked is behaviour, never wording but for a fact only a picture holds: the page reading reference's
/// first page (<c>NEXAFLOW_TEST_PAGE_READING_REFERENCE</c>), whose title the model reads.
/// </summary>
[TestClass]
[DoNotParallelize]
[TestCategory("OwnedModel")]
[CoversNode("ai-host")]
public class QwenFourModelTests
{
    private static readonly ModelRef Chat = new("qwen-4-35b-a3b", "chat");

    private static AiHostClient? _client;
    private static HostHold? _hold;

    [ClassInitialize]
    public static async Task Start(TestContext context)
    {
        if (!TestStore.HoldsAll(Nexaflow.AiHost.Catalog.HostCatalog.Find(Chat.Model)!.Files)) return;
        _client = await TestStore.HostAsync();
        if (_client is null) return;
        _hold = await TestStore.HoldPlacedAsync(_client, [Chat], RequestPriority.Interactive);
    }

    [ClassCleanup]
    public static async Task Stop()
    {
        if (_hold is not null) await _hold.DisposeAsync();
        if (_client is not null) await _client.DisposeAsync();
    }

    private static AiHostClient Client()
    {
        if (_client is null || _hold is null) Assert.Inconclusive($"{TestStore.Missing()} Or it does not hold {Chat.Model}.");
        return _client!;
    }

    private sealed record Answer(string Text, GenerationEnded Ended, IReadOnlyList<ChatToolCall> Calls);

    private static async Task<Answer> AskAsync(List<ChatTurn> turns, IReadOnlyList<ChatTool>? tools = null, int maxNew = 4096)
    {
        var client = Client();
        var text = new StringBuilder();
        var calls = new List<ChatToolCall>();
        GenerationEnded? ended = null;
        await foreach (var reply in client.SendAsync(id => new Generate(id, Chat, turns, maxNew, RequestPriority.Interactive, tools, Conversation: "qwen-4"),
                                                     TimeSpan.FromMinutes(3)))
        {
            if (reply is TextDelta delta) text.Append(delta.Text);
            if (reply is ToolCallMade made) calls.Add(made.Call);
            if (reply is GenerationEnded end) ended = end;
        }
        turns.Add(new ChatTurn(TurnRole.Assistant, text.ToString()) { ToolCalls = calls.Count > 0 ? calls : null });
        return new Answer(text.ToString(), ended!, calls);
    }

    private static List<ChatTurn> Conversation(string first)
        => [new(TurnRole.System, "You are the assistant inside Nexaflow. Answer in one short sentence."), new(TurnRole.User, first)];

    [TestMethod]
    public async Task ItAnswers_ItsShardsLoaded_ItsTableReadOnDemand()
    {
        var answer = await AskAsync(Conversation("What is the capital of France?"));

        Assert.AreEqual(StopReason.EndOfTurn, answer.Ended.Reason);
        StringAssert.Contains(answer.Text, "Paris");
    }

    [TestMethod]
    public async Task APicture_IsReadWithItsTurn()
    {
        if (Environment.GetEnvironmentVariable("NEXAFLOW_TEST_PAGE_READING_REFERENCE") is not { Length: > 0 } reference)
        {
            Assert.Inconclusive("NEXAFLOW_TEST_PAGE_READING_REFERENCE names no page reading reference.");
            return;
        }
        var page = SharedBytes.Of(File.ReadAllBytes(Path.Combine(reference, "pages", "paper-p1.png")));
        var turns = new List<ChatTurn>
        {
            new(TurnRole.System, "You are the assistant inside Nexaflow."),
            new(TurnRole.User, "What is the title of this page? Give only the title.", [new ChatMedia(MediaKind.Image, page)]),
        };

        var answer = await AskAsync(turns);

        Assert.AreEqual(StopReason.EndOfTurn, answer.Ended.Reason);
        StringAssert.Contains(answer.Text, "Unlimited OCR", "the page's own title, which only the picture holds");
    }

    private static readonly ChatTool CurrentTime = new("get_current_time", "Gets the current local time.",
                                                        """{"type":"object","properties":{"city":{"type":"string"}},"required":["city"]}""");

    [TestMethod]
    public async Task AToolCall_IsMadeInTheModelsSyntax_AndWhatCameOfIt_IsReadOnto()
    {
        var turns = Conversation("What time is it in Paris? Use the tool.");

        var asked = await AskAsync(turns, [CurrentTime]);
        Assert.AreEqual(StopReason.ToolCalls, asked.Ended.Reason, $"it calls the tool ({asked.Text})");
        Assert.AreEqual("get_current_time", asked.Calls[0].Name);
        turns.Add(new ChatTurn(TurnRole.Tool, "14:05") { Answers = asked.Calls[0] });

        var answered = await AskAsync(turns, [CurrentTime]);

        Assert.AreEqual(StopReason.EndOfTurn, answered.Ended.Reason);
        StringAssert.Contains(answered.Text, "14:05");
        Assert.IsTrue(answered.Ended.ReadTokens < answered.Ended.PromptTokens / 2, $"what came of the call is read onto the conversation ({answered.Ended})");
    }
}
