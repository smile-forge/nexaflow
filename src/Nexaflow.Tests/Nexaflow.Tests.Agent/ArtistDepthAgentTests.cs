using System.Text.Json.Nodes;

using Nexaflow.Features.Images.Editing.Recipe;

using static Nexaflow.Tests.Agent.ArtistPages;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using Nexaflow.Features.Images.Editing.Layers;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The Artist page's depth edits — a lens's blur focused on what is selected, its opening and the shape of its highlights, and haze
/// thickening with distance — done by the depth panel and by blur_background and add_haze alike, over the scene depth and picture
/// selection of <see cref="PictureModelDoubles"/>.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("images-edit-ai")]
public class ArtistDepthAgentTests
{
    /// <summary>What a lens blur is: what it keeps sharp, how open the lens is, and the shape of its highlights.</summary>
    private static (double Near, double Far, double Aperture, BokehShape Shape)? Blur(ImageRecipe recipe) =>
        recipe.LensBlur is { } blur ? (Math.Round(blur.Near, 3), Math.Round(blur.Far, 3), blur.Aperture, blur.Shape) : null;

    private static (double Density, double Start, uint? Colour)? Haze(ImageRecipe recipe) =>
        recipe.DepthHaze is { } haze ? (haze.Density, haze.Start, haze.Colour) : null;

