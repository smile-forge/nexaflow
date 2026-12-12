using System.Text.Json.Nodes;

using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Features.WindowsSearch.Services;
using Nexaflow.Tests.Features.WindowsSearch;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The two search tools the file pane has for being searchable. The pane looks where the Search tab does, through an index that
/// holds what the test says (<see cref="FakeSearchIndex"/>): the Windows Search index is never asked.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("win-search-ai-act")]
public class FileSearchAgentTests
{
    private sealed record Pane(FakeSearchIndex Index, string Folder, string Plan, string Notes);

    private static void On(Func<OpenedPage, Pane, Task> body)
    {
        var folder = TestTemp.CreateSubdirectory("agent-files-").FullName;
        var pane   = new Pane(new FakeSearchIndex(), folder, Path.Combine(folder, "budget-plan.txt"), Path.Combine(folder, "budget-notes.md"));
        File.WriteAllText(pane.Plan, "The budget for the year.");
        File.WriteAllText(pane.Notes, "Notes on the budget.");
        File.WriteAllText(Path.Combine(folder, "recipe.txt"), "Flour and water.");
        pane.Index.Holds.AddRange([pane.Plan, pane.Notes]);

        AgentTest.OnUi(PageSamples.Folder(folder), page =>
        {
            ((FileSystemViewModel)page.ViewModel).Model.Assistance.SearchesWith(new WindowsSearchCorpus(pane.Index));
            return body(page, pane);
        });
    }

    private static int Listed(OpenedPage page) => ((FileSystemViewModel)page.ViewModel).Model.Listing.Entries.Count;

    [TestMethod]
    [AgentCovers("tool:FileSystem/search_page")]
    public void ASearchOfTheFolder_AnswersTheFiles_AndLeavesThePaneAsItWas() => On(async (page, pane) =>
    {
        var listed = Listed(page);

        var answer = await page.AnsweredAsync("search_page", new JsonObject { ["query"] = "budget" });

        StringAssert.Contains(answer, "2 match(es)");
        StringAssert.Contains(answer, "budget-plan.txt");
        StringAssert.Contains(answer, "budget-notes.md");
        CollectionAssert.AreEqual(new[] { pane.Folder }, pane.Index.Asked);
        Assert.AreEqual(listed, Listed(page));
        Assert.AreEqual(pane.Folder, ((FileSystemViewModel)page.ViewModel).CurrentPath);
    });

    [TestMethod]
    [AgentCovers("tool:FileSystem/show_search_results")]
    public void ShowingSomeOfWhatWasFound_IsSaidToBeSomethingThePaneCannotDo() => On(async (page, pane) =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"budget"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", new JsonObject { ["ids"] = new JsonArray(pane.Plan) }.ToJsonString()),
            _ => "Done.",
        }, "search_page", "show_search_results");
        var listed = Listed(page);

        var run = await page.AskAsync("Show me the plan.", model);

        StringAssert.Contains(run.AnswerToStep(1), "cannot display an arbitrary subset of matches");
        Assert.AreEqual(listed, Listed(page));
    });
}
