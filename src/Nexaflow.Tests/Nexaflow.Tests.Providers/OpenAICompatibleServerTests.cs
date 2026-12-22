using System.Text.Json.Nodes;
using Nexaflow.Providers.Common;
using Nexaflow.Providers.OpenAI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Providers.Support;

namespace Nexaflow.Tests.Providers;

/// <summary>The OpenAI provider pointed at a server of this machine's by its base URL: what it asks, and what it makes of the streamed answer.</summary>
[TestClass]
[CoversNode("providers-openai-compatible")]
public class OpenAICompatibleServerTests
{
    private static OpenAILlmProvider Provider(ScriptedModelServer server, string model = "scripted")
        => new(new FakeActivityManager(), new OpenAIConfig { ApiKey = "scripted", BaseUrl = server.Url }, new ProviderModel(model));

    private static async Task<List<LlmStreamEvent>> Streamed(OpenAILlmProvider provider, string said)
    {
        var events = new List<LlmStreamEvent>();
        await foreach (var e in provider.StreamAsync([new(LlmRole.System, "Be brief."), new(LlmRole.User, said)])) events.Add(e);
        return events;
    }

    [TestMethod]
    [Timeout(30000)]
    public async Task WhatTheServerStreams_IsTheReply_AndWhatWasAskedReachesIt()
    {
        using var server = new ScriptedModelServer("scripted");
        server.Answer("capital", ScriptedReply.Says("s.") with { Opening = "Pari" });

        var events = await Streamed(Provider(server), "What is the capital of France?");

        Assert.AreEqual("Paris.", string.Concat(events.OfType<LlmTextDelta>().Select(e => e.Text)));
        Assert.IsTrue(server.Asked.TryDequeue(out var asked));
        Assert.AreEqual(("scripted", "Be brief.", "What is the capital of France?"), (asked.Model, asked.System, asked.LastSaid));
    }

    [TestMethod]
    [Timeout(30000)]
    public async Task ACallTheServerStreams_IsReadWithItsArguments()
    {
        using var server = new ScriptedModelServer();
        server.Answer("rename", ScriptedReply.Calling("rename_file", new JsonObject { ["name"] = "a.txt", ["new_name"] = "b.txt" }));

        var call = (await Streamed(Provider(server), "rename it")).OfType<LlmToolCallRequested>().Single().Call;

        Assert.AreEqual(("rename_file", "b.txt"), (call.Name, (string?)call.Arguments["new_name"]));
    }

    [TestMethod]
    [Timeout(30000)]
    public async Task TheServersModels_AreListed()
    {
        using var server = new ScriptedModelServer("one", "two");
        CollectionAssert.AreEqual(new[] { "one", "two" }, (await Provider(server, "").GetAvailableModelsAsync()).ToArray());
    }

    [TestMethod]
    public void AModelOnThisMachine_KeepsWhatItReadsHere()
    {
        using var server = new ScriptedModelServer();
        Assert.AreEqual(DataResidency.StaysOnMachine, Provider(server).Residency);
    }
}
