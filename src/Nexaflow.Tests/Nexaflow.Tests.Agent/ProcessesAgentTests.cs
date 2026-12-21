using System.Diagnostics;
using System.Text.Json.Nodes;

using Nexaflow.Features.Processes.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the process list, over made-up processes (<see cref="SampleProcesses"/>): what the model is told of them and what
/// each read answers. The two tools that change a process do it to the real machine, so they are pointed only at a child the test
/// starts itself — a command prompt waiting for a key — listed among the made-up ones, and ended whatever the test comes to.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("processes-ai-act")]
public class ProcessesAgentTests
{
    private const string ChildName = "agent-child.exe";

    private static void OnUi(PageSample sample, Func<OpenedPage, Task> body) => AgentTest.OnUi(sample, body);

    private static ProcessesViewModel Model(OpenedPage page) => (ProcessesViewModel)page.ViewModel;

    private static Process StartChild() => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /q /c pause")
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
    }) ?? throw new AssertFailedException("The child to act on did not start.");

    /// <summary>The page over the made-up processes and a child of the test's own, which is gone when the test is.</summary>
    private static void OnUiWithAChild(string name, Func<OpenedPage, Process, Task> body)
    {
        using var child = StartChild();
        try
        {
            var source = SampleProcesses.Running(SampleProcesses.Sample(child.Id, name, 0, 1_000_000));
            OnUi(PageSamples.Processes(source), page => body(page, child));
        }
        finally
        {
            if (!child.HasExited) child.Kill();
            child.WaitForExit();
        }
    }

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Processes")]
    [CoversNode("processes-ai-context-list")]
    public void TheModelIsToldHowManyRunAndWhatIsBusiest() => OnUi(PageSamples.Processes(), async page =>
    {
        var asked = await page.AskAsync("What is running?", ModelPlays.Answering("Three things."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "3 processes running");
        StringAssert.Contains(told, "Top CPU: contoso-worker.exe (");
        StringAssert.Contains(told, "Top memory: fabrikam-indexer.exe (");
    });

    [TestMethod]
    [AgentCovers("context:Processes")]
    [CoversNode("processes-ai-context-list")]
    public void TheModelIsToldTheProcessesCouldNotBeRead() => OnUi(PageSamples.Processes(new UnreadableProcesses()), page =>
    {
        StringAssert.Contains(page.Context, "could not be read");
        return Task.CompletedTask;
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Processes/list_processes")]
    [CoversNode("processes-ai-act-list-processes")]
    public void ListProcesses_SortsCutsAndFilters() => OnUi(PageSamples.Processes(), async page =>
    {
        var run = await page.CalledAsync("list_processes", new JsonObject { ["sort_by"] = "memory", ["top"] = 2 });

        run.AssertCalledOnce("list_processes");
        var answer = run.AnswerToStep(0);
        Assert.IsTrue(answer.IndexOf("fabrikam-indexer.exe", StringComparison.Ordinal) < answer.IndexOf("contoso-worker.exe", StringComparison.Ordinal));
        Assert.IsFalse(answer.Contains("contoso-shell.exe"), "the third is past the two asked for");

        var filtered = await page.CalledAsync("list_processes", new JsonObject { ["filter"] = "fabrikam" });

        StringAssert.Contains(filtered.AnswerToStep(0), "fabrikam-indexer.exe");
        Assert.IsFalse(filtered.AnswerToStep(0).Contains("contoso-"));
    });

    [TestMethod]
    [AgentCovers("tool:Processes/get_top_consumers")]
    [CoversNode("processes-ai-act-get-top-consumers")]
    public void GetTopConsumers_NamesTheHeaviestOfTheKindAsked() => OnUi(PageSamples.Processes(), async page =>
    {
        var run = await page.CalledAsync("get_top_consumers", new JsonObject { ["metric"] = "memory", ["count"] = 1 });

        run.AssertCalledOnce("get_top_consumers");
        StringAssert.Contains(run.AnswerToStep(0), "Top 1 by memory");
        StringAssert.Contains(run.AnswerToStep(0), "fabrikam-indexer.exe");
        Assert.IsFalse(run.AnswerToStep(0).Contains("contoso-worker.exe"));
    });

    [TestMethod]
    [AgentCovers("tool:Processes/get_process_details")]
    [CoversNode("processes-ai-act-get-process-details")]
    public void GetProcessDetails_GivesWhatTheContextDoesNot() => OnUi(PageSamples.Processes(), async page =>
    {
        var run = await page.CalledAsync("get_process_details", new JsonObject { ["process"] = "contoso-worker" });

        run.AssertCalledOnce("get_process_details");
        StringAssert.Contains(run.AnswerToStep(0), "Command line: contoso-worker.exe --queue nightly");
        StringAssert.Contains(run.AnswerToStep(0), "Priority: Normal");

        var missing = await page.CalledAsync("get_process_details", new JsonObject { ["process"] = "northwind.exe" });

        StringAssert.Contains(missing.AnswerToStep(0), "No running process matches 'northwind.exe'.");
    });

    [TestMethod]
    [AgentCovers("tool:Processes/get_process_modules")]
    [CoversNode("processes-ai-act-get-process-modules")]
    public void GetProcessModules_ListsThem_AndSaysWhenTheProcessHasGone() => OnUi(PageSamples.Processes(), async page =>
    {
        var run = await page.CalledAsync("get_process_modules", new JsonObject { ["process"] = SampleProcesses.Worker.ToString() });

        run.AssertCalledOnce("get_process_modules");
        StringAssert.Contains(run.AnswerToStep(0), "contoso-core.dll");
        StringAssert.Contains(run.AnswerToStep(0), "contoso-net.dll");

        var gone = await page.CalledAsync("get_process_modules", new JsonObject { ["process"] = SampleProcesses.Indexer.ToString() });

        StringAssert.Contains(gone.AnswerToStep(0), "is no longer running");
    });

    [TestMethod]
    [AgentCovers("tool:Processes/get_process_tree")]
    [CoversNode("processes-ai-act-get-process-tree")]
    public void GetProcessTree_IndentsWhatAProcessStartedUnderIt() => OnUi(PageSamples.Processes(), async page =>
    {
        var run = await page.CalledAsync("get_process_tree", new JsonObject { ["process"] = "contoso-shell.exe" });

        run.AssertCalledOnce("get_process_tree");
        StringAssert.Contains(run.AnswerToStep(0), $"  contoso-worker.exe (PID {SampleProcesses.Worker})");
        Assert.IsFalse(run.AnswerToStep(0).Contains("fabrikam"), "only the tree under the one asked for");
    });

    // ── Acting, on a child of the test's own ──────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Processes/kill_process")]
    [CoversNode("processes-ai-act-kill-process")]
    public void KillProcess_AsksFirst_AndEndsTheProcessNamed() => OnUiWithAChild(ChildName, async (page, child) =>
    {
        var declined = await page.CalledAsync("kill_process", new JsonObject { ["process"] = child.Id.ToString() },
                                              approver: AgentTest.Declining());

        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.IsFalse(child.HasExited, "what was declined is not done");

        var run = await page.CalledAsync("kill_process", new JsonObject { ["process"] = child.Id.ToString() });

        run.AssertCalledOnce("kill_process");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        StringAssert.Contains(run.AnswerToStep(0), $"Terminated {ChildName} (PID {child.Id}).");
        Assert.IsTrue(child.WaitForExit(10_000), "the process named has ended");
    });

    [TestMethod]
    [AgentCovers("tool:Processes/kill_process")]
    [CoversNode("processes-ai-act-kill-process")]
    public void KillProcess_GivenAnIdThatHasGone_ActsOnNothingElse() => OnUiWithAChild("agent-job-1000000009.exe", async (page, child) =>
    {
        var run = await page.CalledAsync("kill_process", new JsonObject { ["process"] = "1000000009" });

        StringAssert.Contains(run.AnswerToStep(0), "No running process matches '1000000009'.");
        Assert.IsFalse(child.HasExited, "a name holding the number is not the process of that id");
    });

    [TestMethod]
    [AgentCovers("tool:Processes/set_process_priority")]
    [CoversNode("processes-ai-act-set-process-priority")]
    public void SetProcessPriority_AsksFirst_SetsIt_AndRefusesWhatNamesNoClass() => OnUiWithAChild(ChildName, async (page, child) =>
    {
        var before = child.PriorityClass;
        JsonObject To(string priority) => new() { ["process"] = child.Id.ToString(), ["priority"] = priority };

        var declined = await page.CalledAsync("set_process_priority", To("Idle"), approver: AgentTest.Declining());
        child.Refresh();
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.AreEqual(before, child.PriorityClass);

        var numbered = await page.CalledAsync("set_process_priority", To("3"));
        child.Refresh();
        StringAssert.Contains(numbered.AnswerToStep(0), "Unknown priority class '3'.");
        var refused = await page.Tools.Single(tool => tool.Name == "set_process_priority").InvokeAsync(To("3"), CancellationToken.None);
        Assert.IsTrue(refused.IsError, "a change that was not made is answered as an error");
        Assert.AreEqual(before, child.PriorityClass);

        var run = await page.CalledAsync("set_process_priority", To("Idle"));
        child.Refresh();
        run.AssertCalledOnce("set_process_priority");
        StringAssert.Contains(run.AnswerToStep(0), $"Set {ChildName} (PID {child.Id}) priority to Idle.");
        Assert.AreEqual(ProcessPriorityClass.Idle, child.PriorityClass);
    });

    // ── Searching ─────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Processes/search_page")]
    [CoversNode("processes-search")]
    public void SearchPage_FindsByNameAndCompany_AndLeavesTheListAlone() => OnUi(PageSamples.Processes(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "Fabrikam" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), $"id={SampleProcesses.Indexer}");
        Assert.AreEqual("", Model(page).FilterText, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:Processes/show_search_results")]
    [CoversNode("processes-search")]
    public void ShowSearchResults_NarrowsTheListToTheOnesChosen() => OnUi(PageSamples.Processes(), async page =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"contoso*"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", $$"""{"ids":["{{SampleProcesses.Worker}}"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        await page.AskAsync("Show me the worker.", model);

        CollectionAssert.AreEqual(new[] { SampleProcesses.Worker }, Model(page).Rows.Select(row => row.Pid).ToArray());
    });

    [TestMethod]
    [AgentCovers("context:Processes")]
    [CoversNode("processes-ai-context-list")]
    public void WhatThePageShowsLeavesTheMachine_OnlyIfThePersonSaysSo() => AgentTest.OnUi(PageSamples.Processes(), page => page.AssertNothingLeavesUnreleasedAsync());

    // ── Sampling again, as the refresh button does ──────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Processes/refresh_processes")]
    [AgentCovers("action:Processes/Proc_Refresh")]
    [CoversNode("processes-ai-act-refresh-processes")]
    public void RefreshProcesses_SamplesAtOnce_AsTheRefreshButtonDoes() => UiTurns.OnUi(async () =>
    {
        var handSource = SampleProcesses.Running();
        var toolSource = SampleProcesses.Running();
        using var byHand = await OpenedPage.OpenAsync(PageSamples.Processes(handSource));
        using var byTool = await OpenedPage.OpenAsync(PageSamples.Processes(toolSource));
        foreach (var page in new[] { byHand, byTool }) Model(page).AutoRefreshEnabled = false;

        var arrival = SampleProcesses.Sample(1_000_000_009, "contoso-new.exe", 1, 1_000);
        handSource.Next = SampleProcesses.Running(arrival).Next;
        toolSource.Next = SampleProcesses.Running(arrival).Next;

        byHand.Press("Proc_Refresh");
        await byHand.SettleUntilAsync(() => Model(byHand).Rows.Any(row => row.Pid == arrival.Pid), "the button samples again");

        var run = await byTool.CalledAsync("refresh_processes");

        run.AssertCalledOnce("refresh_processes");
        Assert.AreEqual(0, run.Approver.BatchRequests, "sampling again changes nothing");
        StringAssert.Contains(run.AnswerToStep(0), "4 processes running");
        CollectionAssert.AreEqual(Model(byHand).Rows.Select(row => row.Pid).ToArray(), Model(byTool).Rows.Select(row => row.Pid).ToArray());
    });
}