    [TestMethod]
    [AgentCovers("action:Images/Image_DepthLensBlur")]
    [AgentCovers("action:Images/Image_DepthFocusSelection")]
    [AgentCovers("action:Images/Image_DepthAperture")]
    [AgentCovers("action:Images/Image_DepthBokehHexagon")]
    [AgentCovers("action:Images/Image_DepthBokehCircle")]
    [CoversNode("images-edit-ai-blur-background")]
    public void ALensBlur_FocusedOnWhatIsSelected_IsAsBlurBackgroundFocusesOnIt() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, models) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        await DoneAsync(hand, "select_in_picture", new JsonObject { ["find"] = "the mug" });
        hand.Choose("Image_EditToolAdjust");

        hand.Choose("Image_DepthFocusSelection");
        hand.Toggle("Image_DepthLensBlur");
        hand.Slide("Image_DepthAperture", 70);
        hand.Choose("Image_DepthBokehHexagon");
        await DoneAsync(agent, "blur_background", new JsonObject { ["focus"] = "the mug", ["strength"] = 70, ["shape"] = "hexagon" });
        await AssertAlikeAsync(hand, agent, Blur, "a blur focused on the mug selected, and blur_background focused on the mug");

        hand.Choose("Image_DepthBokehCircle");
        await DoneAsync(agent, "blur_background", new JsonObject { ["focus"] = "the mug", ["strength"] = 70, ["shape"] = "round" });
        await AssertAlikeAsync(hand, agent, Blur, "round highlights, and blur_background's");

        hand.Toggle("Image_DepthLensBlur");
        await DoneAsync(agent, "blur_background", new JsonObject { ["strength"] = 0 });
        await AssertAlikeAsync(hand, agent, Blur, "the blur taken off, and blur_background at nothing");
        Assert.IsTrue(models.Depth.Asks > 0, "the scene's depth was estimated");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_DepthHaze")]
    [AgentCovers("action:Images/Image_DepthHazeDensity")]
    [AgentCovers("action:Images/Image_DepthHazeStart")]
    [AgentCovers("action:Images/Image_DepthHazeInk")]
    [AgentCovers("action:Images/Image_DepthHazeScene")]
    [CoversNode("images-edit-ai-add-haze")]
    public void Haze_IsLaidAsAddHazeLaysIt() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolAdjust");

        hand.Toggle("Image_DepthHaze");
        hand.Slide("Image_DepthHazeDensity", 55);
        hand.Slide("Image_DepthHazeStart", 30);
        await DoneAsync(agent, "add_haze", new JsonObject { ["density"] = 55, ["start"] = 30 });
        await AssertAlikeAsync(hand, agent, Haze, "haze of the scene's own colour, and add_haze's");

        hand.Choose("Image_DepthHazeInk");
        var ink = Nexaflow.Features.Images.ViewModels.SpecColours.Argb(ModelOf(hand).Editor.InkColour);
        await DoneAsync(agent, "add_haze", new JsonObject { ["density"] = 55, ["start"] = 30, ["colour"] = $"#{ink & 0xFFFFFF:X6}" });
        await AssertAlikeAsync(hand, agent, Haze, "haze in the ink's colour, and add_haze's colour");

        hand.Choose("Image_DepthHazeScene");
        await DoneAsync(agent, "add_haze", new JsonObject { ["density"] = 55, ["start"] = 30 });
        await AssertAlikeAsync(hand, agent, Haze, "haze back in the scene's colour, and add_haze's");

        hand.Toggle("Image_DepthHaze");
        await DoneAsync(agent, "add_haze", new JsonObject { ["density"] = 0 });
        await AssertAlikeAsync(hand, agent, Haze, "the haze taken off, and add_haze at nothing");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_DepthFocusRange")]
    [AgentCovers("action:Images/Image_DepthFocusBand")]
    [CoversNode("images-edit-ai-blur-background")]
    public void ALensBlur_KeepingABandOfDistanceSharp_IsAsBlurBackgroundsBand() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolAdjust");

        hand.Toggle("Image_DepthLensBlur");
        hand.Choose("Image_DepthFocusRange");
        var band = hand.Named<RangeSlider>("Image_DepthFocusBand");
        band.UpperValue = 60;
        band.LowerValue = 30;
        hand.Settle();
        hand.Slide("Image_DepthAperture", 70);
        await DoneAsync(agent, "blur_background", new JsonObject { ["near"] = 0.3, ["far"] = 0.6, ["strength"] = 70 });
        await AssertAlikeAsync(hand, agent, Blur, "a band set on the strip, and blur_background's near and far");
    });

    /// <summary>What masks the picture layers of a page's picture: a hash of each mask, top first.</summary>
    private static string Masks(OpenedPage page)
    {
        var picture = ModelOf(page).CurrentDocument!.Picture;
        var whole = new SkiaSharp.SKRectI(0, 0, picture.Width, picture.Height);
        return string.Join(",", picture.All.OfType<PictureLayer>().Select(l => l.Mask is { } m ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(m.Coverage.Read(whole)))[..12] : "none"));
    }

    [TestMethod]
    [AgentCovers("action:Images/Image_DepthAsLayer")]
    [AgentCovers("action:Images/Image_DepthAsMask")]
    [AgentCovers("tool:Artist/depth_layer")]
    [CoversNode("images-edit-ai-describe-scene-depth")]
    public void TheScenesDepth_IsMadeALayerAndAMask_AsDepthLayerMakesThem() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolAdjust");

        hand.Press("Image_DepthAsLayer");
        await DoneAsync(agent, "depth_layer", new JsonObject { ["as"] = "layer" });
        await AssertDescribedAlikeAsync(hand, agent, "Depth as layer and depth_layer's layer");
        Assert.AreEqual(PixelsOf(hand), PixelsOf(agent), "Depth as layer and depth_layer's layer leave the pixels alike");

        // The photo's own layer made active again, to be masked.
        foreach (var page in new[] { hand, agent })
        {
            var photoLayer = (JsonNode.Parse(await DescribedAsync(page))!["layers"] as JsonArray)!.First(l => l!["kind"]!.GetValue<string>() == "picture")!["id"]!.GetValue<string>();
            await DoneAsync(page, "edit_layers", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "set", ["layer"] = photoLayer, ["active"] = true }) });
        }
        hand.Press("Image_DepthAsMask");
        await DoneAsync(agent, "depth_layer", new JsonObject { ["as"] = "mask" });
        await AssertDescribedAlikeAsync(hand, agent, "Depth as mask and depth_layer's mask");
        Assert.AreEqual(Masks(hand), Masks(agent), "Depth as mask and depth_layer's mask mask alike");
        Assert.AreNotEqual("none", Masks(agent), "the photo's layer is masked by its depth");
    });
}
