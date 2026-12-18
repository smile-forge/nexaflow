using System.Text.Json.Nodes;

using Nexaflow.Features.AIChat.ViewModels;
using Nexaflow.Features.Common;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the browser of saved conversations and on a conversation, over conversations of the test's own saved in a
/// workspace of its own, and the browser's buttons beside opening the same page.
/// </summary>
[TestClass]
[DoNotParallelize]
public class ChatAgentTests
{
    private static async Task<ConversationRecord> SavedAsync(WorkspaceRuntime runtime, string title, string said, int daysAgo = 0,
                                                             params ContextRef[] pinned)
    {
        var when   = DateTime.Now.AddDays(-daysAgo);
        var record = new ConversationRecord
        {
            Title     = title,
            StartedAt = when,
            Messages  = [new ConversationMessage { Text = said, IsUser = true, Timestamp = when }],
            Context   = [.. pinned],
        };
        await runtime.AiService.SaveConversationAsync(record);
        return record;
    }

    // ── The browser ──────────────────────────────────────────────────────────

    private sealed record Saved(ConversationRecord Bread, ConversationRecord Trip, ConversationRecord Old);

    private static void OnBrowser(Func<OpenedPage, FakeWindowHost, Saved, Task> body) => UiTurns.OnUi(async () =>
    {
        var (runtime, window) = AgentTest.Windowed();
        // A workspace with a model to talk to, as the browser's New conversation button needs to be there at all.
        AgentServices.Configured(runtime.AiService, ModelPlays.Answering("Done."));
        var saved = new Saved(await SavedAsync(runtime, "sourdough-starter", "How do I feed a sourdough starter?"),
                              await SavedAsync(runtime, "lisbon-weekend", "Plan a weekend in Lisbon."),
                              await SavedAsync(runtime, "rye-loaf", "A rye loaf with sourdough.", daysAgo: 10));
        using var page = await OpenedPage.OpenAsync(PageSamples.AiChat(), runtime);
        await body(page, window, saved);
    });

    private static AiChatViewModel Browser(OpenedPage page) => (AiChatViewModel)page.ViewModel;

    private static string[] Listed(OpenedPage page) => [.. Browser(page).Items.Select(row => row.Title).Order(StringComparer.Ordinal)];

    [TestMethod]
    [AgentCovers("context:AIChat")]
    [CoversNode("aichat-ai-context-browser")]
    public void TheModelIsToldHowManyConversationsAreListed() => OnBrowser(async (page, _, _) =>
    {
        var asked = await page.AskAsync("What have we talked about?", ModelPlays.Answering("Two things."));

        StringAssert.Contains(asked.Instructions(), page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(page.Context, "2 conversation(s)", "the ten-day-old one is outside the last week the page lists");
    });

    [TestMethod]
    [AgentCovers("tool:AIChat/search_page")]
    [CoversNode("aichat-search")]
    public void ASearch_AnswersTheConversationsThatSayIt_AndLeavesTheList() => OnBrowser(async (page, _, saved) =>
    {
        var answer = await page.AnsweredAsync("search_page", new JsonObject { ["query"] = "sourdough" });

        StringAssert.Contains(answer, "2 match(es)");
        StringAssert.Contains(answer, saved.Bread.Id);
        StringAssert.Contains(answer, saved.Old.Id, "a search looks past the dates the list is showing");
        CollectionAssert.AreEqual(new[] { "lisbon-weekend", "sourdough-starter" }, Listed(page));
    });

    [TestMethod]
    [AgentCovers("tool:AIChat/show_search_results")]
    [CoversNode("aichat-search")]
    public void ShowingResults_ListsTheConversationsChosen() => OnBrowser(async (page, _, saved) =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"sourdough"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", new JsonObject { ["ids"] = new JsonArray(saved.Old.Id) }.ToJsonString()),
            _ => "Done.",
        }, "search_page", "show_search_results");

        await page.AskAsync("Show me the rye one.", model);

