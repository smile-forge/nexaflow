using System.Text.Json.Nodes;
using NSubstitute;
using Nexaflow.Features.AIChat;
using Nexaflow.Features.AIChat.Model;
using Nexaflow.Features.AIChat.ViewModels.Timeline;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Markdown.Editing;
using Nexaflow.Tests.Fixtures;
using Page = Nexaflow.Features.Common.Page;

namespace Nexaflow.Tests.Features.AIChat;

/// <summary>
/// What a conversation is to the model, apart from any view of it: what a text is reckoned to cost, what stands in for older messages and
/// when they are condensed, the prompt built within its budget, the pinned pages' tools put together, the analysis read back from a model's
/// reply, the browser's date ranges, and the reply being written growing one document.
/// </summary>
[TestClass]
[TestCategory("Unit")]
public class ConversationModelTests
{
    private static ConversationMessage Said(string text, bool user) => new() { Text = text, IsUser = user, Timestamp = DateTime.Now };

    /// <summary>About 130 tokens of one word.</summary>
    private static string Words(string word) => string.Join(' ', Enumerable.Repeat(word, 120));

    [TestMethod]
    [CoversNode("aichat-token-footer")]
    public void AText_IsReckonedAtElevenTokensForEveryTenWords()
    {
        Assert.AreEqual(0, TokenEstimate.Words(null));
        Assert.AreEqual(3, TokenEstimate.Words("  one\ttwo\n three  "), "a word is a run of anything but white space");
        Assert.AreEqual(11, TokenEstimate.Of(string.Join(' ', Enumerable.Repeat("w", 10))));
    }

    [TestMethod]
    [CoversNode("aichat-history-resume")]
    public void AnOutgrownSession_CondensesAllButTheNewestExchange_StartingAtAMessageOfTheUsers()
    {
        var memory   = new ConversationMemory();
        var messages = new[] { Said(Words("a"), true), Said(Words("b"), false), Said(Words("c"), true), Said(Words("d"), false) };

        Assert.IsNull(memory.Outgrown(messages, window: 10_000), "it still fits");

        var span = memory.Outgrown(messages, window: 400);
        Assert.AreEqual(new CondenseSpan(0, 2), span, "the older exchange goes; the newest is kept from its question");

        memory.Condensed("notes", span!.Value.Keep);
        Assert.AreEqual(2, memory.ReplayFrom(messages.Length), "what the notes stand in for is not replayed");
    }

    [TestMethod]
    [CoversNode("aichat-history-resume")]
    public void ARewindBeforeWhatStandsInForMessages_LetsItGo()
    {
        var memory = new ConversationMemory();
        memory.Resume(new ConversationAnalysis { Summary = "s", AnalyzedMessageCount = 6 });
        memory.Condensed("notes", 8);

        memory.Truncated(remaining: 7);

        Assert.IsNull(memory.SessionNotes, "the notes covered messages now gone");
        Assert.IsNotNull(memory.Analysis, "the analysis covers only what is still there");
        Assert.AreEqual(6, memory.ReplayFrom(7));

        memory.Truncated(remaining: 3);
        Assert.IsNull(memory.Analysis);
        Assert.AreEqual(0, memory.ReplayFrom(3));
    }

    [TestMethod]
    [CoversNode("aichat-ai-context-conversation")]
    public void ThePrompt_PutsTheAnalysisInPlaceOfWhatItCovers_AndSaysWhenOlderMessagesWereLeftOut()
    {
        var memory = new ConversationMemory();
        memory.Resume(new ConversationAnalysis { Summary = "Talked about retries.", Topic = "Retries", AnalyzedMessageCount = 2 });
        var messages = new[] { Said("old question", true), Said("old answer", false), Said(Words("x"), true), Said(Words("y"), false) };

        var prompt = ConversationPrompt.Build([], [], messages, memory, contextWindow: 200, new SecurityContextNames());

        StringAssert.Contains(prompt, "[Prior conversation analysis]");
        StringAssert.Contains(prompt, "Summary: Talked about retries.");
        Assert.IsFalse(prompt.Contains("old question"), "the analysis stands in for what it covers");
        StringAssert.Contains(prompt, "(earlier messages omitted — context budget)");
        StringAssert.Contains(prompt, "Assistant: y", "the newest message is always kept");
    }

    private sealed class ScopedVm(string scope, params IClientTool[] tools) : IPageViewModel
    {
        public string GetContext() => $"listing of {scope}";
        public string? GetSecurityContext() => scope;
        public IReadOnlyList<IClientTool> GetClientTools() => tools;
    }

    private static IClientTool Tool(string name)
    {
        var tool = Substitute.For<IClientTool>();
        tool.Name.Returns(name);
        tool.Description.Returns($"{name} does its thing.");
        tool.Parameters.Returns([]);
        return tool;
    }

