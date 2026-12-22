using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;

using Nexaflow.Features.Writing.Docx;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.Tests.Runtimes;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on a Word document's formatting palette: list_formatting names what the page's toolbar offers where the caret stands,
/// select_text puts the caret on words, and apply_formatting sets a control - font, size, colour, bold, italic, underline, paragraph style -
/// as using that control by hand does, once the user allows it.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("writing-ai-act")]
public class WritingFormattingAgentTests
{
    private const string Body =
        "<w:p><w:r><w:t>Dear Ada,</w:t></w:r></w:p><w:p><w:r><w:t>The cafe opens at nine.</w:t></w:r></w:p>";

    private static WritingViewModel ModelOf(OpenedPage page) => (WritingViewModel)page.ViewModel;

    /// <summary>A Word document of the test's own, written as Word writes a package.</summary>
    private static string Docx()
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("agent-writing-docx-").FullName, "letter.docx");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        void Part(string at, string text)
        {
            using var stream = zip.CreateEntry(at).Open();
            stream.Write(Encoding.UTF8.GetBytes(text));
        }

        Part("[Content_Types].xml",
             "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
             + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
             + "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>"
             + "<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/></Types>");
        Part("_rels/.rels",
             "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
             + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
        Part("word/_rels/document.xml.rels",
             "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
             + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
        Part("word/styles.xml",
             "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:styles xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">"
             + "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>"
             + "<w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"heading 1\"/></w:style></w:styles>");
        Part("word/document.xml",
             "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>"
             + Body + "</w:body></w:document>");
        return path;
    }

    private static PageSample Letter()
    {
        // The page as shipped only reads Word documents; this one may be written in.
        var path = Docx();
        return new("Writing", new Dictionary<string, string> { ["path"] = path })
        {
            OnDoubles = runtime => new WritingViewModel(new DocxWritingFormat { CanBeEdited = true }, path, runtime.ShellServices, VirtualFileSystem.Instance),
        };
    }

    private static void OnLetter(Func<OpenedPage, Task> body) => AgentTest.OnUi(Letter(), body);

    private static string Source(OpenedPage page) => ModelOf(page).Source;

    /// <summary>The toolbar control <paramref name="id"/> as the page draws it, once the toolbar has been asked again for where the caret now stands.</summary>
    private static async Task<T> ReachAsync<T>(OpenedPage page, string id) where T : Control
    {
        T? found = null;
        await page.SettleUntilAsync(() =>
        {
            try { found = page.Named<T>(id); return true; }
            catch (AssertFailedException) { return false; }
        }, $"the toolbar never offered {id}");
        return found!;
    }

    /// <summary>Two pages over a letter each, the first worked by hand and the second by the assistant: editing started on both, and the same words picked out.</summary>
    private static async Task<(OpenedPage Hand, OpenedPage Agent)> TwoPickedAsync(string words = "Ada")
    {
        var byHand  = await OpenedPage.OpenAsync(Letter());
        var byAgent = await OpenedPage.OpenAsync(Letter());

        byHand.Press("Writing_Edit");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).IsEditing, "editing starts");
        ModelOf(byHand).Editor.Select(Source(byHand).IndexOf(words, StringComparison.Ordinal), words.Length);

        var picked = await byAgent.CalledAsync("select_text", new JsonObject { ["query"] = words });
        StringAssert.Contains(picked.AnswerToStep(0), $"\"{words}\"");
        Assert.AreEqual(ModelOf(byHand).Editor.SelectedText(), ModelOf(byAgent).Editor.SelectedText(), "the same words are picked out");
        return (byHand, byAgent);
    }

    private static void Enter(TextBox box) =>
        box.RaiseEvent(new global::Avalonia.Input.KeyEventArgs { RoutedEvent = global::Avalonia.Input.InputElement.KeyDownEvent, Key = global::Avalonia.Input.Key.Enter });

    /// <summary>Types <paramref name="value"/> into the toolbar's box <paramref name="id"/> and presses Enter, as a person does.</summary>
    private static async Task TypeAndEnterAsync(OpenedPage page, string id, string value)
    {
        var box = await ReachAsync<TextBox>(page, id);
        box.Text = value;
        Enter(box);
        page.Settle();
    }

    private static async Task SameSourceAsync(OpenedPage byHand, OpenedPage byAgent, string wrote)
    {
        byHand.Settle();
        byAgent.Settle();
        StringAssert.Contains(Source(byAgent), wrote, "the document says what was set");
        Assert.AreEqual(Source(byHand), Source(byAgent), "the toolbar and the tool write the same document");
        await Task.CompletedTask;
    }

    [TestMethod]
    [AgentCovers("tool:Writing/list_formatting")]
    [AgentCovers("tool:Writing/select_text")]
    [CoversNode("writing-ai-act-select-text")]
    [CoversNode("writing-ai-act-list-formatting")]
    public void SelectText_PicksOutWhatDraggingAcrossItDoes_AndListFormattingNamesWhatThePageOffersThere() => OnLetter(async page =>
    {
        var none = await page.CalledAsync("list_formatting", new JsonObject());
        StringAssert.Contains(none.AnswerToStep(0), "paste", "with nothing picked out the page offers only the clipboard");
        Assert.IsFalse(none.AnswerToStep(0).Contains("docx-bold"));

        var picked = await page.CalledAsync("select_text", new JsonObject { ["query"] = "cafe" });
        StringAssert.Contains(picked.AnswerToStep(0), "\"cafe\"");
        Assert.AreEqual("cafe", ModelOf(page).Editor.SelectedText());

        var listed = (await page.CalledAsync("list_formatting", new JsonObject())).AnswerToStep(0);
        foreach (var id in new[] { "docx-font", "docx-size", "docx-bold", "docx-italic", "docx-underline", "docx-color", "docx-style", "docx-align" })
            StringAssert.Contains(listed, id);

        var second = await page.CalledAsync("select_text", new JsonObject { ["query"] = "[A-Za-z]{3,}", ["regex"] = true, ["occurrence"] = 2 });
        Assert.AreEqual("Ada", ModelOf(page).Editor.SelectedText(), second.AnswerToStep(0));
        StringAssert.Contains(second.AnswerToStep(0), "match 2 of 6");

        var tooFar = await page.CalledAsync("select_text", new JsonObject { ["query"] = "Ada", ["occurrence"] = 5 });
        StringAssert.Contains(tooFar.AnswerToStep(0), "only 1 match");
        var missing = await page.CalledAsync("select_text", new JsonObject { ["query"] = "zebra" });
        StringAssert.Contains(missing.AnswerToStep(0), "not in the document");

        var all = await page.CalledAsync("select_text", new JsonObject { ["all"] = true });
        StringAssert.Contains(all.AnswerToStep(0), "whole document");
        Assert.IsTrue(ModelOf(page).Editor.HasSelection);
    });

    [TestMethod]
    [AgentCovers("tool:Writing/apply_formatting")]
    [AgentCovers("action:Writing/Writing_Formatting")]
    [CoversNode("writing-ai-act-apply-formatting")]
    public void Bold_AndItalic_AreSetAsTheirToolbarButtonsSetThem_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoPickedAsync();
        using var _ = byHand;
        using var __ = byAgent;

        byHand.Press("Diagram_Ribbon_docx-bold.on");
        var before = Source(byAgent);
        await byAgent.AskedFirstAsync("apply_formatting", new JsonObject { ["control"] = "docx-bold" }, () => Source(byAgent) == before);
        await SameSourceAsync(byHand, byAgent, "<w:b/>");

        (await ReachAsync<Button>(byHand, "Diagram_Ribbon_docx-italic.on")).RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        byHand.Settle();
        var italic = await byAgent.CalledAsync("apply_formatting", new JsonObject { ["control"] = "docx-italic" }, approver: new RecordingApprover { BatchResult = true });
        StringAssert.Contains(italic.AnswerToStep(0), "Italic");
        await SameSourceAsync(byHand, byAgent, "<w:i/>");

        var listed = (await byAgent.CalledAsync("list_formatting", new JsonObject())).AnswerToStep(0);
        StringAssert.Contains(listed, "docx-bold | Bold | choice | now: on");
    });

    [TestMethod]
    [AgentCovers("tool:Writing/apply_formatting")]
    [AgentCovers("action:Writing/Writing_Formatting")]
    [CoversNode("writing-ai-act-apply-formatting")]
    public void FontAndSize_AreEnteredAsTheToolbarsBoxesTakeThem_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoPickedAsync();
        using var _ = byHand;
        using var __ = byAgent;

        await TypeAndEnterAsync(byHand, "Diagram_Ribbon_docx-size", "14");
        var before = Source(byAgent);
        await byAgent.AskedFirstAsync("apply_formatting", new JsonObject { ["control"] = "docx-size", ["value"] = "14" }, () => Source(byAgent) == before);
        await SameSourceAsync(byHand, byAgent, "w:val=\"28\"");

        await TypeAndEnterAsync(byHand, "Diagram_Ribbon_docx-font", "Georgia");
        await byAgent.CalledAsync("apply_formatting", new JsonObject { ["control"] = "docx-font", ["value"] = "Georgia" }, approver: new RecordingApprover { BatchResult = true });
        await SameSourceAsync(byHand, byAgent, "Georgia");

        var refused = await byAgent.CalledAsync("apply_formatting", new JsonObject { ["control"] = "docx-size", ["value"] = "0" }, approver: new RecordingApprover { BatchResult = true });
        StringAssert.Contains(refused.AnswerToStep(0), "not a value");
    });

    [TestMethod]
    [AgentCovers("tool:Writing/apply_formatting")]
    [AgentCovers("action:Writing/Writing_Formatting")]
    [CoversNode("writing-ai-act-apply-formatting")]
    public void ColourAndUnderline_AreChosenAsTheirToolbarListsChooseThem_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoPickedAsync();
        using var _ = byHand;
        using var __ = byAgent;

        byHand.Press("Diagram_Ribbon_docx-color");
        byHand.Press("Diagram_Ribbon_docx-color.FF0000");
        var before = Source(byAgent);
        await byAgent.AskedFirstAsync("apply_formatting", new JsonObject { ["control"] = "docx-color", ["value"] = "FF0000" }, () => Source(byAgent) == before);
        await SameSourceAsync(byHand, byAgent, "FF0000");

        byHand.Press("Diagram_Ribbon_docx-underline");
        byHand.Press("Diagram_Ribbon_docx-underline.double");
        await byAgent.CalledAsync("apply_formatting", new JsonObject { ["control"] = "docx-underline", ["value"] = "double" }, approver: new RecordingApprover { BatchResult = true });
        await SameSourceAsync(byHand, byAgent, "w:val=\"double\"");

        var wrong = await byAgent.CalledAsync("apply_formatting", new JsonObject { ["control"] = "docx-color", ["value"] = "mauve" }, approver: new RecordingApprover { BatchResult = true });
        StringAssert.Contains(wrong.AnswerToStep(0), "not an option");
    });

    [TestMethod]
    [AgentCovers("tool:Writing/apply_formatting")]
    [AgentCovers("action:Writing/Writing_Formatting")]
    [CoversNode("writing-ai-act-apply-formatting")]
    public void ParagraphStyleAndAlignment_AreSetAsTheToolbarSetsThem_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoPickedAsync();
        using var _ = byHand;
        using var __ = byAgent;

        await TypeAndEnterAsync(byHand, "Diagram_Ribbon_docx-style", "heading 1");
        var before = Source(byAgent);
        await byAgent.AskedFirstAsync("apply_formatting", new JsonObject { ["control"] = "docx-style", ["value"] = "heading 1" }, () => Source(byAgent) == before);
        await SameSourceAsync(byHand, byAgent, "Heading1");

        byHand.Press("Diagram_Ribbon_docx-align.center");
        await byAgent.CalledAsync("apply_formatting", new JsonObject { ["control"] = "docx-align", ["value"] = "center" }, approver: new RecordingApprover { BatchResult = true });
        await SameSourceAsync(byHand, byAgent, "w:jc");

        var unknown = await byAgent.CalledAsync("apply_formatting", new JsonObject { ["control"] = "docx-nothing" }, approver: new RecordingApprover { BatchResult = true });
        StringAssert.Contains(unknown.AnswerToStep(0), "No control");
    });

    [TestMethod]
    [AgentCovers("tool:Writing/select_text")]
    public void SelectAll_PicksOutWhatSelectAllDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(Letter());
        using var byAgent = await OpenedPage.OpenAsync(Letter());

        ModelOf(byHand).Editor.SelectAll();
        await byAgent.CalledAsync("select_text", new JsonObject { ["all"] = true });

        Assert.AreEqual(ModelOf(byHand).Editor.SelectedText(), ModelOf(byAgent).Editor.SelectedText());
        Assert.IsTrue(ModelOf(byAgent).Editor.HasSelection);
    });
}
