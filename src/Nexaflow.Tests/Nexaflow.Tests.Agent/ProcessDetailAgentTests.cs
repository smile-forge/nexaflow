using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

using Nexaflow.Features.Processes.ViewModels;
using Nexaflow.Tests.Features.Processes;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on one process's details, over made-up processes (<see cref="SampleProcesses"/>): what the model is told of it, and the
/// search of the list on screen — all the page offers. It has no tool that acts, and no test reads an open handle, which is an
/// elevated run.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("processes-ai-context-detail")]
public class ProcessDetailAgentTests
{
    private static void OnUi(PageSample sample, Func<OpenedPage, Task> body) => AgentTest.OnUi(sample, body);

    private static ProcessDetailViewModel Model(OpenedPage page) => (ProcessDetailViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("context:ProcessDetail")]
    public void TheModelIsToldWhatTheProcessIs() => OnUi(PageSamples.ProcessDetail(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A worker."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, $"Process contoso-worker.exe (PID {SampleProcesses.Worker}) — Contoso background worker.");
        StringAssert.Contains(told, @"Path: C:\Contoso\contoso-worker.exe.");
        CollectionAssert.IsSubsetOf(new[] { "kill_this_process" }, page.Tools.Select(tool => tool.Name).ToArray());
                Assert.IsFalse(page.Tools.Any(tool => tool.Name == "kill_process"), "the page acts on its own process only, never another");
    });

    [TestMethod]
    [AgentCovers("context:ProcessDetail")]
    public void TheModelIsToldWhenTheProcessHasGone() => OnUi(PageSamples.ProcessDetail(new FakeProcessSource()), page =>
    {
        Assert.AreEqual($"Process {SampleProcesses.Worker} has exited.", page.Context);
        return Task.CompletedTask;
    });

    [TestMethod]
    [AgentCovers("context:ProcessDetail")]
    public void TheModelIsToldWhenTheProcessCouldNotBeRead() => OnUi(PageSamples.ProcessDetail(new UnreadableProcesses()), page =>
    {
        Assert.AreEqual($"Process {SampleProcesses.Worker} could not be read.", page.Context);
        return Task.CompletedTask;
    });

