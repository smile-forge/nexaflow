using System.Runtime.CompilerServices;
using System.Text;
using Nexaflow.AiHost.Client;
using Nexaflow.AiHost.Contracts;
using Nexaflow.Providers.AiHost;
using Nexaflow.Providers.Common;
using Nexaflow.Tests.Providers.Support;
using Nexaflow.Media.Audio;
using Nexaflow.Providers.Local;
using Nexaflow.Media.Audio;
using Nexaflow.AiHost.Catalog;

namespace Nexaflow.Tests.Providers;

/// <summary>
/// "Nexaflow" — a model run in the AI host — as the app sees it: the conversations it sends, the replies it streams,
/// how it fails, and fetching what it needs.
/// </summary>
[TestClass]
public class OwnedLlmProviderTests
{
    private static readonly CatalogModel Gemma = Provider(new FakeModelStore(), new FakeAiHost()).Catalog.Single(m => m.Id == "gemma-4-e4b-it");

    /// <summary>A machine with no NVIDIA card — an AMD one, say — or with one of 24 GB and the driver given.</summary>
    private static MachineCards Hardware(bool nvidia = false, Version? cuda = null)
        => nvidia ? new([new MachineCard("gpu", 24L << 30)], cuda) : MachineCards.None;

    private static MachineCards Nvidia() => Hardware(nvidia: true, CudaRuntimePack.MinimumDriver);

    private static OwnedLlmProvider Provider(FakeModelStore store, FakeAiHost host, MachineCards? hardware = null)
        => new(new FakeActivityManager(), store, host, new HostHolds(host), hardware ?? Hardware(), new ProviderModel("gemma-4-e4b-it"));

            /// <summary>The model's chat part, as the catalog names it.</summary>
            private static readonly ModelRef Chat = new(Gemma.Id, HostedRoles.Chat);

            /// <summary>Where the host holds the model's chat part, as it describes itself.</summary>
            private static async Task<PartPlacement> PlacedAsync(FakeAiHost host)
                => (await new HostHolds(host).DescribeAsync()).Held!.Single(p => p.Part == Chat);

            /// <summary>The next time the provider says its availability changed.</summary>
            private static Task NextChangeAsync(OwnedLlmProvider provider)
            {
                var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                EventHandler? heard = null;
                heard = (_, _) =>
                {
                    provider.AvailabilityChanged -= heard;
                    told.TrySetResult();
                };
                provider.AvailabilityChanged += heard;
                return told.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }

    private static async Task<string> ReadAsync(IAsyncEnumerable<LlmStreamEvent> events)
    {
        var text = new StringBuilder();
        await foreach (var e in events) if (e is LlmTextDelta d) text.Append(d.Text);
        return text.ToString();
    }

    [TestMethod]
    public void ItIsNexaflowsOwnHarness_AndNothingLeavesTheMachine()
    {
        var provider = Provider(new FakeModelStore(), new FakeAiHost());

        Assert.AreEqual(("Nexaflow", ModelHarness.Owned, DataResidency.StaysOnMachine), (provider.Name, provider.Harness, provider.Residency));
        Assert.IsTrue(provider.SupportsImages);
    }

    [TestMethod]
    public void TheModel_IsAvailableOnceItsFilesAreHere()
    {
        var store = new FakeModelStore();
        var provider = Provider(store, new FakeAiHost());
        int changes = 0;
        provider.AvailabilityChanged += (_, _) => changes++;
        Assert.IsFalse(provider.IsAvailable);

        store.EnsureAllAsync(Gemma.Files).Wait();

        Assert.IsTrue(provider.IsAvailable);
        Assert.AreEqual(Gemma.Files.Count, changes);
    }

    [TestMethod]
    public void TheModel_IsUnavailableWhileItsHostIsOutOfReach_SayingSoAsItGoesAndComes()
    {
        var host = new FakeAiHost();
        var provider = Provider(new FakeModelStore(Gemma.Files), host);
        int changes = 0;
        provider.AvailabilityChanged += (_, _) => changes++;
        Assert.IsTrue(provider.IsAvailable);

        host.Unreachable = "The AI host service is installed but not running.";
        Assert.IsFalse(provider.IsAvailable, "its files are here, but nothing can run it");

        host.Unreachable = null;
        Assert.IsTrue(provider.IsAvailable);
        Assert.AreEqual(2, changes, "told as it went, and as it came back");
    }

