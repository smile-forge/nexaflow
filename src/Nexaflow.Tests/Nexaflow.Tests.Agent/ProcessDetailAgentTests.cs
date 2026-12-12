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
        Assert.IsFalse(page.Tools.Any(tool => tool.Name.StartsWith("kill", StringComparison.Ordinal)), "the page offers no way to act");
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
}