    private static Page Pinned(string scope, params IClientTool[] tools)
    {
        var page = new Page { PageKind = "Folder", Title = scope, ViewModelFactory = () => new ScopedVm(scope, tools) };
        page.GetOrCreateViewModel();
        return page;
    }

    [TestMethod]
    [CoversNode("aichat-tool-union")]
    public async Task ATool_FromTwoSecurityContexts_IsOfferedOnce_AndActsInTheOneNamed()
    {
        var inC = Tool("read_file");
        var inD = Tool("read_file");
        inD.InvokeAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(ToolResult.Ok("read from D")));
        var names  = new SecurityContextNames();
        var pinned = new[] { Pinned(@"C:\work", inC, Tool("list")), Pinned(@"D:\data", inD) };

        var union = PinnedToolUnion.Of(pinned, names);

        CollectionAssert.AreEquivalent(new[] { "read_file", "list" }, union.Select(t => t.Name).ToArray());
        var read = union.Single(t => t.Name == "read_file");
        StringAssert.Contains(read.Description, "\"context-2\" = D:\\data");
        var result = await read.InvokeAsync(new JsonObject { ["security_context"] = "context-2" }, CancellationToken.None);
        Assert.AreEqual("read from D", result.Summary);

        var prompt = ConversationPrompt.Build(pinned, [], [], new ConversationMemory(), null, names);
        StringAssert.Contains(prompt, "security context: context-2 (scope: D:\\data)", "the listing is labelled with the handle the tool routes by");
    }

    [TestMethod]
    [CoversNode("aichat-analysis")]
    public void AModelsAnalysis_IsReadThroughTheFencesAroundIt()
    {
        var analysis = ConversationAnalysisStore.ParseReply("Here it is:\n```json\n{\"summary\":\"S\",\"keyDecisionPoints\":[\"K\"]}\n```");

        Assert.AreEqual("S", analysis?.Summary);
        CollectionAssert.AreEqual(new[] { "K" }, analysis!.KeyDecisionPoints);
        Assert.IsNull(ConversationAnalysisStore.ParseReply("no json here"));
        Assert.IsNull(ConversationAnalysisStore.ParseReply("{ not json }"));
    }

    [TestMethod]
    [CoversNode("aichat-browser-filter")]
    public void TheDateRanges_CutOffWhereTheySay()
    {
        var now = new DateTime(2026, 12, 8, 15, 30, 0);

        Assert.AreEqual(new DateTime(2026, 12, 8), ConversationDateFilter.Cutoff(ConversationDateFilter.Today, now));
        Assert.AreEqual(now.AddDays(-7), ConversationDateFilter.Cutoff(ConversationDateFilter.Last7Days, now));
        Assert.AreEqual(new DateTime(2026, 12, 1), ConversationDateFilter.Cutoff(ConversationDateFilter.ThisMonth, now));
        Assert.AreEqual(new DateTime(2026, 1, 1), ConversationDateFilter.Cutoff(ConversationDateFilter.ThisYear, now));
        Assert.AreEqual(now.AddDays(-7), ConversationDateFilter.Cutoff("not a range", now), "an unknown id is the default range");
    }

    [TestMethod]
    [CoversNode("aichat-thread")]
    public void AReplyBeingWritten_GrowsItsDocument_AndIsShownWholeWhenItStartsOver()
    {
        var draft = new TimelineReplyDraft();
        var kinds = new List<ContentChangeKind>();
        draft.Document.Changed += (_, change) => kinds.Add(change.Kind);

        draft.Text = "The build";
        draft.Text = "The build failed.";
        draft.Text = "Actually, it passed.";

        CollectionAssert.AreEqual(new[] { ContentChangeKind.Loaded, ContentChangeKind.Grown, ContentChangeKind.Loaded }, kinds);
        Assert.AreEqual("Actually, it passed.", draft.Document.ToString());
    }

    [TestMethod]
    [CoversNode("aichat-tool-union")]
    public void APinnedPageNothingDraws_OffersNoToolThatMeansTheScreen_ADrawnOneDoes()
    {
        var copy = Tool("copy_shown");
        copy.OnScreenOnly.Returns(true);
        var pinned = Pinned(@"C:\work", Tool("read_file"), copy);

        CollectionAssert.AreEqual(new[] { "read_file" }, PinnedToolUnion.Of([pinned], new SecurityContextNames()).Select(t => t.Name).ToArray());

        pinned.IsDrawn = true;
        CollectionAssert.AreEquivalent(new[] { "read_file", "copy_shown" }, PinnedToolUnion.Of([pinned], new SecurityContextNames()).Select(t => t.Name).ToArray());
    }
}
