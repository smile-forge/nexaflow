using System.Text.Json.Nodes;

using Avalonia.Controls;

using Nexaflow.Features.Solver.Solving;
using Nexaflow.Features.Solver.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the Solver, which opens on no file: what the model is told of the definition, the chips on offer and the answers,
/// that each tool does what it says to the page — the definition replaced only with the user's approval — and that typing a sum and
/// pressing its chip leaves the page as the two tools do.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("solver-ai-act")]
public class SolverAgentTests
{
    private static SolverViewModel ModelOf(OpenedPage page) => (SolverViewModel)page.ViewModel;

    /// <summary>What a user does to have a sum worked: types it in the calculator line, and waits to be offered its answer.</summary>
    private static async Task TypeAsync(OpenedPage page, string sum)
    {
        page.Named<TextBox>("Solver_CalcInput").Text = sum;
        page.Settle();
        await page.SettleUntilAsync(() => ModelOf(page).Chips.Any(chip => chip.Label == "="), "the sum is offered an answer");
    }

    /// <summary>The button of the <c>=</c> chip on offer.</summary>
    private static string EqualsChip(OpenedPage page) => ModelOf(page).Chips.First(chip => chip.Label == "=").AutomationId;

    [TestMethod]
    [AgentCovers("context:Solver")]
    [CoversNode("solver-ai-context")]
    public void TheModelIsToldTheDefinition_WhatIsOfferedForIt_AndTheAnswersSoFar() => AgentTest.OnUi(PageSamples.Solver(), async page =>
    {
        var empty = await page.AskAsync("What is on the page?", ModelPlays.Answering("Nothing yet."));
        StringAssert.Contains(empty.Instructions(), "The definition area is empty.");
        StringAssert.Contains(empty.Instructions(), "No results yet.");

        await TypeAsync(page, "2+3*4");
        page.Press(EqualsChip(page));
        await page.SettleUntilAsync(() => ModelOf(page).Results is [{ IsBusy: false }], "the sum is worked");

        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A sum."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "Definition mode: Calc");
        StringAssert.Contains(told, "2+3*4");
        StringAssert.Contains(told, "Chips currently offered: =");
        StringAssert.Contains(told, "1 result(s) so far, most recent from the '=' chip.");
    });

