using System.Text.Json.Nodes;

using Nexaflow.Features.Email.ViewModels;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the email page, on <c>email/simple.eml</c> and <c>email/inline-image.eml</c> of the shared samples: what the model
/// is told of the message, and what each of its reads gives that the context does not. Nothing here sends anything — the page has no
/// tool that could.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("email-ai-act")]
public class EmailAgentTests
{
    private static void OnUi(PageSample sample, Func<OpenedPage, Task> body) => AgentTest.OnUi(sample, body);

    /// <summary>A message whose body runs past what the context carries, ending in words only the whole of it holds.</summary>
    private static PageSample LongMessage()
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("agent-email-").FullName, "long.eml");
        File.WriteAllText(path,
            "From: Alice Example <alice@example.com>\r\nTo: Bob Example <bob@example.com>\r\nSubject: The long one\r\n"
          + "Date: Mon, 06 Jul 2026 09:30:00 +0000\r\nMIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n"
          + string.Concat(Enumerable.Repeat("Another line of the minutes.\r\n", 200))
          + "The very last word is pelican.\r\n");
        return PageSamples.Email() with { Params = new Dictionary<string, string> { ["path"] = path } };
    }

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Email")]
    [CoversNode("email-ai-context")]
    public void TheModelIsToldTheEnvelope_TheAttachmentsAndTheBody() => OnUi(PageSamples.Email(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A report."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "Subject: Quarterly report");
        StringAssert.Contains(told, "alice@example.com");
        StringAssert.Contains(told, "Attachments (1): notes.txt");
        StringAssert.Contains(told, "Please find the quarterly report summary attached.");
        Assert.IsFalse(told.Contains("revenue up 12%"), "what an attachment holds is read by asking for it");
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Email/read_email")]
    [CoversNode("email-ai-act-read-email")]
    public void ReadEmail_GivesTheWholeOfABodyTheContextCutsShort() => OnUi(LongMessage(), async page =>
    {
        Assert.IsFalse(page.Context.Contains("pelican"), "the context stops short of the end");

        var run = await page.CalledAsync("read_email");

        run.AssertCalledOnce("read_email");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "Subject: The long one");
        StringAssert.Contains(answer, "The very last word is pelican.");
    });

    [TestMethod]
    [AgentCovers("tool:Email/list_attachments")]
    [CoversNode("email-ai-act-list-attachments")]
    public void ListAttachments_NamesEachWithItsType() => OnUi(PageSamples.Email(), async page =>
    {
        var run = await page.CalledAsync("list_attachments");

        run.AssertCalledOnce("list_attachments");
        StringAssert.Contains(run.AnswerToStep(0), "- notes.txt (text/plain");
    });

    [TestMethod]
    [AgentCovers("tool:Email/list_attachments")]
    [CoversNode("email-ai-act-list-attachments")]
    public void ListAttachments_CountsThePicturesInsideTheBodyApart() => OnUi(PageSamples.Email("inline-image.eml"), async page =>
    {
        var run = await page.CalledAsync("list_attachments");

        StringAssert.Contains(run.AnswerToStep(0), "1 inline image(s) embedded in the body.");
        Assert.IsFalse(run.AnswerToStep(0).Contains("- logo.png"));
    });

    [TestMethod]
    [AgentCovers("tool:Email/read_attachment")]
    [CoversNode("email-ai-act-read-attachment")]
    public void ReadAttachment_GivesWhatATextAttachmentHolds_AndSaysWhenThereIsNone() => OnUi(PageSamples.Email(), async page =>
    {
        var run = await page.CalledAsync("read_attachment", new JsonObject { ["name"] = "notes.txt" });

        run.AssertCalledOnce("read_attachment");
        StringAssert.Contains(run.AnswerToStep(0), "Line-item notes: revenue up 12% quarter over quarter.");

        var missing = await page.CalledAsync("read_attachment", new JsonObject { ["name"] = "figures.xlsx" });

        StringAssert.Contains(missing.AnswerToStep(0), "No attachment named 'figures.xlsx'.");
    });

    // ── Searching: what a page gets by being searchable ───────────────────────

    [TestMethod]
    [AgentCovers("tool:Email/search_page")]
    [CoversNode("email-ai-act")]
    public void SearchPage_LooksInTheBodyAndTheAttachments_AndMarksNothing() => OnUi(PageSamples.Email(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "quarter*" });

        run.AssertCalledOnce("search_page");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "id=body:");
        StringAssert.Contains(answer, "id=attachment:0", "found inside notes.txt");
        Assert.IsFalse(((EmailViewModel)page.ViewModel).IsSearchActive, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:Email/show_search_results")]
    [CoversNode("email-ai-act")]
    public void ShowSearchResults_TellsTheModelAMessageCannotBeNarrowed() => OnUi(PageSamples.Email(), async page =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"quarter*"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", """{"ids":["attachment:0"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me where quarters come up.", model);

        Assert.AreEqual(3, run.Steps);
        StringAssert.Contains(run.AnswerToStep(1), "This page cannot display an arbitrary subset of matches.");
    });
}
