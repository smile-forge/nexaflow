using System.Text.Json.Nodes;

using Avalonia.Controls;

using Nexaflow.Features.Pdf.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the PDF reader, on <c>pdf/outline.pdf</c> (three pages and a table of contents) of the shared samples unless a test needs
/// another: what the model is told, that each of its tools does what it says to the page, and that moving to a page leaves the reader as
/// the next-page button does. The document's text is not in the model's context, so every tool here is how the model reads it.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("pdf-ai-act")]
public class PdfAgentTests
{
    private static void OnUi(Func<OpenedPage, Task> body, string? file = null) => AgentTest.OnUi(file is null ? PageSamples.Pdf() : PageSamples.Pdf(file), async page =>
        {
            await Laid(page);
            await body(page);
        });

        /// <summary>The reader can be turned to a page once its pages are laid out: until then going to one is refused.</summary>
        private static Task Laid(OpenedPage page) => page.SettleUntilAsync(() => ((PdfViewModel)page.ViewModel).GoToPage(1), "the pages are laid out");

    private static PdfViewModel ModelOf(OpenedPage page) => (PdfViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("context:Pdf")]
    [CoversNode("pdf-ai-context")]
    public void TheModelIsToldWhichDocumentIsOpen_WhereTheReaderIs_AndThatItsTextIsNotInTheRequest() => OnUi(async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A PDF."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "outline.pdf");
        StringAssert.Contains(told, "3 page(s)");
        StringAssert.Contains(told, "showing page 1 of 3");
        StringAssert.Contains(told, "table of contents");
        StringAssert.Contains(told, "use the pdf_ tools to read it");
        Assert.IsFalse(told.Contains("second page"), "the body of the document is read with pdf_read_text, not carried in every request");
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_get_info")]
    [CoversNode("pdf-ai-act-get-info")]
    public void GetInfo_TellsTheModelWhatTheDocumentSaysOfItself() => OnUi(async page =>
    {
        var run = await page.CalledAsync("pdf_get_info");

        run.AssertCalledOnce("pdf_get_info");
        StringAssert.Contains(run.AnswerToStep(0), "3 page(s)");
                StringAssert.Contains(run.AnswerToStep(0), "Title: Field Notes", "the document's own description");
        Assert.IsFalse(ModelOf(page).IsDirty, "reading changes nothing");
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_outline")]
    [CoversNode("pdf-ai-act-outline")]
    public void Outline_TellsTheModelTheTableOfContents_WithThePagesItsEntriesStartOn() => OnUi(async page =>
    {
        var run = await page.CalledAsync("pdf_outline");

        run.AssertCalledOnce("pdf_outline");
        StringAssert.Contains(run.AnswerToStep(0), "p.3");
        Assert.IsFalse(ModelOf(page).IsDirty, "reading changes nothing");
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_read_text")]
    [CoversNode("pdf-ai-act-read-text")]
    public void ReadText_GivesTheModelThePagesText_EachBehindItsMarker_AndMovesNothingOnScreen() => OnUi(async page =>
    {
        var run = await page.CalledAsync("pdf_read_text", new JsonObject { ["page_from"] = 1, ["page_to"] = 3 });

        run.AssertCalledOnce("pdf_read_text");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "--- page 1 ---");
        StringAssert.Contains(answer, "--- page 3 ---");
        StringAssert.Contains(answer, "second page");
        Assert.AreEqual(1, ModelOf(page).CurrentPage, "reading is not turning the page");
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_find_text")]
    [CoversNode("pdf-ai-act-find-text")]
    public void FindText_TellsTheModelWhichPageAPhraseIsOn() => OnUi(async page =>
    {
        var run = await page.CalledAsync("pdf_find_text", new JsonObject { ["query"] = "third" });

        run.AssertCalledOnce("pdf_find_text");
        StringAssert.Contains(run.AnswerToStep(0), "p.3");
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_read_scans")]
    [CoversNode("pdf-ai-act-read-scans")]
    public void ReadScans_SaysSo_WhenTheDocumentHasNoScannedPage() => OnUi(async page =>
    {
        var run = await page.CalledAsync("pdf_read_scans");

        run.AssertCalledOnce("pdf_read_scans");
        StringAssert.Contains(run.AnswerToStep(0), "Every page has text of its own");
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_list_images")]
    [CoversNode("pdf-ai-act-list-images")]
    public void ListImages_GivesTheModelTheInventory_NotThePictures() => OnUi(async page =>
    {
        var run = await page.CalledAsync("pdf_list_images");

        run.AssertCalledOnce("pdf_list_images");
        StringAssert.Contains(run.AnswerToStep(0), "distinct");
    }, "repeated-image.pdf");

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_get_image")]
    [CoversNode("pdf-ai-act-get-image")]
    public void GetImage_ShowsTheModelAnImageOfThePage_WhereTheModelSeesPictures() => OnUi(async page =>
    {
        var run = await page.CalledAsync("pdf_get_image", new JsonObject { ["page"] = 1 }, seesPictures: true);

        run.AssertCalledOnce("pdf_get_image");
        Assert.IsTrue(run.Model.Conversations[1].Any(message => message.Attachments is { Count: > 0 }), "the picture rides the turn after the call");
        Assert.IsFalse(ModelOf(page).IsDirty, "looking changes nothing");
    }, "image-only.pdf");

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_page_image")]
    [CoversNode("pdf-ai-act-page-image")]
    public void PageImage_ShowsTheModelAScannedPageAsAPicture() => OnUi(async page =>
    {
        var run = await page.CalledAsync("pdf_page_image", new JsonObject { ["page"] = 1 }, seesPictures: true);

        run.AssertCalledOnce("pdf_page_image");
        StringAssert.Contains(run.AnswerToStep(0), "Page 1");
        Assert.IsTrue(run.Model.Conversations[1].Any(message => message.Attachments is { Count: > 0 }), "the page rides the turn after the call");
    }, "image-only.pdf");

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_view_page")]
    [CoversNode("pdf-ai-act-view-page")]
    public void ViewPage_TurnsTheReaderToThePage_AsTheModelIsToldFromThenOn() => OnUi(async page =>
    {
        var run = await page.CalledAsync("pdf_view_page", new JsonObject { ["page"] = 3 });

        run.AssertCalledOnce("pdf_view_page");
        StringAssert.Contains(run.AnswerToStep(0), "showing page 3");
        StringAssert.Contains(page.Context, "showing page 3 of 3", "what the user now sees is what the model is told");
    });

    [TestMethod]
    [AgentCovers("action:Pdf/Pdf_NextPage")]
    [CoversNode("pdf-ai-act-view-page")]
    public void ViewPage_LeavesTheReaderAsTheNextPageButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Pdf());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Pdf());
        await Laid(byHand);
        await Laid(byAgent);

        byHand.Press("Pdf_NextPage");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).CurrentPage == 2, "the reader shows the next page");
        await byAgent.CalledAsync("pdf_view_page", new JsonObject { ["page"] = 2 });

        Assert.AreEqual(2, ModelOf(byHand).CurrentPage);
        Assert.AreEqual(ModelOf(byHand).CurrentPage, ModelOf(byAgent).CurrentPage);
        Assert.AreEqual(byHand.Context, byAgent.Context, "and so is what the model is told of it");
    });

    // ── Editing the pages: staged, undone as the user's edits are ─────────────

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_set_margins")]
    [CoversNode("pdf-page-margins")]
    public void SetMargins_StagesOneEdit_TheUserCanUndo() => OnUi(async page =>
    {
        var vm = ModelOf(page);
        Assert.IsFalse(vm.IsDirty);

        var run = await page.CalledAsync("pdf_set_margins", new JsonObject { ["top"] = 15, ["bottom"] = 15, ["left"] = 25, ["right"] = 25, ["pages"] = new JsonArray(1, 2) });

        run.AssertCalledOnce("pdf_set_margins");
        StringAssert.Contains(run.AnswerToStep(0), "2 page(s)");
        Assert.IsTrue(vm.IsDirty, "staged on the document, to be written when the user saves");
        StringAssert.Contains(page.Context, "unsaved page edits", "and the model is told so from then on");
        vm.UndoCommand.Execute(null);
        Assert.IsFalse(vm.IsDirty, "one edit, undone");
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_split_pages")]
    [CoversNode("pdf-ai-act-split-pages")]
    public void SplitPages_CutsSheetsIntoPagesOfTheirOwn_AsOneEditTheUserCanUndo() => OnUi(async page =>
    {
        var vm = ModelOf(page);
        Assert.AreEqual(3, vm.PageCount);

        var run = await page.CalledAsync("pdf_split_pages", new JsonObject { ["parts"] = 2, ["pages"] = new JsonArray(1) });

        run.AssertCalledOnce("pdf_split_pages");
        Assert.AreEqual(4, vm.PageCount, "one sheet cut in two, the others left as they were");
        StringAssert.Contains(page.Context, "of 4", "the model is told the document it now has");
        vm.UndoCommand.Execute(null);
        Assert.AreEqual(3, vm.PageCount, "one edit, undone");
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_merge_pages")]
    [CoversNode("pdf-ai-act-merge-pages")]
    public void MergePages_PutsPagesSeveralToASheet_AsOneEditTheUserCanUndo() => OnUi(async page =>
    {
        var vm = ModelOf(page);

        var run = await page.CalledAsync("pdf_merge_pages", new JsonObject { ["per_sheet"] = 2, ["booklet"] = true, ["paper"] = "A4" });

        run.AssertCalledOnce("pdf_merge_pages");
        Assert.AreEqual(2, vm.PageCount, "three pages, padded to four, on one sheet's two sides");
        vm.UndoCommand.Execute(null);
        Assert.AreEqual(3, vm.PageCount, "one edit, undone");
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_edit_image")]
    [CoversNode("pdf-image-edit")]
    public void EditImage_OpensThePagesPictureInTheImageEditor_AndChangesNothingInTheDocument() => OnUi(async page =>
    {
        var run = await page.CalledAsync("pdf_edit_image", new JsonObject { ["page"] = 1 });

        run.AssertCalledOnce("pdf_edit_image");
        Assert.IsFalse(ModelOf(page).IsDirty, "opening it changes nothing");
        Assert.IsFalse(run.AnswerToStep(0).Contains("can't", StringComparison.OrdinalIgnoreCase), run.AnswerToStep(0));
    }, "image-only.pdf");
}
