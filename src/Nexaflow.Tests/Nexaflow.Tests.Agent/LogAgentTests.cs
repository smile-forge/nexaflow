using System.Text.Json.Nodes;

using Nexaflow.Features.Logs.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the log viewer, over a short structured log of the sample set: what the model is told of it, the tools that
/// read its lines and set what the page fades and colours, and the toolbar doing the same.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("log-viewer-ai")]
public class LogAgentTests
{
    private static void OnUi(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.Logs(), body);

    private static LogViewModel Model(OpenedPage page) => (LogViewModel)page.ViewModel;

    private static (bool, bool, bool, bool, bool) Highlighted(OpenedPage page)
    {
        var log = Model(page);
        return (log.HighlightFatal, log.HighlightError, log.HighlightWarning, log.HighlightInfo, log.HighlightDebug);
    }

    private static async Task<string> AnswerAsync(OpenedPage page, string tool, JsonObject? arguments = null)
    {
        var run = await page.CalledAsync(tool, arguments);
        run.AssertCalledOnce(tool);
        Assert.AreEqual(0, run.Approver.BatchRequests, $"{tool} runs without asking");
        return run.AnswerToStep(0);
    }

    [TestMethod]
    [AgentCovers("context:Logs")]
    [CoversNode("log-viewer-ai-context")]
    public void TheModelIsToldWhichLogItIsAndWhenItsLinesWereWritten() => OnUi(async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A log."));

        StringAssert.Contains(asked.Instructions(), page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(page.Context, "app_structured.log");
        Assert.IsFalse(page.Context.Contains("No timestamps"), "the log was read before the page was ready");
    });

    [TestMethod]
    [AgentCovers("context:Logs")]
    [CoversNode("log-viewer-ai-context")]
    public void ALogThatCannotBeRead_IsNotToldAsAnEmptyOne() => AgentTest.OnUi(
        new PageSample("Logs", new Dictionary<string, string> { ["path"] = Path.Combine(TestTemp.CreateSubdirectory("agent-log-").FullName, "gone.log") }),
        async page =>
        {
            StringAssert.Contains(page.Context, "could not be read");

            StringAssert.Contains(await AnswerAsync(page, "read_tail"), "could not be read");

            var search = await page.CalledAsync("search_page", new JsonObject { ["query"] = "disk" });
            StringAssert.Contains(search.AnswerToStep(0), "could not be read");
        });

    [TestMethod]
    [AgentCovers("tool:Logs/read_tail")]
    [CoversNode("log-viewer-ai-act-read-tail")]
    public void ReadTail_GivesTheLastLinesNumbered() => OnUi(async page =>
    {
        var answer = await AnswerAsync(page, "read_tail", new JsonObject { ["lines"] = 3 });

        StringAssert.Contains(answer, "Unrecoverable");
        Assert.IsFalse(answer.Contains("initialising"));
    });

    [TestMethod]
    [AgentCovers("tool:Logs/read_lines")]
    [CoversNode("log-viewer-ai-act-read-lines")]
    public void ReadLines_GivesTheRangeAsked() => OnUi(async page =>
    {
        var answer = await AnswerAsync(page, "read_lines", new JsonObject { ["start"] = "4", ["count"] = 2 });

        StringAssert.Contains(answer, "4: ");
        StringAssert.Contains(answer, "unreachable");
        StringAssert.Contains(answer, "failed after");
        Assert.IsFalse(answer.Contains("Falling back"));
    });

    [TestMethod]
    [AgentCovers("tool:Logs/read_selected_lines")]
    [CoversNode("log-viewer-ai-act-read-selected-lines")]
    public void ReadSelectedLines_GivesThoseTheUserPicked_OrSaysNoneAre() => OnUi(async page =>
    {
        StringAssert.Contains(await AnswerAsync(page, "read_selected_lines"), "has not selected");

        Model(page).ToggleLineSelection(5);
        var answer = await AnswerAsync(page, "read_selected_lines");

        StringAssert.Contains(answer, "5: ");
        StringAssert.Contains(answer, "failed after");
        Assert.IsFalse(answer.Contains("unreachable"));
    });

