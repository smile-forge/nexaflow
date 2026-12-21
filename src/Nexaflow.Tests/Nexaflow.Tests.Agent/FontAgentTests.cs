using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Nexaflow.Features.Font.ViewModels;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the font page, over the shared sample fonts (<c>font/nexaflow-test.*</c>): what the model is told of the compare
/// list, that its tools give it a listed font's details and a picture of its letters, and that its search marks the fonts it chose.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("font-ai-act")]
public class FontAgentTests
{
    private static FontViewModel ModelOf(OpenedPage page) => (FontViewModel)page.ViewModel;

    private static void OnUi(PageSample sample, Func<OpenedPage, Task> body) => AgentTest.OnUi(sample, body);

    /// <summary>The page comparing the TrueType and the OpenType sample.</summary>
    private static PageSample Pair => PageSamples.Font() with
    {
        Params = new Dictionary<string, string>
        {
            ["paths"] = TestSampleData.Path("font", "nexaflow-test.ttf") + "|" + TestSampleData.Path("font", "nexaflow-test.otf"),
        },
    };

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Font")]
    [CoversNode("font-ai-context")]
    public void TheModelIsToldTheFontsCompared_AndWhichIsSelected() => OnUi(Pair, async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("Two test fonts."));

        var told = asked.Instructions();
        var fonts = ModelOf(page).Fonts;
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "comparing 2 font(s)");
        StringAssert.Contains(told, $"1. {fonts[0].DisplayName} [from file] (selected);");
        StringAssert.Contains(told, $"2. {fonts[1].DisplayName} [from file];");
        StringAssert.Contains(told, $"\"{ModelOf(page).Options.PreviewText}\"");
    });

    // ── Details and looks ─────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Font/get_font_details")]
    [CoversNode("font-ai-act-get-font-details")]
    public void GetFontDetails_ReadsAnyListedFont_AndChangesNothingOnThePage() => OnUi(Pair, async page =>
    {
        var second = ModelOf(page).Fonts[1];

        var run = await page.CalledAsync("get_font_details", new JsonObject { ["font"] = "2" });

        run.AssertCalledOnce("get_font_details");
        StringAssert.Contains(run.AnswerToStep(0), $"Details for \"{second.DisplayName}\"");
        Assert.AreSame(ModelOf(page).Fonts[0], ModelOf(page).SelectedFont, "reading a font does not select it");

        var unknown = await page.CalledAsync("get_font_details", new JsonObject { ["font"] = "Garamond" });

        StringAssert.Contains(unknown.AnswerToStep(0), "No font matched that reference.");
    });

    [TestMethod]
    [AgentCovers("tool:Font/render_font_preview")]
    [CoversNode("font-ai-act-render-font-preview")]
    public void RenderFontPreview_ShowsTheModelTheLettersItAskedFor() => OnUi(Pair, async page =>
    {
        var run = await page.CalledAsync("render_font_preview",
            new JsonObject { ["font"] = "1", ["text"] = "Waffle", ["size"] = 40 }, seesPictures: true);

        run.AssertCalledOnce("render_font_preview");
        StringAssert.Contains(run.AnswerToStep(0), $"An image of \"Waffle\" rendered in {ModelOf(page).Fonts[0].DisplayName}");
        StringAssert.Contains(run.AnswerToStep(0), "at 40pt");
        var attached = run.Model.Conversations[1].SelectMany(message => message.Attachments ?? []).Single();
        CollectionAssert.AreEqual(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, attached.Bytes.Take(4).ToArray(), "a PNG, signature and all");
    });

    // ── Searching: what a page gets by being searchable ───────────────────────

    [TestMethod]
    [AgentCovers("tool:Font/search_page")]
    [CoversNode("font-ai-act")]
    public void SearchPage_FindsFontsByName_AndMarksNothing() => OnUi(Pair, async page =>
    {
        var query = ModelOf(page).Fonts[0].DisplayName.Split(' ')[0];

        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = query });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "2 match(es)");
        Assert.IsFalse(ModelOf(page).IsSearchActive, "searching to look is not searching to show");
        Assert.IsFalse(ModelOf(page).Fonts.Any(font => font.IsSearchHit));
    });

    [TestMethod]
    [AgentCovers("tool:Font/show_search_results")]
    [CoversNode("font-ai-act")]
    public void ShowSearchResults_MarksTheFontTheModelKept_AndSelectsIt() => OnUi(Pair, async page =>
    {
        var query = ModelOf(page).Fonts[0].DisplayName.Split(' ')[0];
        var model = ModelPlays.Deciding((step, lastAnswer) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", new JsonObject { ["query"] = query }.ToJsonString()),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", $$"""{"ids":["{{Regex.Matches(lastAnswer, @"id=(\S+)")[1].Groups[1].Value}}"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me the second one.", model);

        Assert.AreEqual(3, run.Steps, "the search, the choice, then the model is told what the choice did");
        StringAssert.Contains(run.AnswerToStep(1), "Showing 1 result(s)");
        CollectionAssert.AreEqual(new[] { false, true }, ModelOf(page).Fonts.Select(font => font.IsSearchHit).ToArray());
        Assert.AreSame(ModelOf(page).Fonts[1], ModelOf(page).SelectedFont);
    });

    // ── Choosing a font, a face, a page of the glyph map ──────────────────────

    /// <summary>The page with Segoe UI added to it — an installed family, many faces and a glyph map of several pages.</summary>
    private static async Task<FontItemViewModel> WithSegoeUiAsync(OpenedPage page)
    {
        var run = await page.CalledAsync("add_installed_font", new JsonObject { ["family"] = "Segoe UI" });
        run.AssertCalledOnce("add_installed_font");
        await page.SettleUntilAsync(() => ModelOf(page).SelectedFont is { Faces.Count: > 1 }, "the faces of the family are read");
        return ModelOf(page).SelectedFont!;
    }

    [TestMethod]
    [AgentCovers("action:Font/FontList")]
    [AgentCovers("tool:Font/show_font")]
    [CoversNode("font-ai-act-show-font")]
    public void ShowFont_SelectsTheFontAsAClickOnItsRowDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(Pair);
        using var byAgent = await OpenedPage.OpenAsync(Pair);

        byHand.Pick("FontList", ModelOf(byHand).Fonts[1]);
        var run = await byAgent.CalledAsync("show_font", new JsonObject { ["font"] = "2" });

        run.AssertCalledOnce("show_font");
        Assert.AreEqual(1, ModelOf(byHand).Fonts.IndexOf(ModelOf(byHand).SelectedFont!));
        Assert.AreEqual(ModelOf(byHand).Fonts.IndexOf(ModelOf(byHand).SelectedFont!), ModelOf(byAgent).Fonts.IndexOf(ModelOf(byAgent).SelectedFont!));
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var unknown = await byAgent.CalledAsync("show_font", new JsonObject { ["font"] = "Garamond" });
        StringAssert.Contains(unknown.AnswerToStep(0), "No font matched that reference.");
    });

    [TestMethod]
    [AgentCovers("action:Font/FontFaceChip")]
    [CoversNode("font-ai-act-show-font")]
    public void ShowFont_ChoosesTheFaceAsItsChipDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Font());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Font());
        var handFont  = await WithSegoeUiAsync(byHand);
        var agentFont = await WithSegoeUiAsync(byAgent);

        var second = handFont.Faces[1];
        byHand.PressOnRow("FontFaceChip", row => row == second);
        var run = await byAgent.CalledAsync("show_font", new JsonObject { ["font"] = "Segoe UI", ["face"] = "2" });

        run.AssertCalledOnce("show_font");
        StringAssert.Contains(run.AnswerToStep(0), $"2. {second.ChipLabel} (shown)");
        Assert.AreEqual(1, handFont.Faces.ToList().IndexOf(handFont.SelectedFace!));
        Assert.AreEqual(handFont.Faces.ToList().IndexOf(handFont.SelectedFace!), agentFont.Faces.ToList().IndexOf(agentFont.SelectedFace!));
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var byName = await byAgent.CalledAsync("show_font", new JsonObject { ["face"] = second.ChipLabel });
        StringAssert.Contains(byName.AnswerToStep(0), "(shown)");
        var none = await byAgent.CalledAsync("show_font", new JsonObject { ["face"] = "Wingdings Extra Wide" });
        StringAssert.Contains(none.AnswerToStep(0), "has no face");
    });

    [TestMethod]
    [AgentCovers("action:Font/FontGlyphNextPage")]
    [AgentCovers("action:Font/FontGlyphPrevPage")]
    [CoversNode("font-ai-act-show-font")]
    public void ShowFont_TurnsTheGlyphMapAsPrevAndNextDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Font());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Font());
        var handFont  = await WithSegoeUiAsync(byHand);
        var agentFont = await WithSegoeUiAsync(byAgent);
        Assert.IsTrue(handFont.GlyphPageCount > 1, "Segoe UI maps more than a page of characters");

        byHand.Press("FontGlyphNextPage");
        var next = await byAgent.CalledAsync("show_font", new JsonObject { ["glyph_page"] = 2 });
        next.AssertCalledOnce("show_font");
        Assert.AreEqual(1, handFont.GlyphPage);
        Assert.AreEqual(handFont.GlyphPage, agentFont.GlyphPage);
        Assert.AreEqual(handFont.GlyphPageLabel, agentFont.GlyphPageLabel);

        byHand.Press("FontGlyphPrevPage");
        await byAgent.CalledAsync("show_font", new JsonObject { ["glyph_page"] = 1 });
        Assert.AreEqual(0, handFont.GlyphPage);
        Assert.AreEqual(handFont.GlyphPage, agentFont.GlyphPage);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var beyond = await byAgent.CalledAsync("show_font", new JsonObject { ["glyph_page"] = 999 });
        StringAssert.Contains(beyond.AnswerToStep(0), "page(s)");
        Assert.AreEqual(0, agentFont.GlyphPage, "a page that is not there turns nothing");
    });

    [TestMethod]
    [AgentCovers("tool:Font/read_glyph_map")]
    [CoversNode("font-ai-act-read-glyph-map")]
    public void ReadGlyphMap_ReadsAPageOfCharacters_WithoutTurningTheMap() => UiTurns.OnUi(async () =>
    {
        using var page = await OpenedPage.OpenAsync(PageSamples.Font());
        var font = await WithSegoeUiAsync(page);

        var run = await page.CalledAsync("read_glyph_map", new JsonObject { ["page"] = 2 });

        run.AssertCalledOnce("read_glyph_map");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "page 2 of");
        var cells = font.GlyphsOnPage(1);
        StringAssert.Contains(answer, $"{cells[0].Label} {cells[0].Text}");
        StringAssert.Contains(answer, $"{cells[^1].Label} {cells[^1].Text}");
        Assert.AreEqual(0, font.GlyphPage, "reading a page does not turn to it");

        var beyond = await page.CalledAsync("read_glyph_map", new JsonObject { ["page"] = 999 });
        StringAssert.Contains(beyond.AnswerToStep(0), "page(s)");
    });

    // ── The preview ───────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("action:Font/FontPreviewInput")]
    [AgentCovers("action:Font/FontSizeSlider")]
    [AgentCovers("tool:Font/set_font_preview")]
    [CoversNode("font-ai-act-set-font-preview")]
    public void SetFontPreview_SetsTheTextAndSizeAsTheBoxAndSliderDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(Pair);
        using var byAgent = await OpenedPage.OpenAsync(Pair);

        byHand.TypeInto("FontPreviewInput", "Quick brown waffles");
        byHand.Slide("FontSizeSlider", 40);
        var run = await byAgent.CalledAsync("set_font_preview", new JsonObject { ["text"] = "Quick brown waffles", ["size"] = 40 });

        run.AssertCalledOnce("set_font_preview");
        Assert.AreEqual(ModelOf(byHand).Options.PreviewText, ModelOf(byAgent).Options.PreviewText);
        Assert.AreEqual(ModelOf(byHand).Options.PreviewSizePt, ModelOf(byAgent).Options.PreviewSizePt);
        Assert.AreEqual(40, ModelOf(byAgent).Options.PreviewSizePt);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var huge = await byAgent.CalledAsync("set_font_preview", new JsonObject { ["size"] = 5000 });
        Assert.AreEqual(120, ModelOf(byAgent).Options.PreviewSizePt, "the slider stops at 120");
        StringAssert.Contains(huge.AnswerToStep(0), "120pt");
        var nothing = await byAgent.CalledAsync("set_font_preview");
        StringAssert.Contains(nothing.AnswerToStep(0), "Give the preview");
    });

    // ── Adding and removing fonts ─────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Font/list_installed_fonts")]
    [CoversNode("font-ai-act-list-installed-fonts")]
    public void ListInstalledFonts_NamesTheFamiliesTheNameFilterKeeps_AndChangesNothing() => AgentTest.OnUi(Pair, async page =>
    {
        var run = await page.CalledAsync("list_installed_fonts", new JsonObject { ["filter"] = "segoe ui" });

        run.AssertCalledOnce("list_installed_fonts");
        StringAssert.Contains(run.AnswerToStep(0), "Segoe UI");
        Assert.AreEqual(2, ModelOf(page).Fonts.Count);

        var none = await page.CalledAsync("list_installed_fonts", new JsonObject { ["filter"] = "no such family at all" });
        StringAssert.Contains(none.AnswerToStep(0), "0 installed families");
    });

    [TestMethod]
    [AgentCovers("action:Font/FontAddButton")]
    [AgentCovers("action:Font/FontPickerRow")]
    [AgentCovers("tool:Font/add_installed_font")]
    [CoversNode("font-ai-act-add-installed-font")]
    public void AddInstalledFont_PutsTheFamilyOnTheListAsPickingItsRowDoes() => UiTurns.OnUi(async () =>
    {
        var (runtime, window) = AgentTest.Windowed();
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Font(), runtime);
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Font(), runtime);

        byHand.Press("FontAddButton");
        var picker = (FontPickerViewModel)window.Overlay!;
        await picker.Loaded;
        picker.PickCommand.Execute(picker.Fonts.First(row => row.DisplayName == "Segoe UI"));
        byHand.Settle();
        var run = await byAgent.CalledAsync("add_installed_font", new JsonObject { ["family"] = "segoe ui" });

        run.AssertCalledOnce("add_installed_font");
        CollectionAssert.AreEqual(ModelOf(byHand).Fonts.Select(font => font.DisplayName).ToList(), ModelOf(byAgent).Fonts.Select(font => font.DisplayName).ToList());
        Assert.AreEqual(ModelOf(byHand).SelectedFont!.DisplayName, ModelOf(byAgent).SelectedFont!.DisplayName);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var unknown = await byAgent.CalledAsync("add_installed_font", new JsonObject { ["family"] = "Not A Family" });
        StringAssert.Contains(unknown.AnswerToStep(0), "No installed family is named");
        Assert.AreEqual(2, ModelOf(byAgent).Fonts.Count);
    });

    [TestMethod]
    [AgentCovers("tool:Font/add_font_file")]
    [AgentCovers("action:Font/FontPickerLoadFile")]
    [CoversNode("font-ai-act-add-font-file")]
    public void AddFontFile_ReadsTheFileOntoTheList_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var file = TestSampleData.Path("font", "nexaflow-test.otf");
        var pickers = Substitute.For<IFilePickers>();
        pickers.PickOpenFileAsync(default, default!, default, default, default).ReturnsForAnyArgs(Task.FromResult<string?>(file));
        var (runtime, window) = AgentTest.Windowed(pickers: pickers);
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Font(), runtime);
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Font(), runtime);

        byHand.Press("FontAddButton");
        var picker = (FontPickerViewModel)window.Overlay!;
        await picker.LoadFromFileCommand.ExecuteAsync(null);
        await byHand.SettleUntilAsync(() => ModelOf(byHand).Fonts.Count == 2, "the picked file is read onto the list");

        var answer = await byAgent.AskedFirstAsync("add_font_file", new JsonObject { ["path"] = file }, () => ModelOf(byAgent).Fonts.Count == 1);

        StringAssert.Contains(answer, "Added 1 font(s)");
        CollectionAssert.AreEqual(ModelOf(byHand).Fonts.Select(font => font.DisplayName).ToList(), ModelOf(byAgent).Fonts.Select(font => font.DisplayName).ToList());
        Assert.AreEqual(ModelOf(byHand).SelectedFont!.DisplayName, ModelOf(byAgent).SelectedFont!.DisplayName);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var missing = await byAgent.CalledAsync("add_font_file", new JsonObject { ["path"] = Path.Combine(Path.GetDirectoryName(file)!, "no-such.ttf") });
        StringAssert.Contains(missing.AnswerToStep(0), "There is no file");
    });

    [TestMethod]
    [AgentCovers("action:Font/FontRemoveButton")]
    [AgentCovers("tool:Font/remove_font")]
    [CoversNode("font-ai-act-remove-font")]
    public void RemoveFont_TakesTheFontOffTheListAsItsCrossDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(Pair);
        using var byAgent = await OpenedPage.OpenAsync(Pair);

        var first = ModelOf(byHand).Fonts[0];
        byHand.PressOnRow("FontRemoveButton", row => row == first);
        var run = await byAgent.CalledAsync("remove_font", new JsonObject { ["font"] = "1" });

        run.AssertCalledOnce("remove_font");
        Assert.AreEqual(1, ModelOf(byHand).Fonts.Count);
        CollectionAssert.AreEqual(ModelOf(byHand).Fonts.Select(font => font.DisplayName).ToList(), ModelOf(byAgent).Fonts.Select(font => font.DisplayName).ToList());
        Assert.AreEqual(ModelOf(byHand).SelectedFont!.DisplayName, ModelOf(byAgent).SelectedFont!.DisplayName);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var unknown = await byAgent.CalledAsync("remove_font", new JsonObject { ["font"] = "Garamond" });
        StringAssert.Contains(unknown.AnswerToStep(0), "No font matched that reference.");
    });
}
