using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Nexaflow.Features.Font.ViewModels;
using Nexaflow.Tests.Fixtures;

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
}