    [TestMethod]
    public async Task AConversation_GoesToTheHostWhole_AndItsReplyStreamsBack()
    {
        var host = new FakeAiHost();
        var provider = Provider(new FakeModelStore(Gemma.Files), host);
        var image = new LlmAttachment(@"C:\shot.png", "image/png", [137, 80, 78, 71]);
        var notes = new LlmAttachment(@"C:\notes.txt", "text/plain");

        var reply = await ReadAsync(provider.StreamAsync(
        [
            new(LlmRole.System, "Be brief."),
            new(LlmRole.User, "What failed?") { Attachments = [image, notes] },
        ]));

        Assert.AreEqual("Hello there.", reply);
        var generate = host.Requests.OfType<Generate>().Single();
        Assert.AreEqual(RequestPriority.Interactive, generate.Priority);
        Assert.AreEqual(Chat, generate.Model, "the model's chat part, by the catalog's names: its files, and where they lie, are the host's to know");
        Assert.AreEqual(TurnRole.System, generate.Turns[0].Role);
        CollectionAssert.AreEqual(new byte[] { 137, 80, 78, 71 }, generate.Turns[1].Media!.Single().Bytes.ToArray(), "an image the model reads goes as an image");
        StringAssert.Contains(generate.Turns[1].Text, @"[attached: C:\notes.txt]", "anything else is named");
    }

    [TestMethod]
    public async Task BackgroundWork_AsksForTheBackgroundPriority()
    {
        var host = new FakeAiHost();
        var provider = Provider(new FakeModelStore(Gemma.Files), host);

        await provider.CompleteAsync([new(LlmRole.User, "Analyse this page.")], LlmUrgency.Background);

        Assert.AreEqual(RequestPriority.Background, host.Requests.OfType<Generate>().Single().Priority);
    }

    [TestMethod]
    public async Task ATurnOfAConversation_IsNamedToTheHost_AndWorkThatIsNoConversationIsNot()
    {
        var host = new FakeAiHost();
        var provider = Provider(new FakeModelStore(Gemma.Files), host);

        await ReadAsync(provider.StreamAsync([new(LlmRole.User, "Hi")], [], LlmUrgency.Interactive, LlmThinking.Allowed, "chat-7"));
        await ReadAsync(provider.StreamAsync([new(LlmRole.User, "Analyse this page.")], [], LlmUrgency.Background, LlmThinking.Allowed));

        CollectionAssert.AreEqual(new[] { "chat-7", null }, host.Requests.OfType<Generate>().Select(g => g.Conversation).ToArray());
    }

    [TestMethod]
    public async Task ForgettingAConversation_TellsTheHost_OnlyOfOneItNamed_AndOnce()
    {
        var host = new FakeAiHost();
        var provider = Provider(new FakeModelStore(Gemma.Files), host);
        await ReadAsync(provider.StreamAsync([new(LlmRole.User, "Hi")], [], LlmUrgency.Interactive, LlmThinking.Allowed, "chat-7"));

        await provider.ForgetConversationAsync("chat-7");
        await provider.ForgetConversationAsync("chat-7");
        await provider.ForgetConversationAsync("never-named");

        Assert.AreEqual("chat-7", host.Requests.OfType<ForgetConversation>().Single().Conversation);
    }

    [TestMethod]
    public async Task ForgettingOnAHostThatIsGone_IsNoFailure_ItKeptNothing()
    {
        var host = new FakeAiHost();
        var answer = host.Reply;
        host.Reply = (r, attempt) => r is ForgetConversation ? throw new AiHostException(AiHostFailure.Lost, "crashed") : answer(r, attempt);
        var provider = Provider(new FakeModelStore(Gemma.Files), host);
        await ReadAsync(provider.StreamAsync([new(LlmRole.User, "Hi")], [], LlmUrgency.Interactive, LlmThinking.Allowed, "chat-7"));

        await provider.ForgetConversationAsync("chat-7");

        Assert.AreEqual(1, host.Requests.OfType<ForgetConversation>().Count());
    }

    [TestMethod]
    public async Task ForgettingWhereNoHostRuns_StartsNone_ToTellItNothing()
    {
        var host = new FakeAiHost();
        var provider = Provider(new FakeModelStore(Gemma.Files), host);
        await ReadAsync(provider.StreamAsync([new(LlmRole.User, "Hi")], [], LlmUrgency.Interactive, LlmThinking.Allowed, "chat-7"));
        host.IsRunning = false;   // retired for standing idle: what it kept went with it

        await provider.ForgetConversationAsync("chat-7");

        Assert.AreEqual(0, host.Requests.OfType<ForgetConversation>().Count());
    }

