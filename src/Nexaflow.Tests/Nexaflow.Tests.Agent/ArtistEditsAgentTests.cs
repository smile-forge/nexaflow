using System.Text.Json.Nodes;

using Avalonia.Controls;
using Avalonia.Controls.Primitives;

using SkiaSharp;

using static Nexaflow.Tests.Agent.ArtistPages;
using Nexaflow.Features.Images.Editing.Layers;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The Artist page's edits of a photo, done by its buttons and by the agent's tools alike: the sliders, auto and reset, straightening
/// and taking a crop off, the size it saves at, a restoration by the picture tools, a new layer, and annotations. Each proof works one
/// page by hand and another by the tool, and the model is told the two pictures alike.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("images-edit-ai")]
public class ArtistEditsAgentTests
{
    [TestMethod]
    [AgentCovers("action:Images/Image_EditExposure")]
    [AgentCovers("action:Images/Image_EditContrast")]
    [AgentCovers("action:Images/Image_EditHighlights")]
    [AgentCovers("action:Images/Image_EditShadows")]
    [AgentCovers("action:Images/Image_EditSaturation")]
    [AgentCovers("action:Images/Image_EditTemperature")]
    [AgentCovers("action:Images/Image_EditTint")]
    [AgentCovers("action:Images/Image_EditResetAdjust")]
    [AgentCovers("action:Images/Image_EditAuto")]
    [CoversNode("images-edit-ai-edit-picture")]
    public void EachSlider_ResetAndAuto_LeaveThePictureAsEditPictureDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolAdjust");

        var sliders = new (string Id, string Key, double Value)[]
        {
            ("Image_EditExposure", "exposure", 1.5), ("Image_EditContrast", "contrast", 30), ("Image_EditHighlights", "highlights", -40),
            ("Image_EditShadows", "shadows", 25), ("Image_EditSaturation", "saturation", -20), ("Image_EditTemperature", "temperature", 15),
            ("Image_EditTint", "tint", -10),
        };
        foreach (var (id, key, value) in sliders)
        {
            hand.Slide(id, value);
            await DoneAsync(agent, "edit_picture", new JsonObject { ["adjust"] = new JsonObject { [key] = value } });
            await AssertDescribedAlikeAsync(hand, agent, $"{id} and edit_picture's '{key}'");
        }

        hand.Press("Image_EditResetAdjust");
        var zero = new JsonObject();
        foreach (var (_, key, _) in sliders) zero[key] = 0;
        await DoneAsync(agent, "edit_picture", new JsonObject { ["adjust"] = zero });
        await AssertDescribedAlikeAsync(hand, agent, "Reset and every slider set to nothing");

        hand.Press("Image_EditAuto");
        await DoneAsync(agent, "edit_picture", new JsonObject { ["auto_enhance"] = true });
        await AssertDescribedAlikeAsync(hand, agent, "Auto and auto_enhance");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_EditStraighten")]
    [AgentCovers("action:Images/Image_EditResetCrop")]
    [CoversNode("images-edit-ai-edit-picture")]
    public void Straightening_AndTakingTheCropOff_LeaveThePictureAsEditPictureDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolCrop");

        hand.Slide("Image_EditStraighten", 6);
        await DoneAsync(agent, "edit_picture", new JsonObject { ["straighten"] = 6 });
        await AssertDescribedAlikeAsync(hand, agent, "the Straighten slider and edit_picture's 'straighten'");

        foreach (var page in new[] { hand, agent })
            await DoneAsync(page, "edit_picture", new JsonObject { ["crop"] = "20,20,120,90" });
        hand.Press("Image_EditResetCrop");
        await DoneAsync(agent, "edit_picture", new JsonObject { ["crop"] = "none", ["straighten"] = 0 });
        await AssertDescribedAlikeAsync(hand, agent, "Reset crop — the crop and its straightening — and edit_picture's crop \"none\" upright");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_EditResizePixels")]
    [AgentCovers("action:Images/Image_EditResizeWidth")]
    [AgentCovers("action:Images/Image_EditResizeHeight")]
    [AgentCovers("action:Images/Image_EditResizeLock")]
    [AgentCovers("action:Images/Image_EditResizePercent")]
    [AgentCovers("action:Images/Image_EditResizePercentValue")]
    [AgentCovers("action:Images/Image_EditResetResize")]
    [CoversNode("images-edit-ai-edit-picture")]
    public void TheSizeItSavesAt_IsSetAsEditPictureSetsIt() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolResize");

        hand.Choose("Image_EditResizePixels");
        hand.Named<ToggleButton>("Image_EditResizeLock").IsChecked = true;
        hand.TypeInto("Image_EditResizeWidth", "200");
        await DoneAsync(agent, "edit_picture", new JsonObject { ["resize"] = new JsonObject { ["width"] = 200 } });
        await AssertDescribedAlikeAsync(hand, agent, "a width with the proportions held, and edit_picture's width alone");

        hand.Toggle("Image_EditResizeLock");
        hand.TypeInto("Image_EditResizeHeight", "90");
        await DoneAsync(agent, "edit_picture", new JsonObject { ["resize"] = new JsonObject { ["width"] = 200, ["height"] = 90 } });
        await AssertDescribedAlikeAsync(hand, agent, "both sides with the proportions let go, and edit_picture's width and height");