    [TestMethod]
    [AgentCovers("tool:Logs/set_regex_filter")]
    [CoversNode("log-viewer-ai-act-set-regex-filter")]
    public void SetRegexFilter_FadesByThePattern_AndSaysWhenItIsNone() => OnUi(async page =>
    {
        await AnswerAsync(page, "set_regex_filter", new JsonObject { ["pattern"] = "Provider" });

        Assert.AreEqual("Provider", Model(page).FilterRegex);
        StringAssert.Contains(page.Context, "regex filter /Provider/");

        StringAssert.Contains(await AnswerAsync(page, "set_regex_filter", new JsonObject { ["pattern"] = "(" }), "not a valid");
    });

    [TestMethod]
    [AgentCovers("tool:Logs/set_time_filter")]
    [CoversNode("log-viewer-ai-act-set-time-filter")]
    public void SetTimeFilter_SetsTheRangeGiven_AndClearsItWhenGivenNone() => OnUi(async page =>
    {
        await AnswerAsync(page, "set_time_filter", new JsonObject { ["start"] = "2026-06-01T10:00:00", ["end"] = "2026-07-01T11:30:00" });

        Assert.AreEqual(new DateTime(2026, 6, 1, 10, 0, 0), Model(page).FilterStart);
        Assert.AreEqual(new DateTime(2026, 7, 1, 11, 30, 0), Model(page).FilterEnd);

        await AnswerAsync(page, "set_time_filter");

        Assert.IsNull(Model(page).FilterStart);
        Assert.IsNull(Model(page).FilterEnd);
    });