    [TestMethod]
    public async Task ARequestTheHostRefuses_IsAProviderFailure()
    {
        var host = new FakeAiHost { Reply = (r, _) => throw new AiHostException(AiHostFailure.Request, "over budget", HostErrorKind.Refused) };
        var provider = Provider(new FakeModelStore(Gemma.Files), host);

        var ex = await Assert.ThrowsExactlyAsync<LlmProviderException>(() => ReadAsync(provider.StreamAsync([new(LlmRole.User, "Hi")])));
        StringAssert.Contains(ex.Message, "over budget");
    }

    [TestMethod]
    public async Task AHostLostBeforeAWord_IsAskedOnceMore()
    {
        var host = new FakeAiHost();
        var answer = host.Reply;
        host.Reply = (r, attempt) => r is Generate && attempt == 0 ? throw new AiHostException(AiHostFailure.Lost, "crashed") : answer(r, attempt);
        var provider = Provider(new FakeModelStore(Gemma.Files), host);

        Assert.AreEqual("Hello there.", await ReadAsync(provider.StreamAsync([new(LlmRole.User, "Hi")])));
        Assert.AreEqual(2, host.Requests.OfType<Generate>().Count());
    }

    [TestMethod]
    public async Task AHostLostPartWay_IsNotAskedAgain_TheReaderHasSeenPartOfTheReply()
    {
        var host = new FakeAiHost();
        host.Reply = (r, _) => r is Generate ? LostAfterAWord(r.RequestId) : [];
        var provider = Provider(new FakeModelStore(Gemma.Files), host);

        await Assert.ThrowsExactlyAsync<LlmProviderException>(() => ReadAsync(provider.StreamAsync([new(LlmRole.User, "Hi")])));
        Assert.AreEqual(1, host.Requests.OfType<Generate>().Count());

        static IEnumerable<HostReply> LostAfterAWord(long id)
        {
            yield return new TextDelta(id, "Hel");
            throw new AiHostException(AiHostFailure.Lost, "crashed");
        }
    }

    [TestMethod]
    public async Task WarmingUp_HoldsAModelThatIsHere_OnTheGpu_RunningFromThePack_AndDownloadsNothing()
    {
        var store = new FakeModelStore([.. Gemma.Files, .. CudaRuntimePack.Files]);
        var host = new FakeAiHost();
        var provider = Provider(store, host, Nvidia());

        await provider.WarmupAsync();

        Assert.AreEqual(0, store.Fetched.Count, "a download is the user's to start");
        Assert.IsTrue(host.Environment.Cuda, "the host runs from the pack");
        var hold = (HoldModels)host.Requests.Single();
        Assert.AreEqual(RequestPriority.Interactive, hold.Priority);
        CollectionAssert.AreEqual(new[] { Chat }, hold.Models.ToArray(), "its part, by the catalog's names: which build runs and where is the host's");
        var placed = await PlacedAsync(host);
        Assert.AreEqual((0, 131072), (placed.Device, placed.ContextTokens), "on the GPU, with all the context it was trained for where there is room");
        Assert.AreEqual(5905580032L + ContextCache.Q8.BytesPerToken(17920L) * 131072, placed.MemoryBytes, "what it holds there, its context in 8 bits and all");
        Assert.AreEqual(131072, (await provider.GetModelInfoAsync())!.ContextWindowTokens, "and the app is told the context it has");
    }

    [TestMethod]
    public async Task WarmingUp_AModelNotHere_DownloadsNothing_AndHoldsNothing()
    {
        var store = new FakeModelStore([.. Gemma.Files]);   // the pack it needs on this machine is not
        var host = new FakeAiHost();

        await Provider(store, host, Nvidia()).WarmupAsync();

        Assert.AreEqual(0, store.Fetched.Count);
        Assert.AreEqual(0, host.Requests.Count);
    }

    [TestMethod]
    public async Task OnAMachineThePackDoesNotSuit_TheModelAloneIsAllItNeeds_AndItRunsOnTheCpu()
    {
        var store = new FakeModelStore([.. Gemma.Files]);
        var host = new FakeAiHost();
        var provider = Provider(store, host, Hardware());

        await provider.WarmupAsync();

        Assert.AreEqual(AiHostEnvironment.Cpu, host.Environment);
        var model = await PlacedAsync(host);
        var part = OwnedModels.OfKind(ModelKind.Language).Single(m => m.Id == Gemma.Id).PartsFor(OwnedModels.Cpu).Single();
        Assert.AreEqual((null, Gemma.Files.Sum(f => f.Size) + ContextCache.Q8.BytesPerToken(part.BytesPerToken) * model.ContextTokens), (model.Device, model.MemoryBytes),
                        "on the CPU it holds its files, read whole, and its context");
    }

