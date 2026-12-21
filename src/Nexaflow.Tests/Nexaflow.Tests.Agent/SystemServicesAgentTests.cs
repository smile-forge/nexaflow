using System.Text.Json.Nodes;

using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.SystemInfo.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the services page, over two made-up services (<see cref="FakeServices"/>). Every change a service tool makes is an
/// elevated run, which the test's shell records and answers (<see cref="DoubledShell"/>): no bridge is started and no service of
/// this computer is named.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("sysinfo-ai-act")]
public class SystemServicesAgentTests
{
    private static void OnUi(PageSample sample, Func<OpenedPage, Task> body) => AgentTest.OnUi(sample, body);

    /// <summary>The page over services that an elevated run really changes, and the shell that records each run.</summary>
    private static void OnUiElevating(Func<OpenedPage, DoubledShell, FakeServices, Task> body)
    {
        var services = new FakeServices();
        var shell = new DoubledShell { Elevates = services.Apply };
        OnUi(PageSamples.SystemServices(services, shell), page => body(page, shell, services));
    }

    private static JsonObject Named(string service) => new() { ["name"] = service };

    private static string Asked(ElevatedRequest request) =>
        string.Join(";", request.Operations.Select(op => op.Op + " " + string.Join(",", op.Args.OrderBy(a => a.Key).Select(a => $"{a.Key}={a.Value}"))));

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:SystemServices")]
    [CoversNode("sysinfo-ai-context-services")]
    public void TheModelIsToldHowManyServicesThereAreAndHowTheyStand() => OnUi(PageSamples.SystemServices(), async page =>
    {
        var asked = await page.AskAsync("How are the services?", ModelPlays.Answering("Fine."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "2 services — 1 running, 1 stopped, 1 automatic-start");
    });

    [TestMethod]
    [AgentCovers("context:SystemServices")]
    [CoversNode("sysinfo-ai-context-services")]
    public void TheModelIsToldTheServicesCouldNotBeRead() => OnUi(PageSamples.SystemServices(new FakeServices { Fails = true }), page =>
    {
        StringAssert.Contains(page.Context, "could not be read");
        return Task.CompletedTask;
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:SystemServices/get_services")]
    [CoversNode("sysinfo-ai-act-get-services")]
    public void GetServices_ListsThoseInTheStateAsked() => OnUi(PageSamples.SystemServices(), async page =>
    {
        var run = await page.CalledAsync("get_services", new JsonObject { ["state"] = "running" });

        run.AssertCalledOnce("get_services");
        StringAssert.Contains(run.AnswerToStep(0), "Contoso Sync Service (ContosoSync) — Running");
        Assert.IsFalse(run.AnswerToStep(0).Contains("Fabrikam"));
    });

    [TestMethod]
    [AgentCovers("tool:SystemServices/find_service")]
    [CoversNode("sysinfo-ai-act-find-service")]
    public void FindService_MatchesPartOfEitherName() => OnUi(PageSamples.SystemServices(), async page =>
    {
        var run = await page.CalledAsync("find_service", new JsonObject { ["query"] = "index" });

        run.AssertCalledOnce("find_service");
        StringAssert.Contains(run.AnswerToStep(0), "Fabrikam Indexer (FabrikamIndex) — Stopped, startup: Manual");
        Assert.IsFalse(run.AnswerToStep(0).Contains("Contoso"));
    });

    [TestMethod]
    [AgentCovers("tool:SystemServices/get_service")]
    [CoversNode("sysinfo-ai-act-get-service")]
    public void GetService_GivesWhatItIsFor() => OnUi(PageSamples.SystemServices(), async page =>
    {
        var run = await page.CalledAsync("get_service", Named("Contoso Sync Service"));

        run.AssertCalledOnce("get_service");
        StringAssert.Contains(run.AnswerToStep(0), "Description: Keeps the Contoso folders in step.");
        StringAssert.Contains(run.AnswerToStep(0), "Can pause/continue: True");
    });

    // ── Acting ────────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:SystemServices/start_service")]
    [CoversNode("sysinfo-ai-act-start-service")]
    public void StartService_IsOneElevatedRun_AndThePageShowsItRunning() => OnUiElevating(async (page, shell, _) =>
    {
        var run = await page.CalledAsync("start_service", Named("FabrikamIndex"));

        run.AssertCalledOnce("start_service");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        Assert.AreEqual($"{ElevatedOps.ServiceStart} {ElevatedArgs.ServiceName}=FabrikamIndex", Asked(shell.Elevations.Single()));
        StringAssert.Contains(run.AnswerToStep(0), "Done:");
        StringAssert.Contains(page.Context, "2 running, 0 stopped");
    });

    [TestMethod]
    [AgentCovers("tool:SystemServices/start_service")]
    [CoversNode("sysinfo-ai-act-start-service")]
    public void AServiceChange_DeclinedByThePerson_ElevatesNothing_AndADeclinedPromptIsSaid()
    {
        var shell = new DoubledShell();
        OnUi(PageSamples.SystemServices(shell: shell), async page =>
        {
            var declined = await page.CalledAsync("start_service", Named("FabrikamIndex"), approver: AgentTest.Declining());

            Assert.AreEqual(1, declined.Approver.BatchRequests);
            Assert.AreEqual(0, shell.Elevations.Count);

            var refused = await page.CalledAsync("start_service", Named("FabrikamIndex"));

            StringAssert.Contains(refused.AnswerToStep(0), "declined");
            Assert.AreEqual(1, shell.Elevations.Count);
            StringAssert.Contains(page.Context, "1 running, 1 stopped");
        });
    }

    [TestMethod]
    [AgentCovers("tool:SystemServices/stop_service")]
    [CoversNode("sysinfo-ai-act-stop-service")]
    public void StopService_IsOneElevatedRun_AndAServiceThatIsNotThereElevatesNothing() => OnUiElevating(async (page, shell, _) =>
    {
        var missing = await page.CalledAsync("stop_service", Named("Northwind"));
        StringAssert.Contains(missing.AnswerToStep(0), "Service 'Northwind' not found.");
        Assert.AreEqual(0, shell.Elevations.Count);

        var run = await page.CalledAsync("stop_service", Named("ContosoSync"));

        run.AssertCalledOnce("stop_service");
        Assert.AreEqual($"{ElevatedOps.ServiceStop} {ElevatedArgs.ServiceName}=ContosoSync", Asked(shell.Elevations.Single()));
        StringAssert.Contains(page.Context, "0 running, 2 stopped");
    });

    [TestMethod]
    [AgentCovers("tool:SystemServices/restart_service")]
    [CoversNode("sysinfo-ai-act-restart-service")]
    public void RestartService_IsOneElevatedRun() => OnUiElevating(async (page, shell, _) =>
    {
        var run = await page.CalledAsync("restart_service", Named("ContosoSync"));

        run.AssertCalledOnce("restart_service");
        Assert.AreEqual($"{ElevatedOps.ServiceRestart} {ElevatedArgs.ServiceName}=ContosoSync", Asked(shell.Elevations.Single()));
    });

    [TestMethod]
    [AgentCovers("tool:SystemServices/set_service_start_mode")]
    [CoversNode("sysinfo-ai-act-set-service-start-mode")]
    public void SetServiceStartMode_SpellsTheModeAsTheBridgeTakesIt_AndRefusesAnyOther() => OnUiElevating(async (page, shell, services) =>
    {
        var unknown = await page.CalledAsync("set_service_start_mode", new JsonObject { ["name"] = "ContosoSync", ["start_mode"] = "Sometimes" });
        StringAssert.Contains(unknown.AnswerToStep(0), "Unknown start mode 'Sometimes'");
        Assert.AreEqual(0, shell.Elevations.Count, "nobody is asked to elevate for a mode there is none of");

        var run = await page.CalledAsync("set_service_start_mode", new JsonObject { ["name"] = "ContosoSync", ["start_mode"] = "disabled" });

        run.AssertCalledOnce("set_service_start_mode");
        Assert.AreEqual(ServiceStartModes.Disabled, shell.Elevations.Single().Operations.Single().Args[ElevatedArgs.StartMode]);
        Assert.AreEqual(ServiceStartModes.Disabled, services.ReadState("ContosoSync")?.StartMode);
    });

    // ── The same things, from the page's buttons ──────────────────────────────

    [TestMethod]
    [AgentCovers("action:SystemInfo/Services_Start")]
    [CoversNode("sysinfo-services-control")]
    public void TheStartButton_AsksForTheRunTheStartToolDoes() => TheButtonDoesWhatTheToolDoes("start_service", "Services_Start", "FabrikamIndex");

    [TestMethod]
    [AgentCovers("action:SystemInfo/Services_Stop")]
    [CoversNode("sysinfo-services-control")]
    public void TheStopButton_AsksForTheRunTheStopToolDoes() => TheButtonDoesWhatTheToolDoes("stop_service", "Services_Stop", "ContosoSync");

    [TestMethod]
    [AgentCovers("action:SystemInfo/Services_Restart")]
    [CoversNode("sysinfo-services-control")]
    public void TheRestartButton_AsksForTheRunTheRestartToolDoes() => TheButtonDoesWhatTheToolDoes("restart_service", "Services_Restart", "ContosoSync");

    private static void TheButtonDoesWhatTheToolDoes(string tool, string button, string service) => OnUiElevating(async (page, shell, services) =>
    {
        await page.CalledAsync(tool, Named(service));
        var byTool = (Asked: Asked(shell.Elevations.Single()), State: services.ReadState(service));

        var pressed = new FakeServices();
        var byHand = new DoubledShell { Elevates = pressed.Apply };
        using var other = await OpenedPage.OpenAsync(PageSamples.SystemServices(pressed, byHand));
        other.PressOnRow(button, row => row is ServiceItemViewModel shown && shown.Name == service);

        Assert.AreEqual(byTool.Asked, Asked(byHand.Elevations.Single()));
        Assert.AreEqual(byTool.State, pressed.ReadState(service));
    });

    // ── Searching ─────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:SystemServices/search_page")]
    [CoversNode("sysinfo-services-search")]
    public void SearchPage_FindsByEitherName_AndNarrowsNothing() => OnUi(PageSamples.SystemServices(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "Indexer" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "id=FabrikamIndex");
        Assert.AreEqual(2, ((ServicesViewModel)page.ViewModel).VisibleServices.Count);
    });

    [TestMethod]
    [AgentCovers("tool:SystemServices/show_search_results")]
    [CoversNode("sysinfo-services-search")]
    public void ShowSearchResults_NarrowsTheListToTheOnesChosen() => OnUi(PageSamples.SystemServices(), async page =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"Contoso"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", """{"ids":["ContosoSync"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        await page.AskAsync("Show me the sync service.", model);

        Assert.AreEqual(1, ((ServicesViewModel)page.ViewModel).VisibleServices.Count);
    });

    [TestMethod]
    [AgentCovers("context:SystemServices")]
    [CoversNode("sysinfo-ai-context-services")]
    public void WhatThePageShowsLeavesTheMachine_OnlyIfThePersonSaysSo() => AgentTest.OnUi(PageSamples.SystemServices(), page => page.AssertNothingLeavesUnreleasedAsync());

    // ── Pausing and resuming, and reading again ─────────────────────────────────

    private static ElevatedRequest Asking(string op, string service) => ElevatedRequest.Single(op, (ElevatedArgs.ServiceName, service));

    [TestMethod]
    [AgentCovers("tool:SystemServices/pause_service")]
    [AgentCovers("action:SystemInfo/Services_Pause")]
    [CoversNode("sysinfo-ai-act-pause-service")]
    public void PauseService_AsksFirst_AndRefusesAServiceThatCannotBePaused() => OnUiElevating(async (page, shell, services) =>
    {
        var unable = await page.CalledAsync("pause_service", Named("FabrikamIndex"));
        StringAssert.Contains(unable.AnswerToStep(0), "cannot be paused");
        Assert.AreEqual(0, shell.Elevations.Count, "nobody is asked to elevate for what cannot be done");

        var answer = await page.AskedFirstAsync("pause_service", Named("ContosoSync"), () => shell.Elevations.Count == 0);

        StringAssert.Contains(answer, "Done:");
        Assert.AreEqual("Paused", services.ReadState("ContosoSync")?.Status);
        Assert.AreEqual($"{ElevatedOps.ServicePause} {ElevatedArgs.ServiceName}=ContosoSync", Asked(shell.Elevations.Single()));
    });

    [TestMethod]
    [AgentCovers("tool:SystemServices/resume_service")]
    [AgentCovers("action:SystemInfo/Services_Resume")]
    [CoversNode("sysinfo-ai-act-resume-service")]
    public void ResumeService_AsksFirst_AndMakesTheRunTheResumeButtonMakes() => UiTurns.OnUi(async () =>
    {
        FakeServices Paused() { var held = new FakeServices(); held.Apply(Asking(ElevatedOps.ServicePause, "ContosoSync")); return held; }

        var byToolServices = Paused();
        var byToolShell = new DoubledShell { Elevates = byToolServices.Apply };
        using var byTool = await OpenedPage.OpenAsync(PageSamples.SystemServices(byToolServices, byToolShell));
        var running = await byTool.CalledAsync("resume_service", Named("FabrikamIndex"));
        StringAssert.Contains(running.AnswerToStep(0), "is not paused");

        var answer = await byTool.AskedFirstAsync("resume_service", Named("ContosoSync"), () => byToolShell.Elevations.Count == 0);

        var byHandServices = Paused();
        var byHandShell = new DoubledShell { Elevates = byHandServices.Apply };
        using var byHand = await OpenedPage.OpenAsync(PageSamples.SystemServices(byHandServices, byHandShell));
        byHand.PressOnRow("Services_Resume", row => row is ServiceItemViewModel shown && shown.Name == "ContosoSync");

        StringAssert.Contains(answer, "Done:");
        Assert.AreEqual(Asked(byHandShell.Elevations.Single()), Asked(byToolShell.Elevations.Single()));
        Assert.AreEqual(byHandServices.ReadState("ContosoSync"), byToolServices.ReadState("ContosoSync"));
    });

    [TestMethod]
    [AgentCovers("tool:SystemServices/refresh_services")]
    [AgentCovers("action:SystemInfo/Services_Refresh")]
    [CoversNode("sysinfo-ai-act-refresh-services")]
    public void RefreshServices_ReadsThemAgain_AsTheRefreshButtonDoes() => UiTurns.OnUi(async () =>
    {
        var handServices = new FakeServices();
        var toolServices = new FakeServices();
        using var byHand = await OpenedPage.OpenAsync(PageSamples.SystemServices(handServices));
        using var byTool = await OpenedPage.OpenAsync(PageSamples.SystemServices(toolServices));
        handServices.Apply(Asking(ElevatedOps.ServiceStop, "ContosoSync"));
        toolServices.Apply(Asking(ElevatedOps.ServiceStop, "ContosoSync"));
        StringAssert.Contains(byTool.Context, "1 running", "the page still shows what it read before the service stopped");

        byHand.Press("Services_Refresh");
        await byHand.SettleUntilAsync(() => byHand.Context.Contains("0 running"), "the button reads the services again");

        var run = await byTool.CalledAsync("refresh_services");

        run.AssertCalledOnce("refresh_services");
        Assert.AreEqual(0, run.Approver.BatchRequests);
        Assert.AreEqual(byHand.Context, byTool.Context);
    });
}
