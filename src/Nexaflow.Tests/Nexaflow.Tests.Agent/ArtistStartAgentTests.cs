using System.Text.Json;
using System.Text.Json.Nodes;

using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.ViewModels;

using static Nexaflow.Tests.Agent.ArtistPages;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// A blank canvas started on Artist's start screen by its canvas setup and Create, and by new_canvas alike: a size in a unit at a
/// resolution, turned, on a background, in a colour mode and depth — or a preset's.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("images-start")]
public class ArtistStartAgentTests
{
    private static PageSample Blank() => new("Artist", new Dictionary<string, string>());

    /// <summary>What a canvas is, as describe_picture tells it, but for the draft file it is kept in and that file's name.</summary>
    private static async Task<string> CanvasAsync(OpenedPage page)
    {
        await page.SettleUntilAsync(() => ModelOf(page).CurrentDocument is not null, "the canvas opens", turns: 400);
        var described = (JsonNode.Parse(await DescribedAsync(page)) as JsonObject)!;
        foreach (var key in new[] { "file", "file_size", "save", "tool" }) described.Remove(key);
        if (described["layers"] is JsonArray layers)
            for (int at = 0; at < layers.Count; at++) layers[at]!["id"] = $"#{at}";
        return described.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n" + PixelsOf(page);
    }

    [TestMethod]
    [AgentCovers("action:Images/Images_StartCreate")]
    [AgentCovers("action:Images/Images_CanvasUnit")]
    [AgentCovers("action:Images/Images_CanvasWidth")]
    [AgentCovers("action:Images/Images_CanvasHeight")]
    [AgentCovers("action:Images/Images_CanvasDpi")]
    [AgentCovers("action:Images/Images_CanvasSwap")]
    [AgentCovers("action:Images/Images_CanvasBackgroundColour")]
    [AgentCovers("action:Images/Images_CanvasMode")]
    [AgentCovers("action:Images/Images_CanvasDepth")]
    [AgentCovers("tool:Artist/new_canvas")]
    public void ACanvasSetUpByHand_IsMadeAsNewCanvasMakesIt() => UiTurns.OnUi(async () =>
    {
        using var hand = await OpenedPage.OpenAsync(Blank());
        using var agent = await OpenedPage.OpenAsync(Blank());
        var setup = ModelOf(hand).Start.Setup;

        hand.Pick("Images_CanvasUnit", setup.Units.First(u => u.Unit == CanvasUnit.Millimetres));
        hand.TypeInto("Images_CanvasWidth", "100");
        hand.TypeInto("Images_CanvasHeight", "50");
        hand.TypeInto("Images_CanvasDpi", "150");
        hand.Press("Images_CanvasSwap");
        hand.Choose("Images_CanvasBackgroundColour");
        hand.Pick("Images_CanvasMode", setup.Models.First(m => m.Model == ColourModel.Grey));
        hand.Pick("Images_CanvasDepth", setup.Depths.First(d => d.Depth == ChannelDepth.U16));
        var ink = setup.BackgroundColour;
        hand.Press("Images_StartCreate");

        var colour = Nexaflow.Features.Images.ViewModels.SpecColours.Argb(ink);
        await DoneAsync(agent, "new_canvas", new JsonObject
        {
            ["width"] = 100, ["height"] = 50, ["unit"] = "mm", ["dpi"] = 150, ["swap"] = true,
            ["background"] = $"#{colour & 0xFFFFFF:X6}", ["mode"] = "grey", ["depth"] = 16,
        });
        Assert.AreEqual(await CanvasAsync(hand), await CanvasAsync(agent), "a canvas set up by hand and new_canvas's");
    });

    [TestMethod]
    [AgentCovers("action:Images/Images_CanvasPreset")]
    [AgentCovers("action:Images/Images_CanvasBackgroundWhite")]
    [AgentCovers("action:Images/Images_CanvasBackgroundTransparent")]
    public void APresetOnWhite_AndTheDefaultsOnNothing_AreMadeAsNewCanvasMakesThem() => UiTurns.OnUi(async () =>
    {
        using (var hand = await OpenedPage.OpenAsync(Blank()))
        using (var agent = await OpenedPage.OpenAsync(Blank()))
        {
            var preset = ModelOf(hand).Start.Setup.Presets.First(p => !p.IsCustom);
            hand.Pick("Images_CanvasPreset", preset);
            hand.Choose("Images_CanvasBackgroundWhite");
            hand.Press("Images_StartCreate");
            await DoneAsync(agent, "new_canvas", new JsonObject { ["preset"] = preset.Label, ["background"] = "white" });
            Assert.AreEqual(await CanvasAsync(hand), await CanvasAsync(agent), $"{preset.Label} on white by hand and new_canvas's");
        }

        using (var hand = await OpenedPage.OpenAsync(Blank()))
        using (var agent = await OpenedPage.OpenAsync(Blank()))
        {
            hand.Choose("Images_CanvasBackgroundWhite");
            hand.Choose("Images_CanvasBackgroundTransparent");
            hand.Press("Images_StartCreate");
            await DoneAsync(agent, "new_canvas", new JsonObject { ["background"] = "transparent" });
            Assert.AreEqual(await CanvasAsync(hand), await CanvasAsync(agent), "the setup's own size on nothing by hand and new_canvas's");
        }
    });
}
