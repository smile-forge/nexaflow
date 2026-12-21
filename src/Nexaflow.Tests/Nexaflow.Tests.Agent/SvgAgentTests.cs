using System.Text.Json.Nodes;
using Avalonia.Media.Imaging;


using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the SVG page, on <c>svg/sample.svg</c> of the shared samples: what the model is told of the drawing, and that its two
/// tools give it the figures and a picture of it. Both only look; the page has nothing for an assistant to change.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("svg-ai-act")]
public class SvgAgentTests
{
    private static void OnUi(PageSample sample, Func<OpenedPage, Task> body) => AgentTest.OnUi(sample, body);

    [TestMethod]
    [AgentCovers("context:Svg")]
    [CoversNode("svg-ai-context")]
    public void TheModelIsToldTheDrawingsSizeAndWhatIsInIt() => OnUi(PageSamples.Svg(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A badge."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "SVG image \"sample.svg\": 120 × 120, viewBox 0 0 120 120, 3 drawable element(s)");
    });

    [TestMethod]
    [AgentCovers("context:Svg")]
    [CoversNode("svg-ai-context")]
    public void TheModelIsToldWhenTheFileWouldNotDraw()
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("agent-svg-").FullName, "broken.svg");
        File.WriteAllText(path, "this is not a drawing");

        OnUi(PageSamples.Svg() with { Params = new Dictionary<string, string> { ["path"] = path } }, async page =>
        {
            var asked = await page.AskAsync("What is this?", ModelPlays.Answering("It would not open."));

            StringAssert.Contains(asked.Instructions(), "SVG \"broken.svg\": failed to load");
        });
    }

    [TestMethod]
    [AgentCovers("tool:Svg/get_svg_info")]
    [CoversNode("svg-ai-act-get-svg-info")]
    public void GetSvgInfo_GivesTheModelTheFigures() => OnUi(PageSamples.Svg(), async page =>
    {
        var run = await page.CalledAsync("get_svg_info");

        run.AssertCalledOnce("get_svg_info");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "Size: 120 × 120.");
        StringAssert.Contains(answer, "viewBox: 0 0 120 120.");
        StringAssert.Contains(answer, "Drawable elements: 3.");
    });

    [TestMethod]
    [AgentCovers("tool:Svg/render_svg_image")]
    [CoversNode("svg-ai-act-render-svg-image")]
    public void Render_ShowsTheModelTheDrawing_WhereTheModelSeesPictures() => OnUi(PageSamples.Svg(), async page =>
    {
        var run = await page.CalledAsync("render_svg_image", seesPictures: true);

        run.AssertCalledOnce("render_svg_image");
        var attached = run.Model.Conversations[1].SelectMany(message => message.Attachments ?? []).Single();
        using var picture = new Bitmap(new MemoryStream(attached.Bytes));
        Assert.AreEqual(picture.PixelSize.Width, picture.PixelSize.Height, "the drawing is square");
        Assert.IsTrue(picture.PixelSize.Width is >= 120 and <= 1024, $"rendered {picture.PixelSize.Width} across");
    });

    [TestMethod]
    [AgentCovers("tool:Svg/set_checkerboard")]
    [AgentCovers("action:Svg/Svg_Checkerboard")]
    [CoversNode("svg-ai-act-set-checkerboard")]
    public void SetCheckerboard_LeavesThePageAsTheToggleDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Svg());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Svg());
        bool? Shown(OpenedPage page) => page.Named<Avalonia.Controls.Primitives.ToggleButton>("Svg_Checkerboard").IsChecked;   // what the page's toggle shows
        Assert.AreEqual(true, Shown(byHand), "the checkerboard opens on");

        byHand.Toggle("Svg_Checkerboard");
        var run = await byAgent.CalledAsync("set_checkerboard", new JsonObject { ["show"] = false });
        byAgent.Settle();

        run.AssertCalledOnce("set_checkerboard");
        Assert.AreEqual(false, Shown(byHand));
        Assert.AreEqual(Shown(byHand), Shown(byAgent));
        Assert.AreEqual(byHand.Context, byAgent.Context);

        byHand.Toggle("Svg_Checkerboard");
        await byAgent.CalledAsync("set_checkerboard");   // without 'show' it flips, as the toggle does
        byAgent.Settle();
        Assert.AreEqual(true, Shown(byAgent));
        Assert.AreEqual(Shown(byHand), Shown(byAgent));
    });
}