    [TestMethod]
    [AgentCovers("tool:Solver/solver_read_state")]
    [CoversNode("solver-ai-act-read-state")]
    public void ReadState_GivesTheModelWhatIsOfferedForTheDefinitionAsItNowStands() => AgentTest.OnUi(PageSamples.Solver(), async page =>
    {
        // Typed and asked about at once: the chips come after a pause in the typing, which the tool waits out.
        page.Named<TextBox>("Solver_CalcInput").Text = "6*7";
        page.Settle();

        var run = await page.CalledAsync("solver_read_state");

        run.AssertCalledOnce("solver_read_state");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "Definition: 6*7");
        StringAssert.Contains(answer, "Chips on offer: =");
        StringAssert.Contains(answer, "Results: (none)");
    });

    [TestMethod]
    [AgentCovers("tool:Solver/solver_set_definition")]
    [CoversNode("solver-ai-act-set-definition")]
    public void SetDefinition_ReplacesWhatIsOnThePage_OnlyOnceTheUserAllows() => AgentTest.OnUi(PageSamples.Solver(), async page =>
    {
        await TypeAsync(page, "1+1");

        await page.CalledAsync("solver_set_definition", new JsonObject { ["definition"] = "9*9" },
                               approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual("1+1", ModelOf(page).DefinitionText, "what the user typed stays until they allow it to be replaced");

        var run = await page.CalledAsync("solver_set_definition", new JsonObject { ["definition"] = "9*9" });

        run.AssertCalledOnce("solver_set_definition");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        StringAssert.Contains(run.AnswerToStep(0), "9*9");
        Assert.AreEqual("9*9", page.Named<TextBox>("Solver_CalcInput").Text, "the calculator line shows it");

        var latex = await page.CalledAsync("solver_set_definition", new JsonObject { ["definition"] = "x^2-1", ["mode"] = "latex" });

        latex.AssertCalledOnce("solver_set_definition");
        Assert.AreEqual(DefinitionMode.Latex, ModelOf(page).Mode, "in the editor asked for");
        StringAssert.Contains(ModelOf(page).DefinitionText, "x^2-1");
        StringAssert.Contains(page.Context, "Definition mode: Latex");
        Assert.AreEqual("9*9", ModelOf(page).CalcText, "and the calculator line keeps what it held");
    });

    [TestMethod]
    [AgentCovers("tool:Solver/solver_run_chip")]
    [CoversNode("solver-ai-act-run-chip")]
    public void RunChip_WorksTheDefinitionAndAppendsTheAnswer_AndNamesWhatIsOfferedWhereTheChipIsNot() => AgentTest.OnUi(PageSamples.Solver(), async page =>
    {
        page.Named<TextBox>("Solver_CalcInput").Text = "6*7";
        page.Settle();

        var run = await page.CalledAsync("solver_run_chip", new JsonObject { ["chip"] = "=" });

        run.AssertCalledOnce("solver_run_chip");
        StringAssert.Contains(run.AnswerToStep(0), "42");
        Assert.AreEqual(1, ModelOf(page).Results.Count, "the answer is on the page");
        StringAssert.Contains(ModelOf(page).Results[0].Markdown, "42");

        var unknown = await page.CalledAsync("solver_run_chip", new JsonObject { ["chip"] = "integrate everything" });

        StringAssert.Contains(unknown.AnswerToStep(0), "The chips currently on offer are: =");
        Assert.AreEqual(1, ModelOf(page).Results.Count);
    });

    [TestMethod]
    [AgentCovers("action:Solver/Solver_CalcInput")]
    [CoversNode("solver-ai-act-set-definition")]
    [CoversNode("solver-ai-act-run-chip")]
    public void SettingASumAndRunningItsChip_LeavesThePageAsTypingItAndPressingTheChipDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Solver());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Solver());

        await TypeAsync(byHand, "(4+5)*11");
        byHand.Press(EqualsChip(byHand));
        await byHand.SettleUntilAsync(() => ModelOf(byHand).Results is [{ IsBusy: false }], "the sum is worked");

        await byAgent.CalledAsync("solver_set_definition", new JsonObject { ["definition"] = "(4+5)*11" });
        await byAgent.CalledAsync("solver_run_chip", new JsonObject { ["chip"] = "=" });

        Assert.AreEqual(ModelOf(byHand).Results[0].Markdown, ModelOf(byAgent).Results.Single().Markdown);
        Assert.AreEqual(byHand.Context, byAgent.Context, "and so is what the model is told of it");
    });

    [TestMethod]
    [AgentCovers("action:Solver/Solver_Mode_Calc")]
    [AgentCovers("action:Solver/Solver_Mode_Latex")]
    [AgentCovers("action:Solver/Solver_Mode_Text")]
    [CoversNode("solver-ai-act-set-definition")]
    public void SettingADefinitionInAMode_ShowsTheEditorThatModesTabDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Solver());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Solver());

        foreach (var mode in new[] { DefinitionMode.Latex, DefinitionMode.Text, DefinitionMode.Calc })
        {
            byHand.Named<TabItem>($"Solver_Mode_{mode}").IsSelected = true;
            byHand.Settle();
            await byAgent.CalledAsync("solver_set_definition", new JsonObject { ["definition"] = "", ["mode"] = mode.ToString().ToLowerInvariant() });

            Assert.AreEqual(mode, ModelOf(byHand).Mode, "the tab chooses the editor");
            Assert.AreEqual(mode, ModelOf(byAgent).Mode);
            Assert.AreEqual(byHand.Context, byAgent.Context);
        }
    });

    /// <summary>A page with its calculator line worked, as the user does it: typed, then the chip pressed.</summary>
    private static async Task<OpenedPage> WithAnAnswerAsync(string sum)
    {
        var page = await OpenedPage.OpenAsync(PageSamples.Solver());
        await TypeAsync(page, sum);
        page.Press(EqualsChip(page));
        await page.SettleUntilAsync(() => ModelOf(page).Results is [{ IsBusy: false }], "the sum is worked");
        return page;
    }

    [TestMethod]
    [AgentCovers("tool:Solver/solver_remove_result")]
    [AgentCovers("action:Solver/Solver_Result_Remove")]
    [CoversNode("solver-ai-act-remove-result")]
    public void RemoveResult_LeavesThePageAsTheResultsRemoveButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await WithAnAnswerAsync("6*7");
        using var byAgent = await WithAnAnswerAsync("6*7");

        byHand.Press("Solver_Result_Remove");
        var missing = await byAgent.CalledAsync("solver_remove_result", new JsonObject { ["number"] = 2 });
        StringAssert.Contains(missing.AnswerToStep(0), "No result 2");
        Assert.AreEqual(1, ModelOf(byAgent).Results.Count, "a number there is no result for removes nothing");

        var run = await byAgent.CalledAsync("solver_remove_result", new JsonObject { ["number"] = 1 });

        run.AssertCalledOnce("solver_remove_result");
        Assert.AreEqual(0, run.Approver.BatchRequests, "an answer can be worked again, so removing it does not ask");
        Assert.AreEqual(0, ModelOf(byAgent).Results.Count);
        Assert.AreEqual(ModelOf(byHand).Results.Count, ModelOf(byAgent).Results.Count);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Solver/solver_use_result_as_definition")]
    [AgentCovers("action:Solver/Solver_Result_UseAsDefinition")]
    [CoversNode("solver-ai-act-use-result-as-definition")]
    public void UseResultAsDefinition_LeavesThePageAsTheResultsButtonDoes_OnlyOnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await WithAnAnswerAsync("6*7");
        using var byAgent = await WithAnAnswerAsync("6*7");

        byHand.Press("Solver_Result_UseAsDefinition");
        await byAgent.CalledAsync("solver_use_result_as_definition", new JsonObject { ["number"] = 1 },
                                  approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(DefinitionMode.Calc, ModelOf(byAgent).Mode, "what the user typed stays until they allow it to be replaced");

        var run = await byAgent.CalledAsync("solver_use_result_as_definition", new JsonObject { ["number"] = 1 });

        run.AssertCalledOnce("solver_use_result_as_definition");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        Assert.AreEqual(DefinitionMode.Latex, ModelOf(byAgent).Mode);
        Assert.AreEqual(ModelOf(byHand).Mode, ModelOf(byAgent).Mode);
        Assert.AreEqual(ModelOf(byHand).DefinitionText, ModelOf(byAgent).DefinitionText);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("action:Solver/Solver_ClearDefinition")]
    [CoversNode("solver-ai-act-set-definition")]
    public void SettingAnEmptyDefinition_LeavesThePageAsTheClearButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Solver());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Solver());
        foreach (var page in new[] { byHand, byAgent })
            await page.CalledAsync("solver_set_definition", new JsonObject { ["definition"] = "x^2-1", ["mode"] = "latex" });

        byHand.Press("Solver_ClearDefinition");
        await byAgent.CalledAsync("solver_set_definition", new JsonObject { ["definition"] = "" });

        Assert.AreEqual(string.Empty, ModelOf(byAgent).DefinitionText);
        Assert.AreEqual(ModelOf(byHand).DefinitionText, ModelOf(byAgent).DefinitionText);
        Assert.AreEqual(ModelOf(byHand).Mode, ModelOf(byAgent).Mode);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });
}
