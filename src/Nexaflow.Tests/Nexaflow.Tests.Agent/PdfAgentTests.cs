using System.Text.Json.Nodes;

using Avalonia.Controls;

using Avalonia.Input;
using Nexaflow.Features.Pdf.Editing;
using Nexaflow.Features.Pdf.ViewModels;
using Nexaflow.Markdown.Pdf.Editing;
using Nexaflow.Session.Services;
using NSubstitute;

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

    // ── Driving the reader as its toolbar is driven ───────────────────────────

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_set_zoom")]
    [AgentCovers("action:Pdf/Pdf_ZoomIn")]
    [AgentCovers("action:Pdf/Pdf_ZoomOut")]
    [AgentCovers("action:Pdf/Pdf_FitWidth")]
    [AgentCovers("action:Pdf/Pdf_FitPage")]
    [CoversNode("pdf-ai-act-set-zoom")]
    public void SetZoom_ZoomsTheReaderAsTheToolbarButtonsDo_AndTheModelIsToldTheZoom() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Pdf());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Pdf());
        await Laid(byHand);
        await Laid(byAgent);

        async Task SameAsync(string button, string mode)
        {
            byHand.Press(button);
            var run = await byAgent.CalledAsync("pdf_set_zoom", new JsonObject { ["mode"] = mode });
            run.AssertCalledOnce("pdf_set_zoom");
            Assert.IsTrue(ModelOf(byHand).Zoom > 0, "the view has said what it is zoomed to");
            Assert.AreEqual(ModelOf(byHand).Zoom, ModelOf(byAgent).Zoom, $"{mode} leaves the reader as {button} does");
            Assert.AreEqual(byHand.Context, byAgent.Context, "and so is what the model is told of it");
        }

        await SameAsync("Pdf_ZoomIn", "in");
        Assert.AreEqual(1.25, ModelOf(byAgent).Zoom, 1e-9);
        StringAssert.Contains(byAgent.Context, "zoomed to 125%");
        await SameAsync("Pdf_ZoomOut", "out");
        await SameAsync("Pdf_FitWidth", "fit_width");
        await SameAsync("Pdf_FitPage", "fit_page");

        var percent = await byAgent.CalledAsync("pdf_set_zoom", new JsonObject { ["percent"] = 150 });
        Assert.AreEqual(1.5, ModelOf(byAgent).Zoom, 1e-9);
        StringAssert.Contains(percent.AnswerToStep(0), "150%");

        var both = await byAgent.CalledAsync("pdf_set_zoom", new JsonObject { ["percent"] = 150, ["mode"] = "in" });
        StringAssert.Contains(both.AnswerToStep(0), "either");
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_show_find")]
    [AgentCovers("action:Pdf/Pdf_Find")]
    [AgentCovers("action:Pdf/Pdf_FindNext")]
    [AgentCovers("action:Pdf/Pdf_FindPrevious")]
    [CoversNode("pdf-ai-act-show-find")]
    public void ShowFind_LooksAsTheFindBarDoes_AndStepsThroughThePlaces() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Pdf());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Pdf());
        await Laid(byHand);
        await Laid(byAgent);

        byHand.TypeInto("Pdf_Find", "page");
        byHand.Press("Pdf_FindNext");
        await byAgent.CalledAsync("pdf_show_find", new JsonObject { ["query"] = "page" });
        Assert.AreNotEqual(string.Empty, ModelOf(byHand).FindStatus, "the bar says where the search stands");
        Assert.AreEqual(ModelOf(byHand).FindStatus, ModelOf(byAgent).FindStatus);
        Assert.AreEqual(byHand.Context, byAgent.Context, "and so is what the model is told of it");
        StringAssert.Contains(byAgent.Context, "looking for \"page\"");

        byHand.Press("Pdf_FindNext");
        await byAgent.CalledAsync("pdf_show_find");
        Assert.AreEqual(ModelOf(byHand).FindStatus, ModelOf(byAgent).FindStatus, "next steps on");
        Assert.AreEqual(byHand.Context, byAgent.Context);

        byHand.Press("Pdf_FindPrevious");
        await byAgent.CalledAsync("pdf_show_find", new JsonObject { ["step"] = "previous" });
        Assert.AreEqual(ModelOf(byHand).FindStatus, ModelOf(byAgent).FindStatus, "previous steps back");
        Assert.AreEqual(byHand.Context, byAgent.Context);

        await byAgent.CalledAsync("pdf_show_find", new JsonObject { ["step"] = "clear" });
        Assert.AreEqual(string.Empty, ModelOf(byAgent).FindStatus, "cleared, the bar shows no places");
        Assert.IsFalse(byAgent.Context.Contains("find bar"));
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_view_page")]
    [AgentCovers("action:Pdf/Pdf_PreviousPage")]
    [AgentCovers("action:Pdf/Pdf_PageNumber")]
    [CoversNode("pdf-ai-act-view-page")]
    public void ViewPage_LeavesTheReaderAsThePreviousPageButtonAndThePageBoxDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Pdf());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Pdf());
        await Laid(byHand);
        await Laid(byAgent);

        // The page box takes a page once the user has typed it and pressed Enter.
        byHand.TypeInto("Pdf_PageNumber", "3");
        byHand.Named<TextBox>("Pdf_PageNumber").RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        await byHand.SettleUntilAsync(() => ModelOf(byHand).CurrentPage == 3, "the page box turns the reader to the page");
        await byAgent.CalledAsync("pdf_view_page", new JsonObject { ["page"] = 3 });
        Assert.AreEqual(ModelOf(byHand).CurrentPage, ModelOf(byAgent).CurrentPage);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        byHand.Press("Pdf_PreviousPage");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).CurrentPage == 2, "the reader shows the previous page");
        await byAgent.CalledAsync("pdf_view_page", new JsonObject { ["page"] = 2 });
        Assert.AreEqual(2, ModelOf(byAgent).CurrentPage);
        Assert.AreEqual(byHand.Context, byAgent.Context, "and so is what the model is told of it");
    });

    // ── Undo, redo and saving ─────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_undo")]
    [AgentCovers("tool:Pdf/pdf_redo")]
    [AgentCovers("action:Pdf/Pdf_Undo")]
    [AgentCovers("action:Pdf/Pdf_Redo")]
    [CoversNode("pdf-ai-act-undo")]
    [CoversNode("pdf-ai-act-redo")]
    public void UndoAndRedo_StepThroughTheEdits_AsTheButtonsDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Pdf());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Pdf());
        await Laid(byHand);
        await Laid(byAgent);
        var cut = new JsonObject { ["parts"] = 2, ["pages"] = new JsonArray(1) };
        await byHand.CalledAsync("pdf_split_pages", (JsonObject)cut.DeepClone());
        await byAgent.CalledAsync("pdf_split_pages", (JsonObject)cut.DeepClone());
        Assert.AreEqual(4, ModelOf(byAgent).PageCount);

        byHand.Press("Pdf_Undo");
        var undone = await byAgent.CalledAsync("pdf_undo");
        undone.AssertCalledOnce("pdf_undo");
        Assert.AreEqual(3, ModelOf(byAgent).PageCount);
        Assert.AreEqual(ModelOf(byHand).PageCount, ModelOf(byAgent).PageCount);
        Assert.AreEqual(ModelOf(byHand).IsDirty, ModelOf(byAgent).IsDirty);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var nothing = await byAgent.CalledAsync("pdf_undo");
        StringAssert.Contains(nothing.AnswerToStep(0), "no edit to undo");

        byHand.Press("Pdf_Redo");
        var again = await byAgent.CalledAsync("pdf_redo");
        again.AssertCalledOnce("pdf_redo");
        Assert.AreEqual(4, ModelOf(byAgent).PageCount);
        Assert.AreEqual(ModelOf(byHand).PageCount, ModelOf(byAgent).PageCount);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_save")]
    [AgentCovers("action:Pdf/Pdf_Save")]
    [CoversNode("pdf-ai-act-save")]
    public void Save_WritesTheEditsOverTheFile_AsTheSaveButtonDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Pdf().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Pdf().OnACopy());
        await Laid(byHand);
        await Laid(byAgent);
        var cut = new JsonObject { ["parts"] = 2, ["pages"] = new JsonArray(1) };
        await byHand.CalledAsync("pdf_split_pages", (JsonObject)cut.DeepClone());
        await byAgent.CalledAsync("pdf_split_pages", (JsonObject)cut.DeepClone());
        Assert.IsTrue(ModelOf(byAgent).IsDirty);

        byHand.Press("Pdf_Save");
        await byHand.SettleUntilAsync(() => !ModelOf(byHand).IsDirty, "the button writes the edits");
        var answer = await byAgent.AskedFirstAsync("pdf_save", null, () => ModelOf(byAgent).IsDirty);

        StringAssert.Contains(answer, "Saved");
        await byAgent.SettleUntilAsync(() => !ModelOf(byAgent).IsDirty, "the edits are written");
        Assert.AreEqual(ModelOf(byHand).PageCount, ModelOf(byAgent).PageCount);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var nothing = await byAgent.CalledAsync("pdf_save");
        StringAssert.Contains(nothing.AnswerToStep(0), "no unsaved edits");
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_save_as")]
    [AgentCovers("action:Pdf/Pdf_SaveAs")]
    [CoversNode("pdf-ai-act-save-as")]
    public void SaveAs_WritesANewFile_AsTheSaveAsButtonDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var handFolder  = TestTemp.CreateSubdirectory("pdf-saveas-hand-").FullName;
        var agentFolder = TestTemp.CreateSubdirectory("pdf-saveas-agent-").FullName;
        var pickers = Substitute.For<IFilePickers>();
        pickers.PickSaveFileAsync(default, default!, default!, default!, default, default, default)
               .ReturnsForAnyArgs(Task.FromResult<string?>(Path.Combine(handFolder, "hand.pdf")));
        var (runtime, _) = AgentTest.Windowed(pickers: pickers);
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Pdf().OnACopy(), runtime);
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Pdf().OnACopy());
        await Laid(byHand);
        await Laid(byAgent);
        var cut = new JsonObject { ["parts"] = 2, ["pages"] = new JsonArray(1) };
        await byHand.CalledAsync("pdf_split_pages", (JsonObject)cut.DeepClone());
        await byAgent.CalledAsync("pdf_split_pages", (JsonObject)cut.DeepClone());

        byHand.Press("Pdf_SaveAs");
        await byHand.SettleUntilAsync(() => File.Exists(Path.Combine(handFolder, "hand.pdf")) && !ModelOf(byHand).IsDirty, "the button writes the new file");

        var target = Path.Combine(agentFolder, "agent.pdf");
        var answer = await byAgent.AskedFirstAsync("pdf_save_as", new JsonObject { ["path"] = target }, () => !File.Exists(target));
        StringAssert.Contains(answer, "Saved");
        await byAgent.SettleUntilAsync(() => File.Exists(target) && !ModelOf(byAgent).IsDirty, "the new file is written");
        Assert.AreEqual(new FileInfo(Path.Combine(handFolder, "hand.pdf")).Length, new FileInfo(target).Length, "the same document as the button writes");

        var there = await byAgent.CalledAsync("pdf_save_as", new JsonObject { ["path"] = target });
        StringAssert.Contains(there.AnswerToStep(0), "already exists");
        var notPdf = await byAgent.CalledAsync("pdf_save_as", new JsonObject { ["path"] = Path.Combine(agentFolder, "agent.txt") });
        StringAssert.Contains(notPdf.AnswerToStep(0), ".pdf");
    });

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_extract_images")]
    [AgentCovers("action:Pdf/Pdf_ExtractImages")]
    [CoversNode("pdf-ai-act-extract-images")]
    public void ExtractImages_WritesWhatTheButtonWrites_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var handFolder  = TestTemp.CreateSubdirectory("pdf-images-hand-").FullName;
        var agentFolder = TestTemp.CreateSubdirectory("pdf-images-agent-").FullName;
        var pickers = Substitute.For<IFilePickers>();
        pickers.PickFolderAsync(default, default!, default, default).ReturnsForAnyArgs(Task.FromResult<string?>(handFolder));
        var (runtime, _) = AgentTest.Windowed(tasks: new BackgroundActivityManager(TestRuntimes.CurrentUi()), pickers: pickers);
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Pdf("image-only.pdf"), runtime);
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Pdf("image-only.pdf"));
        await Laid(byHand);
        await Laid(byAgent);

        byHand.Press("Pdf_ExtractImages");
        await byHand.SettleUntilAsync(() => Directory.EnumerateFiles(handFolder, "*", SearchOption.AllDirectories).Any(), "the button writes the images");

        var write = new JsonObject { ["folder"] = agentFolder };
        await byAgent.AskedFirstAsync("pdf_extract_images", write, () => !Directory.EnumerateFiles(agentFolder, "*", SearchOption.AllDirectories).Any());
        await byAgent.SettleUntilAsync(() => Directory.EnumerateFiles(agentFolder, "*", SearchOption.AllDirectories).Any(), "the images are written");
        Func<string, string[]> written = folder => [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file)).Order()];
        CollectionAssert.AreEqual(written(handFolder), written(agentFolder), "the same files as the button writes");

        var missing = await byAgent.CalledAsync("pdf_extract_images", new JsonObject { ["folder"] = Path.Combine(agentFolder, "nowhere") });
        StringAssert.Contains(missing.AnswerToStep(0), "There is no folder");
    });



    [TestMethod]
    [AgentCovers("ai:pdf-ai-act-convert")]
    [CoversNode("pdf-ai-act-convert")]
    public void Convert_IsNotOffered_WhereTheAppConvertsNothing_AsTheButtonIsNotShown() => OnUi(async page =>
    {
        // The convert button shows only where the document converts into something here; the tool is offered on the same terms.
        Assert.IsFalse(ModelOf(page).CanConvert);
        Assert.IsFalse(page.Tools.Any(tool => tool.Name == "pdf_convert"));
        await Task.CompletedTask;
    });

    // ── The Pages tab's Size ──────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Pdf/pdf_set_page_size")]
    [AgentCovers("action:Pdf/Pdf_Size_Paper")]
    [AgentCovers("action:Pdf/Pdf_Size_Orientation")]
    [AgentCovers("action:Pdf/Pdf_Size_Fit")]
    [CoversNode("pdf-ai-act-set-page-size")]
    public void SetPageSize_SetsPagesOnPaper_AsTheSizeSheetDoes_AsOneEditTheUserCanUndo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Pdf());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Pdf());
        await Laid(byHand);
        await Laid(byAgent);

        var panel = ModelOf(byHand).PagesPanel;
        byHand.Press("Pdf_SheetEdit");
        byHand.Pick("Pdf_Sheet_Edit", panel.SheetEdits.Single(edit => edit.Value == PdfSheetEdit.Size));
        byHand.Pick("Pdf_Size_Paper", panel.SizePapers.Single(paper => paper.Value?.Key == "A5"));
        byHand.Pick("Pdf_Size_Orientation", panel.SizeOrientations.Single(way => way.Value == PdfOrientation.Landscape));
        byHand.Pick("Pdf_Size_Fit", panel.SizeFits.Single(fit => fit.Value == PdfContentFit.Keep));
        byHand.Press("Pdf_Sheet_Apply");

        var run = await byAgent.CalledAsync("pdf_set_page_size", new JsonObject { ["paper"] = "A5", ["orientation"] = "landscape", ["fit"] = "keep" });

        run.AssertCalledOnce("pdf_set_page_size");
        Assert.IsTrue(ModelOf(byHand).IsDirty && ModelOf(byAgent).IsDirty, "staged on the document, to be written when the user saves");
        for (var at = 0; at < 3; at++)
            Assert.AreEqual(ModelOf(byHand).PageSizeAt(at), ModelOf(byAgent).PageSizeAt(at), $"page {at + 1} is on the paper the sheet sets it on");
        Assert.AreEqual(byHand.Context, byAgent.Context);

        ModelOf(byAgent).UndoCommand.Execute(null);
        Assert.IsFalse(ModelOf(byAgent).IsDirty, "one edit, undone");

        var custom = await byAgent.CalledAsync("pdf_set_page_size", new JsonObject { ["width"] = 100, ["height"] = 200, ["pages"] = new JsonArray(2) });
        StringAssert.Contains(custom.AnswerToStep(0), "100 × 200 mm");
        var neither = await byAgent.CalledAsync("pdf_set_page_size", new JsonObject());
        StringAssert.Contains(neither.AnswerToStep(0), "Name a 'paper'");
    });
}