        hand.Choose("Image_EditResizePercent");
        hand.Slide("Image_EditResizePercentValue", 50);
        await DoneAsync(agent, "edit_picture", new JsonObject { ["resize"] = new JsonObject { ["percent"] = 50 } });
        await AssertDescribedAlikeAsync(hand, agent, "a percentage and edit_picture's 'percent'");

        hand.Press("Image_EditResetResize");
        await DoneAsync(agent, "edit_picture", new JsonObject { ["resize"] = new JsonObject { ["percent"] = 100 } });
        await AssertDescribedAlikeAsync(hand, agent, "Reset size and edit_picture at its own size");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_EditAiEnhance")]
    [AgentCovers("action:Images/Image_EditAiFaces")]
    [AgentCovers("action:Images/Image_EditAiStrength")]
    [AgentCovers("action:Images/Image_EditUpscaleTwice")]
    [AgentCovers("action:Images/Image_EditUpscaleFourTimes")]
    [AgentCovers("action:Images/Image_EditUpscaleOff")]
    [CoversNode("images-ai-act-restore-picture")]
    public void EnhancingAndUpscaling_RestoreThePictureAsRestorePictureDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, models) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolAdjust");

        async Task SameAsync(string by, JsonObject restore)
        {
            await DoneAsync(agent, "restore_picture", restore);
            await AssertDescribedAlikeAsync(hand, agent, $"{by} and restore_picture {restore.ToJsonString()}");
        }

        hand.Toggle("Image_EditAiEnhance");
        await SameAsync("AI enhance", []);
        hand.Toggle("Image_EditAiFaces");
        await SameAsync("Faces off", new JsonObject { ["faces"] = "no" });
        hand.Slide("Image_EditAiStrength", 60);
        await SameAsync("Strength", new JsonObject { ["faces"] = "no", ["strength"] = 60 });

        hand.Choose("Image_EditToolResize");
        hand.Choose("Image_EditUpscaleTwice");
        await SameAsync("Upscale ×2", new JsonObject { ["scale"] = "2", ["faces"] = "no", ["strength"] = 60 });
        hand.Choose("Image_EditUpscaleFourTimes");
        await SameAsync("Upscale ×4", new JsonObject { ["scale"] = "4", ["faces"] = "no", ["strength"] = 60 });
        hand.Choose("Image_EditUpscaleOff");
        await SameAsync("Upscale off", new JsonObject { ["scale"] = "1", ["faces"] = "no", ["strength"] = 60 });

        Assert.IsTrue(models.Restoring.Asks > 0, "the picture tools restored it");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_EditAddLayer")]
    [AgentCovers("action:Images/Image_ArrangeAddLayer")]
    [CoversNode("images-edit-ai-edit-layers")]
    public void ANewLayerOverAPhoto_IsMadeAsEditLayersMakesIt() => UiTurns.OnUi(async () =>
    {
        foreach (var (button, tool) in new[] { ("Image_EditAddLayer", (string?)null), ("Image_ArrangeAddLayer", "Image_EditToolMove") })
        {
            var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
            using var hand = byHand;
            using var agent = byAgent;
            if (tool is not null) hand.Choose(tool);

            hand.Press(button);
            await DoneAsync(agent, "edit_layers", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "add", ["kind"] = "pixels" }) });
            await AssertDescribedAlikeAsync(hand, agent, $"{button} and edit_layers' add");
        }
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_EditMarkupArrow")]
    [AgentCovers("action:Images/Image_EditMarkupBox")]
    [AgentCovers("action:Images/Image_EditMarkupText")]
    [CoversNode("images-edit-ai-edit-picture")]
    public void AnArrowABoxAndText_AreAnnotatedAsEditPictureAnnotates() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolMarkup");
        var editor = ModelOf(hand).Editor;

        foreach (var (button, kind) in new[] { ("Image_EditMarkupArrow", "arrow"), ("Image_EditMarkupBox", "box") })
        {
            hand.Choose(button);
            editor.MarkupPress(new SKPoint(10, 10), 4);
            editor.MarkupDrag(new SKPoint(60, 40), 1);
            editor.MarkupRelease();
            hand.Settle();
            await DoneAsync(agent, "edit_picture", new JsonObject
            {
                ["annotate"] = new JsonArray(new JsonObject { ["kind"] = kind, ["from"] = new JsonArray(10, 10), ["to"] = new JsonArray(60, 40) }),
            });
            Assert.AreEqual(Notes(hand), Notes(agent), $"{button} drawn and edit_picture's {kind} leave as many annotations");
            await AssertDescribedAlikeAsync(hand, agent, $"{button} drawn and edit_picture's {kind}");
        }

        hand.Choose("Image_EditMarkupText");
        editor.MarkupPress(new SKPoint(20, 30), 4);
        editor.SelectedText = "Look here";
        editor.EndTextEdit();
        hand.Settle();
        await DoneAsync(agent, "edit_picture", new JsonObject
        {
            ["annotate"] = new JsonArray(new JsonObject { ["kind"] = "text", ["from"] = new JsonArray(20, 30), ["text"] = "Look here" }),
        });
        Assert.AreEqual(Notes(hand), Notes(agent), "Text typed and edit_picture's text leave as many annotations");
        await AssertDescribedAlikeAsync(hand, agent, "Text typed and edit_picture's text");
    });

    /// <summary>How many annotations the active notes of the page hold: what describe_picture's bounds alone cannot tell apart.</summary>
    private static int Notes(OpenedPage page) => (ModelOf(page).CurrentDocument?.Picture.Active as MarkupLayer)?.Elements.Length ?? 0;
}
