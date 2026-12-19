using System.Text.Json.Nodes;

using Nexaflow.Features.Images.Editing.Recipe;

using static Nexaflow.Tests.Agent.ArtistPages;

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
}