    [TestMethod]
    public async Task OnACardWithLittleRoom_TheModelIsGivenAShorterContext_AndSaysSo()
    {
        var host = new FakeAiHost { Gpus = [new HostGpu(0, "NVIDIA GeForce RTX 2080 Ti", null, 11L << 30, 5905580032L + (1L << 28), 10L << 30)] };
        var provider = Provider(new FakeModelStore([.. Gemma.Files, .. CudaRuntimePack.Files]), host, Nvidia());

        await provider.WarmupAsync();

        int context = (await PlacedAsync(host)).ContextTokens;
        Assert.AreEqual(27648, context, "a quarter of a gigabyte past its weights, its context held in 8 bits, is twenty-seven thousand-token steps of it");
        Assert.AreEqual(context, (await provider.GetModelInfoAsync())!.ContextWindowTokens, "and the app is told the context it has");
    }

    [TestMethod]
    // Wholly on the card; its routed experts in this machine's memory and the rest on the card — Gemma 4 26B, Qwen 3.6 35B and Qwen 4
    // 35B from 10 GB, Qwen 4's 8-bit build from 11 GB; or cut
    // between it and the CPU where at least half its layers fit there — Phi 4's 31 of 40 on 11 GB, Gemma 4 31B's 42 of 60 on 24 GB.
    [DataRow(10, new[] { "gemma-4-e4b-it", "qwen-3.5-9b", "mimo-v2.6-9b", "phi-4", "gemma-4-26b-a4b-it", "qwen-3.6-35b-a3b", "qwen-4-35b-a3b" })]
    [DataRow(11, new[] { "gemma-4-e4b-it", "qwen-3.5-9b", "mimo-v2.6-9b", "phi-4", "gemma-4-26b-a4b-it", "qwen-3.6-35b-a3b", "qwen-4-35b-a3b", "qwen-4-35b-a3b-q8" })]
    [DataRow(16, new[] { "gemma-4-e4b-it", "qwen-3.5-9b", "mimo-v2.6-9b", "phi-4", "gemma-4-26b-a4b-it", "qwen-3.6-35b-a3b", "qwen-4-35b-a3b", "qwen-4-35b-a3b-q8", "qwen-3.8-27b" })]
    [DataRow(24, new[] { "gemma-4-e4b-it", "qwen-3.5-9b", "mimo-v2.6-9b", "phi-4", "gemma-4-26b-a4b-it", "qwen-3.6-35b-a3b", "qwen-4-35b-a3b", "qwen-4-35b-a3b-q8", "qwen-3.8-27b", "gemma-4-31b-it" })]
    [DataRow(32, new[] { "gemma-4-e4b-it", "qwen-3.5-9b", "mimo-v2.6-9b", "phi-4", "gemma-4-26b-a4b-it", "qwen-3.6-35b-a3b", "qwen-4-35b-a3b", "qwen-4-35b-a3b-q8", "qwen-3.8-27b", "gemma-4-31b-it" })]
    public void EachCard_ListsTheLanguageModelsItFits(int gigabytes, string[] listed)
    {
        var card = new MachineCards([new MachineCard("gpu", (long)gigabytes << 30)], CudaRuntimePack.MinimumDriver);

        CollectionAssert.AreEqual(listed, Provider(new FakeModelStore(), new FakeAiHost(), card).Catalog.Select(m => m.Id).ToArray());
    }

    [TestMethod]
    public void AModelKeepingItsExpertsInThisMachinesMemory_IsListedOnlyWhereTheHostsShareOfItHoldsThem()
    {
        var card = new MachineCards([new MachineCard("gpu", 11L << 30)], CudaRuntimePack.MinimumDriver);
        long gb = 1L << 30;

        var roomy = Provider(new FakeModelStore(), new FakeAiHost { Memory = HostMemory.Of(64 * gb, 50) }, card).Catalog.Select(m => m.Id);
        var tight = Provider(new FakeModelStore(), new FakeAiHost { Memory = HostMemory.Of(16 * gb, 50) }, card).Catalog.Select(m => m.Id);

        CollectionAssert.Contains(roomy.ToArray(), "gemma-4-26b-a4b-it", "32 GB of a 64 GB machine holds its 12.8 GB of experts");
        CollectionAssert.Contains(roomy.ToArray(), "qwen-4-35b-a3b", "and Qwen 4's 18.1 GB of 4-bit experts");
        CollectionAssert.DoesNotContain(roomy.ToArray(), "qwen-4-35b-a3b-q8", "but not its 34.2 GB of 8-bit experts");
        CollectionAssert.DoesNotContain(tight.ToArray(), "gemma-4-26b-a4b-it", "8 GB of a 16 GB machine does not");
    }

