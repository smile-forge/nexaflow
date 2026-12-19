using System.Text.Json.Nodes;

using Avalonia.Controls;
using Avalonia.Controls.Primitives;

using SkiaSharp;

using static Nexaflow.Tests.Agent.ArtistPages;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.Editing.Recipe;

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

    /// <summary>Every annotation of the notes a page marks, as drawn — its kind, where, its ink and how heavy, its words and type —
    /// without the id each is given.</summary>
    private static string Drawn(OpenedPage page) => string.Join(" | ", ModelOf(page).Editor.Annotations.Select(e => e switch
    {
        MarkupStroke s => $"{s.Style} {string.Join(";", s.Points.Select(p => $"{p.X:0.#},{p.Y:0.#}"))} {s.Color:X8} {s.StrokeWidth:0.##}",
        MarkupBox b => $"box {b.Corner} {b.OppositeCorner} {b.Color:X8} {b.Fill:X8} {b.StrokeWidth:0.##}",
        MarkupArrow a => $"arrow {a.From} {a.To} {a.Color:X8} {a.StrokeWidth:0.##}",
        MarkupText t => $"text {t.Anchor} '{t.Text}' {t.FontFamily} {t.FontSize:0.##} {t.Backing:X8} {t.Color:X8}",
        _ => e.GetType().Name,
    }));

    /// <summary>A stroke drawn on the canvas as the pointer draws it: pressed at the first point, dragged through the rest, let go.</summary>
    private static void Stroke(OpenedPage page, params (float X, float Y)[] points)
    {
        var editor = ModelOf(page).Editor;
        editor.MarkupPress(new SKPoint(points[0].X, points[0].Y), 4);
        foreach (var (x, y) in points.Skip(1)) editor.MarkupDrag(new SKPoint(x, y), 0);
        editor.MarkupRelease();
        page.Settle();
    }

    private static JsonArray Points(params (float X, float Y)[] points) => new([.. points.Select(p => (JsonNode)new JsonArray(p.X, p.Y))]);

    [TestMethod]
    [AgentCovers("action:Images/Image_EditMarkupPen")]
    [AgentCovers("action:Images/Image_EditMarkupHighlighter")]
    [AgentCovers("action:Images/Image_EditWeight")]
    [AgentCovers("action:Images/Image_EditFillBoxes")]
    [AgentCovers("action:Images/Image_EditTextSize")]
    [AgentCovers("action:Images/Image_EditTextBacking")]
    [AgentCovers("action:Images/Image_EditFont")]
    [CoversNode("images-edit-ai-edit-picture")]
    public void StrokesAndStyledNotes_AreAnnotatedAsEditPictureAnnotates() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolMarkup");
        var editor = ModelOf(hand).Editor;
        (float, float)[] line = [(20, 20), (60, 40), (90, 30)];

        hand.Slide("Image_EditWeight", 7);
        foreach (var (button, kind) in new[] { ("Image_EditMarkupPen", "pen"), ("Image_EditMarkupHighlighter", "highlighter") })
        {
            hand.Choose(button);
            Stroke(hand, line);
            await DoneAsync(agent, "edit_picture", new JsonObject
            {
                ["annotate"] = new JsonArray(new JsonObject { ["kind"] = kind, ["points"] = Points(line), ["weight"] = 7 }),
            });
            Assert.AreEqual(Drawn(hand), Drawn(agent), $"{button} drawn and edit_picture's {kind}");
        }

        hand.Choose("Image_EditMarkupBox");
        hand.Toggle("Image_EditFillBoxes");
        Stroke(hand, (30, 60), (90, 110));
        await DoneAsync(agent, "edit_picture", new JsonObject
        {
            ["annotate"] = new JsonArray(new JsonObject { ["kind"] = "box", ["from"] = new JsonArray(30, 60), ["to"] = new JsonArray(90, 110), ["weight"] = 7, ["fill"] = true }),
        });
        Assert.AreEqual(Drawn(hand), Drawn(agent), "a filled box drawn and edit_picture's filled box");

        hand.Choose("Image_EditMarkupText");
        var font = editor.FontFamilies.FirstOrDefault(f => f != editor.FontFamily) ?? editor.FontFamily;
        hand.Slide("Image_EditTextSize", 9);
        hand.Toggle("Image_EditTextBacking");
        hand.Pick("Image_EditFont", font);
        editor.MarkupPress(new SKPoint(20, 30), 4);
        editor.SelectedText = "Look here";
        editor.EndTextEdit();
        hand.Settle();
        await DoneAsync(agent, "edit_picture", new JsonObject
        {
            ["annotate"] = new JsonArray(new JsonObject { ["kind"] = "text", ["from"] = new JsonArray(20, 30), ["text"] = "Look here", ["size"] = 9, ["backing"] = true, ["font"] = font }),
        });
        Assert.AreEqual(Drawn(hand), Drawn(agent), "styled text typed and edit_picture's styled text");
        await AssertDescribedAlikeAsync(hand, agent, "strokes and styled notes drawn by hand and by edit_picture");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_EditMarkupSelect")]
    [AgentCovers("action:Images/Image_EditMarkupTextBox")]
    [AgentCovers("action:Images/Image_EditDeleteMarkup")]
    [AgentCovers("action:Images/Image_EditClearMarkup")]
    [AgentCovers("tool:Artist/edit_annotations")]
    [CoversNode("images-edit-ai-edit-picture")]
    public void Annotations_AreChangedAndRemovedAsEditAnnotationsChangesThem() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        var notes = new JsonArray(
            new JsonObject { ["kind"] = "arrow", ["from"] = new JsonArray(10, 100), ["to"] = new JsonArray(80, 100) },
            new JsonObject { ["kind"] = "box", ["from"] = new JsonArray(100, 20), ["to"] = new JsonArray(160, 70) },
            new JsonObject { ["kind"] = "text", ["from"] = new JsonArray(20, 30), ["text"] = "Old words" });
        foreach (var page in new[] { hand, agent }) await DoneAsync(page, "edit_picture", new JsonObject { ["annotate"] = notes.DeepClone() });
        var listed = (JsonNode.Parse(await DescribedAsync(agent))!["annotations"] as JsonArray)!;
        string IdOf(string kind) => listed.First(n => n!["kind"]!.GetValue<string>() == kind)!["id"]!.GetValue<string>();

        hand.Choose("Image_EditToolMarkup");
        hand.Choose("Image_EditMarkupSelect");
        var editor = ModelOf(hand).Editor;
        void Click(float x, float y)
        {
            editor.MarkupPress(new SKPoint(x, y), 4);
            editor.MarkupRelease();
            hand.Settle();
        }

        Click(22, 32);
        hand.TypeInto("Image_EditMarkupTextBox", "New words");
        await DoneAsync(agent, "edit_annotations", new JsonObject { ["change"] = new JsonArray(new JsonObject { ["id"] = IdOf("text"), ["text"] = "New words" }) });
        Assert.AreEqual(Drawn(hand), Drawn(agent), "the text's words typed over and edit_annotations' text");

        Click(100, 45);
        hand.Slide("Image_EditWeight", 12);
        await DoneAsync(agent, "edit_annotations", new JsonObject { ["change"] = new JsonArray(new JsonObject { ["id"] = IdOf("box"), ["weight"] = 12 }) });
        Assert.AreEqual(Drawn(hand), Drawn(agent), "the box selected and made heavier, and edit_annotations' weight");

        Click(45, 100);
        hand.Press("Image_EditDeleteMarkup");
        await DoneAsync(agent, "edit_annotations", new JsonObject { ["remove"] = new JsonArray(IdOf("arrow")) });
        Assert.AreEqual(Drawn(hand), Drawn(agent), "the arrow selected and deleted, and edit_annotations' remove");

        hand.Press("Image_EditClearMarkup");
        await DoneAsync(agent, "edit_annotations", new JsonObject { ["clear"] = true });
        Assert.AreEqual("", Drawn(agent), "clear leaves no annotations");
        Assert.AreEqual(Drawn(hand), Drawn(agent), "Clear and edit_annotations' clear");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_EditQuality")]
    [AgentCovers("action:Images/Image_EditStripMetadata")]
    [CoversNode("images-edit-ai-edit-picture")]
    public void HowItIsSaved_IsSetAsEditPicturesExportSetsIt() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;

        hand.Press("Image_EditSaveOptions");
        hand.Slide("Image_EditQuality", 70);
        hand.Toggle("Image_EditStripMetadata");
        await DoneAsync(agent, "edit_picture", new JsonObject { ["export"] = new JsonObject { ["quality"] = 70, ["strip_metadata"] = true } });

        await AssertAlikeAsync(hand, agent, recipe => recipe.Export, "the save options set by hand and edit_picture's export");
        await AssertDescribedAlikeAsync(hand, agent, "the save options set by hand and edit_picture's export");
    });
}