    [TestMethod]
    [AgentCovers("tool:ProcessDetail/search_page")]
    [CoversNode("processes-detail-search")]
    public void SearchPage_LooksInTheListOnScreen_AndSaysWhenTheTabHasNone() => OnUi(PageSamples.ProcessDetail(), async page =>
    {
        var onGeneral = await page.CalledAsync("search_page", new JsonObject { ["query"] = "contoso-net" });

        onGeneral.AssertCalledOnce("search_page");
        Assert.IsFalse(onGeneral.AnswerToStep(0).Contains("id="), "the General tab lists nothing");

        Model(page).SelectedSection = "Modules";
        var onModules = await page.CalledAsync("search_page", new JsonObject { ["query"] = "contoso-net" });

        StringAssert.Contains(onModules.AnswerToStep(0), "id=contoso-net.dll|");
        Assert.AreEqual(2, Model(page).ShownModules.Count, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:ProcessDetail/show_search_results")]
    [CoversNode("processes-detail-search")]
    public void ShowSearchResults_NarrowsTheModulesToTheOnesChosen() => OnUi(PageSamples.ProcessDetail(), async page =>
    {
        Model(page).SelectedSection = "Modules";
        var chosen = JsonSerializer.Serialize(new { ids = new[] { @"contoso-net.dll|C:\Contoso\contoso-net.dll" } });
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"contoso*"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", chosen),
            _ => "Done.",
        }, "search_page", "show_search_results");

        await page.AskAsync("Show me the network module.", model);

        CollectionAssert.AreEqual(new[] { "contoso-net.dll" }, Model(page).ShownModules.Select(module => module.Name).ToArray());
    });

    [TestMethod]
    [AgentCovers("context:ProcessDetail")]
    [CoversNode("processes-ai-context-detail")]
    public void WhatThePageShowsLeavesTheMachine_OnlyIfThePersonSaysSo() => AgentTest.OnUi(PageSamples.ProcessDetail(), page => page.AssertNothingLeavesUnreleasedAsync());

    // ── Acting on the one process, as its page's buttons do ─────────────────────

    private static Process StartChild() => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /q /c pause")
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
    }) ?? throw new AssertFailedException("The child to act on did not start.");

    /// <summary>Made-up details for a real child of the test's own, which the page then shows as a process it can act on.</summary>
    private static FakeProcessSource ReadingOf(Process child, bool modulesDenied = false)
    {
        var source = SampleProcesses.Running();
        source.DetailFunc = pid => SampleProcesses.WorkerDetail() with { Pid = pid, Name = "agent-child.exe", ModulesDenied = modulesDenied };
        return source;
    }

    private static void EndWith(Process child)
    {
        if (!child.HasExited) child.Kill();
        child.WaitForExit();
        child.Dispose();
    }

    [TestMethod]
    [AgentCovers("tool:ProcessDetail/refresh_process")]
    [AgentCovers("action:Processes/ProcessDetail_Refresh")]
    [CoversNode("processes-ai-act-refresh-process")]
    public void RefreshProcess_ReadsAtOnce_AsTheRefreshButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand = await OpenedPage.OpenAsync(PageSamples.ProcessDetail());
        using var byTool = await OpenedPage.OpenAsync(PageSamples.ProcessDetail());
        foreach (var page in new[] { byHand, byTool }) Model(page).AutoRefreshEnabled = false;

        byHand.Press("ProcessDetail_Refresh");
        var run = await byTool.CalledAsync("refresh_process");

        run.AssertCalledOnce("refresh_process");
        Assert.AreEqual(0, run.Approver.BatchRequests, "reading again changes nothing");
        StringAssert.Contains(run.AnswerToStep(0), "contoso-worker.exe");
        byHand.Settle();
        Assert.AreEqual(byHand.Context, byTool.Context);
    });

    [TestMethod]
    [AgentCovers("tool:ProcessDetail/kill_this_process")]
    [AgentCovers("action:Processes/ProcessDetail_Kill")]
    [CoversNode("processes-ai-act-kill-this-process")]
    public void KillThisProcess_AsksFirst_AndEndsWhatTheKillButtonEnds() => UiTurns.OnUi(async () =>
    {
        using var forHand = StartChild();
        using var forTool = StartChild();
        try
        {
            using var byHand = await OpenedPage.OpenAsync(PageSamples.ProcessDetail(ReadingOf(forHand), pid: forHand.Id));
            using var byTool = await OpenedPage.OpenAsync(PageSamples.ProcessDetail(ReadingOf(forTool), pid: forTool.Id));

            byHand.Press("ProcessDetail_Kill");
            Assert.IsTrue(forHand.WaitForExit(10_000), "the button, once the person says yes, ends the process");

            var answer = await byTool.AskedFirstAsync("kill_this_process", null, () => !forTool.HasExited);

            StringAssert.Contains(answer, forTool.Id.ToString());
            Assert.IsTrue(forTool.WaitForExit(10_000), "the process the page is about has ended");
        }
        finally { EndWith(forHand); EndWith(forTool); }
    });

    [TestMethod]
    [AgentCovers("tool:ProcessDetail/set_this_process_priority")]
    [AgentCovers("action:Processes/ProcessDetail_Priority")]
    [CoversNode("processes-ai-act-set-this-process-priority")]
    public void SetThisProcessPriority_AsksFirst_AndSetsWhatThePriorityListSets() => UiTurns.OnUi(async () =>
    {
        using var forHand = StartChild();
        using var forTool = StartChild();
        try
        {
            using var byHand = await OpenedPage.OpenAsync(PageSamples.ProcessDetail(ReadingOf(forHand), pid: forHand.Id));
            using var byTool = await OpenedPage.OpenAsync(PageSamples.ProcessDetail(ReadingOf(forTool), pid: forTool.Id));
            var before = forTool.PriorityClass;

            byHand.Pick("ProcessDetail_Priority", Model(byHand).PriorityChoices.Single(choice => choice.Value == "Idle"));
            await byHand.SettleUntilAsync(() => { forHand.Refresh(); return forHand.PriorityClass == ProcessPriorityClass.Idle; }, "the list sets the priority picked");

            var declined = await byTool.CalledAsync("set_this_process_priority", new JsonObject { ["priority"] = "Idle" }, approver: AgentTest.Declining());
            forTool.Refresh();
            Assert.AreEqual(1, declined.Approver.BatchRequests);
            Assert.AreEqual(before, forTool.PriorityClass, "what was declined is not done");

            var run = await byTool.CalledAsync("set_this_process_priority", new JsonObject { ["priority"] = "Idle" });
            forTool.Refresh();
            run.AssertCalledOnce("set_this_process_priority");
            Assert.AreEqual(ProcessPriorityClass.Idle, forTool.PriorityClass);
            Assert.AreEqual(forHand.PriorityClass, forTool.PriorityClass);
        }
        finally { EndWith(forHand); EndWith(forTool); }
    });

    [TestMethod]
    [AgentCovers("tool:ProcessDetail/load_handles")]
    [AgentCovers("action:Processes/ProcessDetail_LoadHandles")]
    [AgentCovers("action:Processes/ProcessDetail_LoadModulesAdmin")]
    [AgentCovers("action:Processes/ProcessDetail_ReloadHandles")]
    [CoversNode("processes-ai-act-load-handles")]
    public void LoadHandles_AsksFirst_AndMakesTheElevatedRunTheHandlesButtonMakes() => UiTurns.OnUi(async () =>
    {
        static Nexaflow.Elevation.Contracts.ElevatedResult Inspected(Nexaflow.Elevation.Contracts.ElevatedRequest request)
        {
            var done = Nexaflow.Elevation.Contracts.ElevatedOperationResult.Ok(Nexaflow.Elevation.Contracts.ElevatedOps.ProcessInspect, "Inspected.");
            done.Data["handles"] = JsonSerializer.Serialize(new[] { new { Type = "File", Name = @"C:\Contoso\queue.dat", HandleValue = "0x4C", Access = "0x12019F" } });
            return Nexaflow.Elevation.Contracts.ElevatedResult.FromOperations([done]);
        }
        var handShell = new DoubledShell { Elevates = Inspected };
        var toolShell = new DoubledShell { Elevates = Inspected };
        var denied = SampleProcesses.Running();
        denied.DetailFunc = pid => SampleProcesses.WorkerDetail() with { ModulesDenied = true };
        using var byHand = await OpenedPage.OpenAsync(PageSamples.ProcessDetail(denied, handShell));
        using var byTool = await OpenedPage.OpenAsync(PageSamples.ProcessDetail(denied, toolShell));
        Model(byHand).SelectedSection = "Modules";
        byHand.Settle();

        byHand.Press("ProcessDetail_LoadModulesAdmin");
        await byHand.SettleUntilAsync(() => Model(byHand).HandlesLoaded, "the button reads the handles through an elevated run");

        var answer = await byTool.AskedFirstAsync("load_handles", null, () => toolShell.Elevations.Count == 0);

        StringAssert.Contains(answer, @"C:\Contoso\queue.dat");
        Assert.IsTrue(Model(byTool).HandlesLoaded);
        Assert.AreEqual(handShell.Elevations.Single().Operations.Single().Op, toolShell.Elevations.Single().Operations.Single().Op);
        CollectionAssert.AreEqual(Model(byHand).Handles.Select(h => h.RowText).ToArray(), Model(byTool).Handles.Select(h => h.RowText).ToArray());
    });
}