        CollectionAssert.AreEqual(new[] { "rye-loaf" }, Listed(page));
    });

    /// <summary>The tab a button of the browser opens and the one open_page opens: each in a window of its own, over the same
    /// conversations.</summary>
    private static void Parity(Action<OpenedPage, Saved> press, Func<Saved, JsonObject> parameters)
    {
        Page? byHand = null, byTool = null;
        string? byHandId = null, byToolId = null;
        OnBrowser(async (page, window, saved) =>
        {
            press(page, saved);
            await page.SettleUntilAsync(() => window.Tabs.Count == 1, "the button opens a tab");
            (byHand, byHandId) = (window.Tabs[0], saved.Bread.Id);
        });
        OnBrowser(async (page, window, saved) =>
        {
            var run = await page.CalledAsync("open_page", new JsonObject { ["page_kind"] = "Conversation", ["params"] = parameters(saved) });
            run.AssertCalledOnce("open_page");
            await page.SettleUntilAsync(() => window.Tabs.Count == 1, "the tool opens a tab");
            (byTool, byToolId) = (window.Tabs[0], saved.Bread.Id);
        });

        Assert.AreEqual("Conversation", byHand!.PageKind);
        Assert.AreEqual(byHand.PageKind, byTool!.PageKind);
        // The conversations of the two runs have ids of their own: each tab names its run's.
        CollectionAssert.AreEqual(
            (byHand.PageParams ?? []).Select(p => $"{p.Key}={p.Value.Replace(byHandId!, "bread")}").ToArray(),
            (byTool.PageParams ?? []).Select(p => $"{p.Key}={p.Value.Replace(byToolId!, "bread")}").ToArray());
    }

    [TestMethod]
    [AgentCovers("action:AIChat/AiChat_NewConversation")]
    [CoversNode("aichat-ai-act")]
    public void NewConversation_OpensWhatOpenPageDoes() => Parity((page, _) => page.Press("AiChat_NewConversation"), _ => []);

    [TestMethod]
    [AgentCovers("action:AIChat/AiChat_OpenConversation")]
    [CoversNode("aichat-ai-act")]
    public void OpeningARow_OpensWhatOpenPageDoes() => Parity(
        (page, saved) => page.PressOnRow("AiChat_OpenConversation", row => row is ConversationRowViewModel chosen && chosen.Record.Id == saved.Bread.Id),
        saved => new JsonObject { ["conversationId"] = saved.Bread.Id });

    // ── A conversation ───────────────────────────────────────────────────────

    private static void OnConversation(Func<OpenedPage, Task> body, params ContextRef[] pinned) => UiTurns.OnUi(async () =>
    {
        var (runtime, _) = AgentTest.Windowed();
        var saved = await SavedAsync(runtime, "sourdough-starter", "How do I feed a sourdough starter?", pinned: pinned);
        using var page = await OpenedPage.OpenAsync(PageSamples.Conversation(saved.Id), runtime);
        await body(page);
    });

    private static ContextRef Product() =>
        new() { PageKind = "ProductManager", PageParams = new() { ["path"] = ProductFixture.Create() } };

    [TestMethod]
    [AgentCovers("context:Conversation")]
    [CoversNode("aichat-ai-context-conversation")]
    public void TheModelIsToldWhatHasBeenSaid_AndWhatThePinnedPagesHold() => OnConversation(async page =>
    {
        var asked = await page.AskAsync("Where were we?", ModelPlays.Answering("Feeding the starter."));

        StringAssert.Contains(asked.Instructions(), page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(page.Context, "How do I feed a sourdough starter?");
        StringAssert.Contains(page.Context, "Demo", "the product page pinned to the conversation says what it holds");
    }, Product());

    [TestMethod]
    [CoversNode("aichat-ai-act")]
    public void APinnedPagesTools_AreOfferedOnTheConversation() => OnConversation(async page =>
    {
        var answer = await page.AnsweredAsync("product_survey");

        StringAssert.Contains(answer, "Product 'Demo'");
    }, Product());

    [TestMethod]
    [AgentCovers("tool:Conversation/search_page")]
    [AgentCovers("tool:Conversation/show_search_results")]
    [CoversNode("aichat-conversation-search")]
    public void ASearchOfTheConversation_FindsWhatWasSaid_AndMarksWhatIsShown() => OnConversation(async page =>
    {
        var conversation = (ConversationViewModel)page.ViewModel;

        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"sourdough"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", """{"ids":["0"]}"""),   // the first of what the conversation shows
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Where did we talk about sourdough?", model);

        StringAssert.Contains(run.AnswerToStep(0), "1 match(es)");
        StringAssert.Contains(run.AnswerToStep(0), "How do I feed a sourdough starter?");
        Assert.AreEqual(1, conversation.SearchMatchCount, "the message is marked on the page");
    });

    [TestMethod]
    [AgentCovers("action:AIChat/AiChat_AnalysisOpenConversation")]
    [CoversNode("aichat-ai-act")]
    public void OpeningFromTheSummary_OpensWhatOpenPageDoes() => Parity(
        (page, saved) =>
        {
            Browser(page).ShowAnalysis(Browser(page).Items.Single(row => row.Record.Id == saved.Bread.Id));
            page.Settle();
            page.Press("AiChat_AnalysisOpenConversation");
        },
        saved => new JsonObject { ["conversationId"] = saved.Bread.Id });

    [TestMethod]
    [CoversNode("win-file-system-ai-act-file-pages")]
    public void APagePinnedToAConversation_ReadsItsFileWithNoViewToShowIt_AndOffersNoToolThatMeansTheScreen() => OnConversation(async page =>
    {
        var conversation = (Nexaflow.Features.AIChat.ViewModels.ConversationViewModel)page.ViewModel;
        var pinned       = conversation.ContextItems.Single().Page;

        await page.SettleUntilAsync(() => pinned.ViewModel?.IsContextReady == true, "the text page pinned to the conversation reads its file");

        Assert.IsFalse(pinned.IsDrawn, "nothing draws a page pinned only to a conversation");
        var tools = conversation.GetClientTools().Select(t => t.Name).ToList();
        CollectionAssert.Contains(tools, "read_lines");
        CollectionAssert.DoesNotContain(tools, "copy_visible_text", "nothing is on screen to copy");
    }, new ContextRef { PageKind = "Text", PageParams = new() { ["path"] = TestSampleData.Path("text", "long_lf.txt") } });
}