    [TestMethod]
    public void WithoutAGpuItCanRunOn_OnlyTheDefaultModelIsListed()
        => CollectionAssert.AreEqual(new[] { "gemma-4-e4b-it" }, Provider(new FakeModelStore(), new FakeAiHost(), Hardware()).Catalog.Select(m => m.Id).ToArray(),
                                     "it runs on the CPU, as every model could, but the others too slowly to offer");

    [TestMethod]
    public async Task ARecording_GoesToTheModelAsItsSamples()
    {
        var host = new FakeAiHost();
        var provider = Provider(new FakeModelStore(Gemma.Files), host);
        byte[] pcm = [1, 0, 2, 0, 3, 0, 4, 0];

        await ReadAsync(provider.StreamAsync([new(LlmRole.User, "What is said?") { Attachments = [new LlmAttachment("clip.wav", "audio/wav", WavAudio.Write(pcm, WavAudio.SpeechRate))] }]));

        var media = host.Requests.OfType<Generate>().Single().Turns[0].Media!.Single();
        Assert.AreEqual(MediaKind.Audio, media.Kind);
        CollectionAssert.AreEqual(pcm, media.Bytes.ToArray(), "16 kHz mono PCM, the WAV read here");
        Assert.IsTrue(provider.SupportsAudio);
    }

    [TestMethod]
    public async Task WhileItsModelMakesWayForAPicture_ItSaysSo_AndAgainWhenItIsBack()
    {
        var host     = new FakeAiHost();
        var provider = Provider(new FakeModelStore(Gemma.Files), host);
        await provider.WarmupAsync();
        int changes  = 0;
        provider.AvailabilityChanged += (_, _) => Interlocked.Increment(ref changes);

        host.MakeWay(new ModelRef("z-image-turbo", DrawingParts.Decoder));
        Assert.IsFalse(provider.IsMakingWay, "another model made way: its hold is not told");

        var away = NextChangeAsync(provider);
        host.MakeWay(Chat);
        await away;
        Assert.IsTrue(provider.IsMakingWay, "the host says its held part made way");

        var back = NextChangeAsync(provider);
        host.ComeBack(Chat);
        await back;
        Assert.IsFalse(provider.IsMakingWay);
        Assert.AreEqual(2, changes, "each change is told, so the conversation can pause and take up listening again");
    }

    [TestMethod]
    public async Task CoolingDown_LetsTheHoldGo()
    {
        var host     = new FakeAiHost();
        var provider = Provider(new FakeModelStore(Gemma.Files), host);
        await provider.WarmupAsync();
        Assert.AreEqual(1, host.Holds.Count);

        await provider.CooldownAsync();

        Assert.AreEqual(0, host.Holds.Count, "the host unloads what nobody holds");
    }

    [TestMethod]
    public void AReply_IsSampledForWhetherItReasons_AndASeedMakesItRepeatable()
    {
        var qwen = OwnedModels.All.Single(m => m.Id == "qwen-3.5-9b");
        var before = Environment.GetEnvironmentVariable(OwnedLlmProvider.SeedVariable);
        try
        {
            Environment.SetEnvironmentVariable(OwnedLlmProvider.SeedVariable, null);
            Assert.AreEqual(0.7f, OwnedLlmProvider.SamplingOf(qwen, thinks: false)!.Temperature);
            Assert.AreEqual(1.0f, OwnedLlmProvider.SamplingOf(qwen, thinks: true)!.Temperature);
            Assert.IsNull(OwnedLlmProvider.SamplingOf(qwen, thinks: true)!.Seed, "a different draw each time");

            Environment.SetEnvironmentVariable(OwnedLlmProvider.SeedVariable, "7");
            Assert.AreEqual(7u, OwnedLlmProvider.SamplingOf(qwen, thinks: true)!.Seed);
            Assert.IsNull(OwnedLlmProvider.SamplingOf(OwnedModels.All.Single(m => m.Id == "phi-4"), thinks: true));

            Environment.SetEnvironmentVariable(OwnedLlmProvider.GreedyVariable, "1");
            Assert.IsNull(OwnedLlmProvider.SamplingOf(qwen, thinks: true), "tests of the app's own paths take the likeliest token");
        }
        finally
        {
            Environment.SetEnvironmentVariable(OwnedLlmProvider.SeedVariable, before);
            Environment.SetEnvironmentVariable(OwnedLlmProvider.GreedyVariable, null);
        }
    }
}