    [TestMethod]
    [AgentCovers("tool:Logs/set_time_filter")]
    [CoversNode("log-viewer-ai-act-set-time-filter")]
    public void SetTimeFilter_OverALogWithNoTimes_SaysThereIsNothingToFilterBy()
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("agent-log-").FullName, "plain.log");
        File.WriteAllText(path, "started\nstopped\n");

        AgentTest.OnUi(new PageSample("Logs", new Dictionary<string, string> { ["path"] = path }), async page =>
        {
            var answer = await AnswerAsync(page, "set_time_filter", new JsonObject { ["start"] = "2026-06-01T10:00:00" });

            StringAssert.Contains(answer, "no timestamps");
            Assert.IsNull(Model(page).FilterStart);
        });
    }

    [TestMethod]
    [AgentCovers("tool:Logs/highlight_levels")]
    [CoversNode("log-viewer-ai-act-highlight-levels")]
    public void HighlightLevels_ColoursThoseNamed_AndChangesNothingForAnUnknownOne() => OnUi(async page =>
    {
        await AnswerAsync(page, "highlight_levels", new JsonObject { ["levels"] = "error,warning" });
        Assert.AreEqual((false, true, true, false, false), Highlighted(page));

        var unknown = await AnswerAsync(page, "highlight_levels", new JsonObject { ["levels"] = "severe" });

        StringAssert.Contains(unknown, "Unknown level(s) 'severe'");
        Assert.AreEqual((false, true, true, false, false), Highlighted(page));
    });

    [TestMethod]
    [AgentCovers("tool:Logs/set_tail_paused")]
    [CoversNode("log-viewer-ai-act-set-tail-paused")]
    public void SetTailPaused_PausesAndResumes() => OnUi(async page =>
    {
        await AnswerAsync(page, "set_tail_paused", new JsonObject { ["paused"] = true });
        Assert.IsTrue(Model(page).IsPaused);

        await AnswerAsync(page, "set_tail_paused", new JsonObject { ["paused"] = false });
        Assert.IsFalse(Model(page).IsPaused);
    });

    [TestMethod]
    [AgentCovers("tool:Logs/search_page")]
    [AgentCovers("tool:Logs/show_search_results")]
    [CoversNode("log-viewer-search")]
    public void ASearch_AnswersTheLinesFound_AndShowsThoseChosen() => OnUi(async page =>
    {
        string? found = null;
        var model = ModelPlays.Deciding((step, said) =>
        {
            if (step == 1) found = said;
            return step switch
            {
                0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"Provider"}"""),
                1 => ScriptedLlmProvider.ToolBlock("show_search_results", """{"ids":["4"]}"""),
                _ => "Done.",
            };
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me the failure.", model);

        StringAssert.Contains(run.AnswerToStep(0), "id=4");
        Assert.AreEqual(1, Model(page).SearchMatchCount);
    });

    // ── The same things, from the toolbar ─────────────────────────────────────

    [TestMethod]
    [AgentCovers("action:Logs/Log_HighlightFatal")]
    [AgentCovers("action:Logs/Log_HighlightError")]
    [AgentCovers("action:Logs/Log_HighlightWarning")]
    [AgentCovers("action:Logs/Log_HighlightInfo")]
    [AgentCovers("action:Logs/Log_HighlightDebug")]
    [CoversNode("log-viewer-level-highlight")]
    public void TheLevelToggles_ColourWhatTheHighlightToolColours() => OnUi(async page =>
    {
        await AnswerAsync(page, "highlight_levels");
        foreach (var level in new[] { "Fatal", "Error", "Warning", "Info", "Debug" }) page.Toggle($"Log_Highlight{level}");
        var pressed = Highlighted(page);

        await AnswerAsync(page, "highlight_levels");
        await AnswerAsync(page, "highlight_levels", new JsonObject { ["levels"] = "fatal,error,warning,info,debug" });

        Assert.AreEqual(pressed, Highlighted(page));
    });

    [TestMethod]
    [AgentCovers("action:Logs/Log_Pause")]
    [CoversNode("log-viewer-pause")]
    public void ThePauseToggle_PausesAsTheToolDoes() => OnUi(async page =>
    {
        page.Toggle("Log_Pause");
        Assert.IsTrue(Model(page).IsPaused);
        page.Toggle("Log_Pause");

        await AnswerAsync(page, "set_tail_paused", new JsonObject { ["paused"] = true });

        Assert.IsTrue(Model(page).IsPaused);
    });

    [TestMethod]
    [AgentCovers("action:Logs/Log_ClearFilter")]
    [CoversNode("log-viewer-filter-clear")]
    public void TheClearFilterButton_ClearsAsTheToolDoes() => OnUi(async page =>
    {
        await AnswerAsync(page, "set_regex_filter", new JsonObject { ["pattern"] = "Provider" });
        page.Settle();

        page.Press("Log_ClearFilter");

        Assert.AreEqual(string.Empty, Model(page).FilterRegex);
        Assert.IsFalse(page.Context.Contains("regex filter"));
    });

    [TestMethod]
    [AgentCovers("action:Logs/Log_ApplyTimeFilter")]
    [AgentCovers("action:Logs/Log_ClearTimeFilter")]
    [CoversNode("log-viewer-time-apply")]
    [CoversNode("log-viewer-time-clear")]
    public void TheTimeFilterButtons_DoWhatTheToolDoes() => OnUi(async page =>
    {
        var log = Model(page);
        log.FilterStartDate = new DateTime(2026, 6, 1);
        log.FilterStartTime = "10:00:00";
        page.Settle();
        page.Press("Log_ApplyTimeFilter");
        var pressed = log.FilterStart;
        page.Press("Log_ClearTimeFilter");
        Assert.IsNull(log.FilterStart);

        await AnswerAsync(page, "set_time_filter", new JsonObject { ["start"] = "2026-06-01T10:00:00" });

        Assert.AreEqual(pressed, log.FilterStart);
    });

    [TestMethod]
    [AgentCovers("tool:Logs/set_regex_filter")]
    [AgentCovers("action:Logs/Log_FilterRegex")]
    [CoversNode("log-viewer-ai-act-set-regex-filter")]
    public void SetRegexFilter_LeavesThePageAsTypingInTheFilterBoxDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Logs());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Logs());

        byHand.TypeInto("Log_FilterRegex", "Provider");
        await byAgent.CalledAsync("set_regex_filter", new JsonObject { ["pattern"] = "Provider" });

        Assert.AreEqual(Model(byHand).FilterRegex, Model(byAgent).FilterRegex);
        Assert.AreEqual(Model(byHand).IsFilterActive, Model(byAgent).IsFilterActive);
        Assert.IsTrue(Model(byAgent).IsFilterActive);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Logs/set_view_options")]
    [AgentCovers("action:Logs/Log_Follow")]
    [AgentCovers("action:Logs/Log_LineNumbers")]
    [CoversNode("log-viewer-ai-act-set-view-options")]
    public void SetViewOptions_LeavesThePageAsTheToolbarTogglesDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Logs());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Logs());

        byHand.Toggle("Log_Follow");
        byHand.Toggle("Log_LineNumbers");
        var run = await byAgent.CalledAsync("set_view_options", new JsonObject { ["follow"] = false, ["line_numbers"] = false });

        run.AssertCalledOnce("set_view_options");
        Assert.IsFalse(Model(byAgent).IsAutoScrolling);
        Assert.IsFalse(Model(byAgent).ShowLineNumbers);
        Assert.AreEqual(Model(byHand).IsAutoScrolling, Model(byAgent).IsAutoScrolling);
        Assert.AreEqual(Model(byHand).ShowLineNumbers, Model(byAgent).ShowLineNumbers);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Logs/highlight_term")]
    [AgentCovers("action:Logs/Log_HighlightTerm")]
    [CoversNode("log-viewer-ai-act-highlight-term")]
    public void HighlightTerm_LeavesThePageAsTypingInTheTermBoxDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Logs());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Logs());

        byHand.TypeInto("Log_HighlightTerm", "Provider");
        var run = await byAgent.CalledAsync("highlight_term", new JsonObject { ["term"] = "Provider" });

        run.AssertCalledOnce("highlight_term");
        Assert.AreEqual("Provider", Model(byAgent).CustomHighlightTerm);
        Assert.AreEqual(Model(byHand).CustomHighlightTerm, Model(byAgent).CustomHighlightTerm);
        Assert.AreEqual(byHand.Context, byAgent.Context);
        StringAssert.Contains(byAgent.Context, "term highlight \"Provider\"");

        await byAgent.CalledAsync("highlight_term");
        Assert.AreEqual(string.Empty, Model(byAgent).CustomHighlightTerm);
    });

    [TestMethod]
    [AgentCovers("tool:Logs/set_encoding")]
    [AgentCovers("action:Logs/Log_Encoding")]
    [CoversNode("log-viewer-ai-act-set-encoding")]
    public void SetEncoding_LeavesThePageAsTheSelectorDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Logs());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Logs());

        byHand.Pick("Log_Encoding", Model(byHand).AvailableEncodings.Single(option => option.Name == "Latin-1"));
        await byHand.SettleUntilAsync(() => byHand.Context.Contains("Encoding: Latin-1"), "the log is read again in the encoding picked");
        var run = await byAgent.CalledAsync("set_encoding", new JsonObject { ["encoding"] = "latin1" });

        run.AssertCalledOnce("set_encoding");
        Assert.AreEqual("Latin-1", Model(byAgent).SelectedEncoding.Name);
        Assert.AreEqual(Model(byHand).SelectedEncoding.Name, Model(byAgent).SelectedEncoding.Name);
        Assert.AreEqual(byHand.Context, byAgent.Context);
        StringAssert.Contains(byAgent.Context, "Encoding: Latin-1");

        var unknown = await byAgent.CalledAsync("set_encoding", new JsonObject { ["encoding"] = "klingon" });
        StringAssert.Contains(unknown.AnswerToStep(0), "Unknown encoding");
    });
}
