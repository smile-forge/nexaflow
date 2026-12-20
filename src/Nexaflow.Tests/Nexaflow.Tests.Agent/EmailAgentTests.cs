using System.Text.Json.Nodes;

using Avalonia.Controls;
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

    // ── Choosing the body view ────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Email/show_email_body")]
    [AgentCovers("action:Email/Email_Rendered")]
    [AgentCovers("action:Email/Email_PlainText")]
    [AgentCovers("action:Email/Email_HtmlSource")]
    [CoversNode("email-ai-act-show-email-body")]
    public void ShowEmailBody_ShowsTheViewTheToolbarsButtonShows() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Email());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Email());

        foreach (var (button, view) in new[] { ("Email_PlainText", "plain_text"), ("Email_HtmlSource", "html_source"), ("Email_Rendered", "rendered") })
        {
            byHand.Press(button);
            var run = await byAgent.CalledAsync("show_email_body", new JsonObject { ["view"] = view });

            run.AssertCalledOnce("show_email_body");
            Assert.AreEqual(((EmailViewModel)byHand.ViewModel).BodyView, ((EmailViewModel)byAgent.ViewModel).BodyView, button);
            Assert.AreEqual(byHand.Named<Button>(button).Classes.Contains("shown"), byAgent.Named<Button>(button).Classes.Contains("shown"), $"{button} is the one in the accent");
            Assert.AreEqual(byHand.Context, byAgent.Context);
        }

        var unknown = await byAgent.CalledAsync("show_email_body", new JsonObject { ["view"] = "holographic" });
        StringAssert.Contains(unknown.AnswerToStep(0), "Unknown view");
    });

    [TestMethod]
    [AgentCovers("tool:Email/show_email_body")]
    [CoversNode("email-ai-act-show-email-body")]
    public void ShowEmailBody_OffersOnlyTheViewsTheMessageHas() => OnUi(PageSamples.Email("inline-image.eml"), async page =>
    {
        var plain = await page.CalledAsync("show_email_body", new JsonObject { ["view"] = "plain_text" });

        StringAssert.Contains(plain.AnswerToStep(0), "no plain-text part");
        Assert.AreEqual(EmailBodyView.Rendered, ((EmailViewModel)page.ViewModel).BodyView, "a view the message lacks is not shown");

        var source = await page.CalledAsync("show_email_body", new JsonObject { ["view"] = "html_source" });

        Assert.AreEqual(EmailBodyView.HtmlSource, ((EmailViewModel)page.ViewModel).BodyView);
        StringAssert.Contains(source.AnswerToStep(0), "html source view");
    });

    [TestMethod]
    [AgentCovers("tool:Email/read_email")]

    [CoversNode("email-ai-act-read-email")]
    public void ReadEmail_GivesTheHeadersTheBodyAndTheHtmlSourceTheViewsShow() => OnUi(PageSamples.Email(), async page =>
    {
        var message = await page.CalledAsync("read_email");
        var source = await page.CalledAsync("read_email", new JsonObject { ["part"] = "html_source" });

        var headers = ((EmailViewModel)page.ViewModel).AllHeaders;
        Assert.IsTrue(headers.Count > 0);
        foreach (var header in headers) StringAssert.Contains(message.AnswerToStep(0), header.Field, "every header row is in the answer");
        StringAssert.Contains(message.AnswerToStep(0), "Please find the quarterly report summary attached.");
        StringAssert.Contains(source.AnswerToStep(0), "<p>Hello Bob,</p>");
        Assert.AreEqual(EmailBodyView.Rendered, ((EmailViewModel)page.ViewModel).BodyView, "reading the source does not change the view");
    });

    // ── Opening what the message holds ────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Email/open_attachment")]
    [AgentCovers("action:Email/Email_AttachmentTile")]
    [CoversNode("email-ai-act-open-attachment")]
    public void OpenAttachment_OpensTheTileTheUserClicks_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        // A window of each: the same file opened twice in one window is the one tab, shown again.
        var (handRuntime, handWindow) = AgentTest.Windowed();
        var (agentRuntime, agentWindow) = AgentTest.Windowed();
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Email(), handRuntime);
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Email(), agentRuntime);

        var before = handWindow.Tabs.Count;
        byHand.Press("Email_AttachmentTile");
        await byHand.SettleUntilAsync(() => handWindow.Tabs.Count > before, "clicking the tile opens the attachment in a tab of its own");
        var byHandOpened = handWindow.Tabs.Skip(before).Select(tab => tab.PageKind).ToList();

        var answer = await byAgent.AskedFirstAsync("open_attachment", new JsonObject { ["name"] = "notes.txt" }, () => agentWindow.Tabs.Count == before);
        await byAgent.SettleUntilAsync(() => agentWindow.Tabs.Count > before, "the attachment opens");

        StringAssert.Contains(answer, "Opened 'notes.txt'");
        CollectionAssert.AreEqual(byHandOpened, agentWindow.Tabs.Skip(before).Select(tab => tab.PageKind).ToList(), "the same kind of tab opens");

        var unknown = await byAgent.CalledAsync("open_attachment", new JsonObject { ["name"] = "nothing.bin" });
        StringAssert.Contains(unknown.AnswerToStep(0), "No attachment named");
    });

    [TestMethod]
    [AgentCovers("tool:Email/open_email_in_browser")]
    [AgentCovers("action:Email/Email_OpenInBrowser")]
    [CoversNode("email-ai-act-open-email-in-browser")]
    public void OpenEmailInBrowser_OpensWhatTheButtonOpens_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (runtime, window) = AgentTest.Windowed();
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Email(), runtime);
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Email(), runtime);

        var before = window.Tabs.Count;
        byHand.Press("Email_OpenInBrowser");
        await byHand.SettleUntilAsync(() => window.Tabs.Count > before, "the button opens the message in a tab");
        var byHandOpened = window.Tabs.Skip(before).Select(tab => tab.PageKind).ToList();

        var answer = await byAgent.AskedFirstAsync("open_email_in_browser", null, () => window.Tabs.Count == before + byHandOpened.Count);
        await byAgent.SettleUntilAsync(() => window.Tabs.Count >= before + 2 * byHandOpened.Count, "the message opens");

        StringAssert.Contains(answer, "browser tab");
        CollectionAssert.AreEqual(byHandOpened, window.Tabs.Skip(before + byHandOpened.Count).Select(tab => tab.PageKind).ToList(), "the same kind of tab opens");
    });
}
