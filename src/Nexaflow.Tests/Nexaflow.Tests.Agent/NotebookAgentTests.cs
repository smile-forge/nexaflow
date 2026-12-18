using System.ComponentModel;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Nexaflow.Features.Common;
using Nexaflow.Features.Notebook.ViewModels;
using Nexaflow.IO.Common;
using NSubstitute;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the notebook page, on <c>notebook/notebook.ipynb</c> of the shared samples: what the model is told of the notebook,
/// that the cell tools give it the source and the stored outputs, and that its search marks on the page the cells it chose.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("notebook-ai-act")]
public class NotebookAgentTests
{
    private static NotebookViewModel ModelOf(OpenedPage page) => (NotebookViewModel)page.ViewModel;

    private static void OnUi(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.Notebook(), body);

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Notebook")]
    [CoversNode("notebook-ai-context")]
    public void TheModelIsToldTheKernelAndTheCells() => OnUi(async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A notebook about circles."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "\"notebook.ipynb\" (python kernel): 5 code cell(s), 4 markdown cell(s).");
        StringAssert.Contains(told, "[2] code: import math");
        StringAssert.Contains(told, "[9] raw:");
    });

    [TestMethod]
    [AgentCovers("context:Notebook")]
    [CoversNode("notebook-ai-context")]
    public void ThePageSaysSoOnceTheNotebookIsRead() => UiTurns.OnUi(async () =>
    {
        var sample = PageSamples.Notebook();
        var model = new NotebookViewModel(sample.Params["path"], Substitute.For<IShellServices>(), VirtualFileSystem.Instance);
        var saidReady = false;
        ((INotifyPropertyChanged)model).PropertyChanged +=
            (_, e) => saidReady |= e.PropertyName == nameof(IPageViewModel.IsContextReady);

        Assert.IsFalse(((IPageViewModel)model).IsContextReady, "nothing is read yet");
        await model.EnsureLoadedAsync();

        Assert.IsTrue(((IPageViewModel)model).IsContextReady);
        Assert.IsTrue(saidReady, "whatever waits on the page hears that it is ready");
    });

    // ── Reading the cells ─────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Notebook/read_notebook")]
    [CoversNode("notebook-ai-act-read-notebook")]
    public void ReadNotebook_GivesTheModelEveryCellAndWhatItPutOut() => OnUi(async page =>
    {
        var run = await page.CalledAsync("read_notebook");

        run.AssertCalledOnce("read_notebook");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "return math.pi * self.radius ** 2", "a cell whole, past the line the context shows");
        StringAssert.Contains(answer, "[stream] [stdout] total area: 63.62");
        StringAssert.Contains(answer, "image/png");
        StringAssert.Contains(answer, "ZeroDivisionError");
        StringAssert.Contains(answer, "── Cell 10 (markdown) ──");
    });

    [TestMethod]
    [AgentCovers("tool:Notebook/read_cell")]
    [CoversNode("notebook-ai-act-read-cell")]
    public void ReadCell_GivesThatCellAlone_AndSaysWhenThereIsNoSuchCell() => OnUi(async page =>
    {
        var run = await page.CalledAsync("read_cell", new JsonObject { ["index"] = 6 });

        run.AssertCalledOnce("read_cell");
        StringAssert.Contains(run.AnswerToStep(0), "── Cell 6 (code) ──");
        StringAssert.Contains(run.AnswerToStep(0), "total area: 63.62");
        Assert.IsFalse(run.AnswerToStep(0).Contains("── Cell 7"), "that cell and no other");

        var beyond = await page.CalledAsync("read_cell", new JsonObject { ["index"] = 11 });

        StringAssert.Contains(beyond.AnswerToStep(0), "the notebook has 10 cell(s)");
    });

    // ── Searching: what a page gets by being searchable ───────────────────────

    [TestMethod]
    [AgentCovers("tool:Notebook/search_page")]
    [CoversNode("notebook-ai-act")]
    public void SearchPage_GivesTheModelTheCellsThatMatch_AndMarksNothing() => OnUi(async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "total_area" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "2 match(es)");
        StringAssert.Contains(run.AnswerToStep(0), "def total_area(circles):");
        Assert.IsFalse(ModelOf(page).IsSearchActive, "searching to look is not searching to show");
        Assert.IsFalse(ModelOf(page).Cells.Any(cell => cell.IsSearchHit));
    });

    [TestMethod]
    [AgentCovers("tool:Notebook/show_search_results")]
    [CoversNode("notebook-ai-act")]
    public void ShowSearchResults_MarksTheCellTheModelKept_AndStandsOnIt() => OnUi(async page =>
    {
        var model = ModelPlays.Deciding((step, lastAnswer) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"total_area"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", $$"""{"ids":["{{Regex.Matches(lastAnswer, @"id=(\S+)")[1].Groups[1].Value}}"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me where the total is printed.", model);

        Assert.AreEqual(3, run.Steps, "the search, the choice, then the model is told what the choice did");
        StringAssert.Contains(run.AnswerToStep(1), "Showing 1 result(s)");
        var cells = ModelOf(page).Cells;
        CollectionAssert.AreEqual(new[] { 5 }, cells.Index().Where(c => c.Item.IsSearchHit).Select(c => c.Index).ToArray(),
                                  "the sixth cell alone is marked");
        Assert.AreEqual(5, ModelOf(page).CurrentHitIndex);
        Assert.IsTrue(cells[5].SearchSpans.Count > 0, "and the words that matched within it");
    });
}
