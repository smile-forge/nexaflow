using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Features.WindowsFileSystem.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>The agent on the file pane over a folder with an AI summary, with the tool the AI summary viewlet adds beside the viewlet's own buttons.</summary>
[TestClass]
[DoNotParallelize]
[CoversNode("projects-ai-act")]
public class ProjectSummaryAgentTests
{
    private const string Viewlet = "tool:viewlet:AiSummaryViewletViewModel/";

    private static AiSummaryViewletViewModel Summary(OpenedPage page) => page.Viewlet<AiSummaryViewletViewModel>();

    private static string? OnDisk(OpenedPage page) => new ProjectOperations(new ProjectsConfig()).ReadDirectorySummary(((FileSystemViewModel)page.ViewModel).CurrentPath);

    [TestMethod]
    [AgentCovers("open:viewlet:AiSummaryViewletViewModel")]
    [CoversNode("projects-ai-context-summary")]
    public void TheModelIsToldWhatTheFoldersSummarySays() => AgentTest.OnUi(PageSamples.SummarisedFolder(), async page =>
    {
        var asked = await page.AskAsync("What is this folder?", ModelPlays.Answering("A router."));

        StringAssert.Contains(asked.Instructions(), "Ships the drop router.");
        StringAssert.Contains(Summary(page).GetContext()!, "Ships the drop router.");
    });

    [TestMethod]
    [AgentCovers(Viewlet + "edit_ai_summary")]
    [AgentCovers("action:Projects/Projects_AiSummaryEdit")]
    [AgentCovers("action:Projects/Projects_AiSummarySave")]
    [CoversNode("projects-ai-act-edit-ai-summary")]
    public void EditAiSummary_WritesTheSummaryAsTheEditAndSaveButtonsDo_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.SummarisedFolder());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.SummarisedFolder());

        byHand.Press("Projects_AiSummaryEdit");
        byHand.TypeInto("Projects_AiSummaryText", "Routes drops to the right sink.");
        byHand.Press("Projects_AiSummarySave");
        await byAgent.AskedFirstAsync("edit_ai_summary", new System.Text.Json.Nodes.JsonObject { ["text"] = "Routes drops to the right sink." },
                                      () => OnDisk(byAgent) == "Ships the drop router.");

        Assert.AreEqual("Routes drops to the right sink.", OnDisk(byAgent));
        Assert.AreEqual(OnDisk(byHand), OnDisk(byAgent), "the two folders say the same");
        Assert.AreEqual(Summary(byHand).SavedText, Summary(byAgent).SavedText);
        Assert.AreEqual(Summary(byHand).IsEditing, Summary(byAgent).IsEditing, "the summary is not left open for writing");
        Assert.IsFalse(Summary(byAgent).IsEditing);

        var same = await byAgent.CalledAsync("edit_ai_summary", new System.Text.Json.Nodes.JsonObject { ["text"] = "Routes drops to the right sink." });
        StringAssert.Contains(same.AnswerToStep(0), "already says that");
        Assert.IsFalse(Summary(byAgent).IsEditing);
    });
}
