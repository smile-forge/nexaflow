using System.Text.Json.Nodes;

using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Session.Services;
using Nexaflow.Tests.Runtimes;

using NSubstitute;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// What the viewer makes of a set, by its buttons and by the assistant's tools alike: a document of the page on screen, by Convert
/// and convert_page; and a film of the set, by the slideshow's Export and make_slideshow — each over its own copy of the shots.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("images-ai-act")]
public class ViewerMakingAgentTests
{
    private static ImageViewModel ModelOf(OpenedPage page) => (ImageViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("action:Images/Image_Convert")]
    [AgentCovers("action:Images/Image_ConvertTo")]
    [AgentCovers("tool:Images/convert_page")]
    public void ThePageOnScreen_IsConvertedAsConvertPageConvertsIt() => UiTurns.OnUi(async () =>
    {
        // Page reading on offer, not yet fetched: what Convert offers needs it, and offers its download.
        var (runtime, models) = PictureModelDoubles.Runtime();
        using var hand = await OpenedPage.OpenAsync(ViewerJudgingAgentTests.Shots(), runtime);
        using var agent = await OpenedPage.OpenAsync(ViewerJudgingAgentTests.Shots(), runtime);
        var conversion = ModelOf(hand).ReadPage.Conversions[0];

        hand.Press("Image_Convert");
        hand.Press("Image_ConvertTo");
        await agent.AnsweredAsync("convert_page", new JsonObject { ["to"] = conversion.Title });

        Assert.AreEqual(ModelOf(hand).ReadPage.ConversionOffer is null, ModelOf(agent).ReadPage.ConversionOffer is null,
                        $"{conversion.Title} by Convert and by convert_page alike begin, or alike offer page reading's download");
        Assert.AreEqual(ModelOf(hand).ReadPage.IsConvertOpen, ModelOf(agent).ReadPage.IsConvertOpen, "and alike leave Convert's list closed");
        Assert.IsNotNull(ModelOf(agent).ReadPage.ConversionOffer, "page reading not fetched, its download is offered");
        Assert.AreEqual(0, models.Reading.DownloadsAsked, "and nothing is fetched until the person says so");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_SlideshowExport")]
    [AgentCovers("tool:Images/make_slideshow")]
    [CoversNode("images-slideshow")]
    public void AFilmOfTheSet_IsMadeAsMakeSlideshowMakesIt() => UiTurns.OnUi(async () =>
    {
        var pickers = Substitute.For<IFilePickers>();
        pickers.PickSaveFileAsync(default, default!, default!, default!, default, default, default)
               .ReturnsForAnyArgs(call => Task.FromResult<string?>(Path.Combine((string)call[4]!, (string)call[2])));
        var (runtime, _) = AgentTest.Windowed(tasks: new BackgroundActivityManager(TestRuntimes.CurrentUi()), pickers: pickers);
        // Two shots, the shortest set a slideshow films, each frame drawn but not encoded: what is filmed is what the film's line says.
        TestRuntimes.FilmWith(runtime, new FilmLedger());
        using var hand = await OpenedPage.OpenAsync(ViewerJudgingAgentTests.Shots(2), runtime);
        using var agent = await OpenedPage.OpenAsync(ViewerJudgingAgentTests.Shots(2), runtime);
        string Film(OpenedPage page) => Path.Combine(Path.GetDirectoryName(ModelOf(page).Thumbnails[0].FilePath)!, ModelOf(page).Slideshow.SuggestedName());

        // Both films made at once — Export goes on in the background as make_slideshow's job does — each its own page's set.
        hand.Press("Image_Slideshow");
        hand.Press("Image_SlideshowExport");
        var run = await agent.CalledAsync("make_slideshow");
        run.AssertCalledOnce("make_slideshow");
        Assert.AreEqual(1, run.Approver.BatchRequests, "the person is asked before the film is made");
        await hand.SettleUntilAsync(() => File.Exists(Film(hand)) && !ModelOf(hand).Slideshow.IsExporting
                                          && File.Exists(Film(agent)) && !ModelOf(agent).Slideshow.IsExporting,
                                    "Export and make_slideshow made their films", turns: 2000);

        var made = File.ReadAllText(Film(agent));
        Assert.AreEqual(File.ReadAllText(Film(hand)), made, "Export and make_slideshow film the same frames");
        StringAssert.Matches(made, new System.Text.RegularExpressions.Regex(@"^1920x1080@30 frames [1-9]\d* "), "a full-HD film at 30 frames a second, with frames in it");
    });
}
