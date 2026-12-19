using System.Text.Json.Nodes;

using Avalonia.Controls;

using Nexaflow.Features.Images.ViewModels;

using SkiaSharp;

using static Nexaflow.Tests.Agent.ArtistPages;
using Nexaflow.Features.Images.Editing.Layers;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// A layered picture's layers changed by the layers panel, the selection's buttons, the arrange panel and the paint bucket, and by
/// edit_layers alike: the active layer's settings, the layers' order, masks, the canvas's size from each anchor, what is selected
/// cleared, filled and lifted, and a layer turned and flipped. Both pages start from the same layers, made by the tool on each.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("images-edit-ai")]
public class ArtistLayersAgentTests
{
    private static JsonObject Ops(params JsonObject[] ops) => new() { ["ops"] = new JsonArray([.. ops]) };

    private static JsonObject Op(string op, params (string Key, JsonNode? Value)[] values)
    {
        var made = new JsonObject { ["op"] = op };
        foreach (var (key, value) in values) made[key] = value;
        return made;
    }

    /// <summary>Two pages over a layered picture of three pixel layers, the top one active, made alike by the tool on each.</summary>
    private static async Task<(OpenedPage ByHand, OpenedPage ByAgent)> ThreeLayersAsync()
    {
        var (hand, agent, _) = await PairAsync(() => LayeredAsync());
        foreach (var page in new[] { hand, agent })
            await DoneAsync(page, "edit_layers", Ops(Op("add", ("kind", "pixels")), Op("add", ("kind", "pixels"))));
        return (hand, agent);
    }

    /// <summary>What is selected on both pages, a box filled in red on the active layer of each, made by the tools.</summary>
    private static async Task SelectAndFillAsync(params OpenedPage[] pages)
    {
        foreach (var page in pages)
        {
            await DoneAsync(page, "select_in_picture", new JsonObject
            {
                ["shapes"] = new JsonArray(new JsonObject { ["shape"] = "rectangle", ["box"] = new JsonArray(10, 8, 40, 30) }),
            });
            await DoneAsync(page, "edit_layers", Ops(Op("fill", ("colour", "#C02020"))));
        }
    }

    [TestMethod]
    [AgentCovers("action:Images/Image_LayersOpacity")]
    [AgentCovers("action:Images/Image_LayersBlend")]
    [AgentCovers("action:Images/Image_LayersLock")]
    [AgentCovers("action:Images/Image_LayersAlphaLock")]
    [AgentCovers("action:Images/Image_LayersClip")]
    [AgentCovers("action:Images/Image_LayersName")]
    [AgentCovers("action:Images/Image_LayersVisible")]
    [AgentCovers("action:Images/Image_LayersThumbnail")]

    [CoversNode("images-edit-ai-edit-layers")]
    public void TheActiveLayersSettings_AreSetAsEditLayersSetsThem() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await ThreeLayersAsync();
        using var hand = byHand;
        using var agent = byAgent;

        async Task SameAsync(string by, JsonObject op)
        {
            await DoneAsync(agent, "edit_layers", Ops(op));
            await AssertDescribedAlikeAsync(hand, agent, $"{by} and edit_layers' {op.ToJsonString()}");
        }

        hand.Slide("Image_LayersOpacity", 60);
        await SameAsync("Opacity", Op("set", ("opacity", 60)));
        var multiply = ModelOf(hand).Layers.BlendChoices.First(choice => choice.Blend.Key.Equals("multiply", StringComparison.OrdinalIgnoreCase));
        hand.Pick("Image_LayersBlend", multiply);
        await SameAsync("Blend", Op("set", ("blend", "multiply")));
        hand.Toggle("Image_LayersLock");
        await SameAsync("Lock", Op("set", ("locked", true)));
        hand.Toggle("Image_LayersLock");
        await SameAsync("Lock again", Op("set", ("locked", false)));
        hand.Toggle("Image_LayersAlphaLock");
        await SameAsync("Lock transparency", Op("set", ("keep_transparency", true)));
        hand.Toggle("Image_LayersClip");
        await SameAsync("Clip", Op("set", ("clip", true)));
        hand.TypeInto("Image_LayersName", "Sky");
        await SameAsync("its name typed", Op("set", ("name", "Sky")));
        hand.ToggleOnRow("Image_LayersVisible", row => row is LayerItem { IsActive: true });
        await SameAsync("its eye", Op("set", ("visible", false)));
        hand.PressOnRow("Image_LayersThumbnail", row => row is LayerItem { Name: "Layer 1" });
        await SameAsync("Layer 1's thumbnail", Op("set", ("layer", "Layer 1"), ("active", true)));

    });

    [TestMethod]
    [AgentCovers("action:Images/Image_LayersMoveDown")]
    [AgentCovers("action:Images/Image_LayersMoveUp")]
    [AgentCovers("action:Images/Image_LayersDuplicate")]
    [AgentCovers("action:Images/Image_LayersAddMarkup")]
    [AgentCovers("action:Images/Image_LayersRasterize")]
    [AgentCovers("action:Images/Image_LayersMergeDown")]
    [AgentCovers("action:Images/Image_LayersGroup")]
    [AgentCovers("action:Images/Image_LayersDelete")]
    [AgentCovers("action:Images/Image_LayersFlatten")]
    [CoversNode("images-edit-ai-edit-layers")]
    public void TheLayers_AreMovedMadeAndJoinedAsEditLayersDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await ThreeLayersAsync();
        using var hand = byHand;
        using var agent = byAgent;

        async Task SameAsync(string button, JsonObject op)
        {
            hand.Press(button);
            await DoneAsync(agent, "edit_layers", Ops(op));
            await AssertDescribedAlikeAsync(hand, agent, $"{button} and edit_layers' {op.ToJsonString()}");
        }

        await SameAsync("Image_LayersMoveDown", Op("move", ("below", "Layer 2")));
        await SameAsync("Image_LayersMoveUp", Op("move", ("above", "Layer 2")));
        await SameAsync("Image_LayersDuplicate", Op("duplicate"));
        await SameAsync("Image_LayersAddMarkup", Op("add", ("kind", "notes")));
        await SameAsync("Image_LayersRasterize", Op("rasterize"));
        await SameAsync("Image_LayersMergeDown", Op("merge_down"));
        await SameAsync("Image_LayersGroup", Op("add", ("kind", "group")));
        await SameAsync("Image_LayersDelete", Op("delete"));
        await SameAsync("Image_LayersFlatten", Op("flatten"));
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_LayersMaskFromSelection")]
    [AgentCovers("action:Images/Image_LayersMaskInvert")]
    [AgentCovers("action:Images/Image_LayersMaskApply")]
    [AgentCovers("action:Images/Image_LayersMaskRevealAll")]
    [AgentCovers("action:Images/Image_LayersMaskHideAll")]
    [AgentCovers("action:Images/Image_LayersMaskDelete")]
    [AgentCovers("action:Images/Image_LayersMaskHideSelection")]
    [AgentCovers("action:Images/Image_LayersMaskFromTransparency")]
    [CoversNode("images-edit-ai-edit-layers")]
    public void TheMaskButtons_MakeAndChangeMasksAsEditLayersDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await ThreeLayersAsync();
        using var hand = byHand;
        using var agent = byAgent;
        await SelectAndFillAsync(hand, agent);

        foreach (var (button, make) in new[]
                 {
                     ("Image_LayersMaskFromSelection", "from_selection"), ("Image_LayersMaskInvert", "invert"), ("Image_LayersMaskApply", "apply"),
                     ("Image_LayersMaskRevealAll", "reveal_all"), ("Image_LayersMaskDelete", "delete"), ("Image_LayersMaskHideAll", "hide_all"),
                     ("Image_LayersMaskDelete", "delete"), ("Image_LayersMaskHideSelection", "hiding_selection"), ("Image_LayersMaskDelete", "delete"),
                     ("Image_LayersMaskFromTransparency", "from_transparency"),
                 })
        {
            hand.Press(button);
            await DoneAsync(agent, "edit_layers", Ops(Op("mask", ("make", make))));
            await AssertDescribedAlikeAsync(hand, agent, $"{button} and edit_layers' mask {make}");
            Assert.AreEqual(PixelsOf(hand), PixelsOf(agent), $"{button} and edit_layers' mask {make} leave the pixels alike");
        }
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_LayersCanvasWidth")]
    [AgentCovers("action:Images/Image_LayersCanvasHeight")]
    [AgentCovers("action:Images/Image_LayersAnchorTopLeft")]
    [AgentCovers("action:Images/Image_LayersAnchorTop")]
    [AgentCovers("action:Images/Image_LayersAnchorTopRight")]
    [AgentCovers("action:Images/Image_LayersAnchorLeft")]
    [AgentCovers("action:Images/Image_LayersAnchorCentre")]
    [AgentCovers("action:Images/Image_LayersAnchorRight")]
    [AgentCovers("action:Images/Image_LayersAnchorBottomLeft")]
    [AgentCovers("action:Images/Image_LayersAnchorBottom")]
    [AgentCovers("action:Images/Image_LayersAnchorBottomRight")]
    [AgentCovers("action:Images/Image_LayersCanvasApply")]
    [AgentCovers("action:Images/Image_LayersCropToSelection")]
    [CoversNode("images-edit-ai-edit-layers")]
    public void TheCanvas_IsSizedFromEachAnchor_AndCroppedToTheSelection_AsEditLayersDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await ThreeLayersAsync();
        using var hand = byHand;
        using var agent = byAgent;
        await SelectAndFillAsync(hand, agent);

        var anchors = new[] { "TopLeft", "Top", "TopRight", "Left", "Centre", "Right", "BottomLeft", "Bottom", "BottomRight" };
        for (int at = 0; at < anchors.Length; at++)
        {
            var (width, height) = at % 2 == 0 ? (80, 60) : (64, 48);
            hand.TypeInto("Image_LayersCanvasWidth", width.ToString(System.Globalization.CultureInfo.InvariantCulture));
            hand.TypeInto("Image_LayersCanvasHeight", height.ToString(System.Globalization.CultureInfo.InvariantCulture));
            hand.Choose($"Image_LayersAnchor{anchors[at]}");
            hand.Press("Image_LayersCanvasApply");
            var anchor = System.Text.RegularExpressions.Regex.Replace(anchors[at], "(?<=[a-z])(?=[A-Z])", "_").ToLowerInvariant();
            await DoneAsync(agent, "edit_layers", Ops(Op("canvas", ("width", width), ("height", height), ("anchor", anchor))));
            await AssertDescribedAlikeAsync(hand, agent, $"the canvas sized {width}×{height} from {anchors[at]}, and edit_layers' canvas from {anchor}");
        }

        foreach (var page in new[] { hand, agent })
            await DoneAsync(page, "select_in_picture", new JsonObject
            {
                ["shapes"] = new JsonArray(new JsonObject { ["shape"] = "rectangle", ["box"] = new JsonArray(4, 4, 30, 24) }),
            });
        hand.Press("Image_LayersCropToSelection");
        await DoneAsync(agent, "edit_layers", Ops(Op("canvas", ("to_selection", true))));
        await AssertDescribedAlikeAsync(hand, agent, "Crop to selection and edit_layers' canvas to the selection");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_SelectFill")]
    [AgentCovers("action:Images/Image_SelectClear")]
    [AgentCovers("action:Images/Image_SelectNewLayer")]
    [AgentCovers("action:Images/Image_SelectMove")]
    [CoversNode("images-edit-ai-edit-layers")]
    public void WhatIsSelected_IsFilledClearedAndLiftedAsEditLayersDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await ThreeLayersAsync();
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolSelect");

        async Task SameAsync(string button, JsonObject op)
        {
            foreach (var page in new[] { hand, agent })
                await DoneAsync(page, "select_in_picture", new JsonObject
                {
                    ["shapes"] = new JsonArray(new JsonObject { ["shape"] = "rectangle", ["box"] = new JsonArray(12, 10, 44, 34) }),
                });
            hand.Press(button);
            await DoneAsync(agent, "edit_layers", Ops(op));
            await AssertDescribedAlikeAsync(hand, agent, $"{button} and edit_layers' {op.ToJsonString()}");
            Assert.AreEqual(PixelsOf(hand), PixelsOf(agent), $"{button} and edit_layers' {op.ToJsonString()} leave the pixels alike");
        }

        var paint = (SKColor)ModelOf(hand).Painting.InkIn(ModelOf(hand).CurrentDocument!.Picture);
        await SameAsync("Image_SelectFill", Op("fill", ("colour", $"#{paint.Red:X2}{paint.Green:X2}{paint.Blue:X2}")));
        await SameAsync("Image_SelectNewLayer", Op("lift", ("copy", true)));
        await SameAsync("Image_SelectMove", Op("lift"));
        await SameAsync("Image_SelectClear", Op("clear"));
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_ArrangeTransform")]
    [AgentCovers("action:Images/Image_ArrangeRotateRight")]
    [AgentCovers("action:Images/Image_ArrangeRotateLeft")]
    [AgentCovers("action:Images/Image_ArrangeFlipHorizontal")]
    [AgentCovers("action:Images/Image_ArrangeFlipVertical")]
    [AgentCovers("action:Images/Image_ArrangeApply")]
    [CoversNode("images-edit-ai-edit-layers")]
    public void ALayer_IsTurnedAndFlippedAsEditLayersTransformsIt() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await ThreeLayersAsync();
        using var hand = byHand;
        using var agent = byAgent;
        await SelectAndFillAsync(hand, agent);
        foreach (var page in new[] { hand, agent }) await DoneAsync(page, "select_in_picture", new JsonObject { ["whole"] = "none" });
        hand.Choose("Image_EditToolMove");

        foreach (var (button, key, value) in new (string, string, JsonNode)[]
                 {
                     ("Image_ArrangeRotateRight", "rotate", 90), ("Image_ArrangeRotateLeft", "rotate", -90),
                     ("Image_ArrangeFlipHorizontal", "flip", "horizontal"), ("Image_ArrangeFlipVertical", "flip", "vertical"),
                 })
        {
            hand.Press("Image_ArrangeTransform");
            hand.Press(button);
            hand.Press("Image_ArrangeApply");
            await DoneAsync(agent, "edit_layers", Ops(Op("transform", (key, value.DeepClone()))));
            await AssertDescribedAlikeAsync(hand, agent, $"{button} applied and edit_layers' transform {key} {value}");
            Assert.AreEqual(PixelsOf(hand), PixelsOf(agent), $"{button} applied and edit_layers' transform {key} {value} leave the pixels alike");
        }
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_PaintFill")]
    [AgentCovers("action:Images/Image_PaintTolerance")]
    [AgentCovers("action:Images/Image_PaintContiguous")]
    [CoversNode("images-edit-ai-edit-layers")]
    public void ThePaintBucket_FillsAsSelectingTheColourAndFillingIt() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await ThreeLayersAsync();
        using var hand = byHand;
        using var agent = byAgent;
        await SelectAndFillAsync(hand, agent);
        foreach (var page in new[] { hand, agent }) await DoneAsync(page, "select_in_picture", new JsonObject { ["whole"] = "none" });

        hand.Choose("Image_EditToolPaint");
        hand.Choose("Image_PaintFill");
        hand.Slide("Image_PaintTolerance", 30);
        hand.Toggle("Image_PaintContiguous");
        var painting = ModelOf(hand).Painting;
        painting.FillAt(new SKPoint(20, 15));
        hand.Settle();

        var paint = (SKColor)painting.InkIn(ModelOf(hand).CurrentDocument!.Picture);
        await DoneAsync(agent, "select_in_picture", new JsonObject
        {
            ["colour"] = new JsonObject
            {
                ["at"] = new JsonArray(20, 15), ["tolerance"] = 30, ["joined"] = painting.Contiguous, ["every_layer"] = painting.SampleMerged,
            },
        });
        await DoneAsync(agent, "edit_layers", Ops(Op("fill", ("colour", $"#{paint.Red:X2}{paint.Green:X2}{paint.Blue:X2}"))));
        await DoneAsync(agent, "select_in_picture", new JsonObject { ["whole"] = "none" });
        await AssertDescribedAlikeAsync(hand, agent, "the bucket and select_in_picture's colour then edit_layers' fill");
        Assert.AreEqual(PixelsOf(hand), PixelsOf(agent), "the bucket and select_in_picture's colour then edit_layers' fill leave the pixels alike");
    });

    /// <summary>A stroke of the Paint panel's tip through <paramref name="points"/>, pressed and dragged as the canvas paints one.</summary>
    private static void Painted(OpenedPage page, params (float X, float Y)[] points)
    {
        var painting = ModelOf(page).Painting;
        Assert.IsTrue(painting.BeginStroke(new SKPoint(points[0].X, points[0].Y), 1f), "the active layer takes paint");
        foreach (var (x, y) in points.Skip(1)) painting.ContinueStroke(new SKPoint(x, y), 1f);
        painting.EndStroke();
        page.Settle();
    }

    private static JsonArray PointsOf(params (float X, float Y)[] points) => new([.. points.Select(p => (JsonNode)new JsonArray(p.X, p.Y))]);

    [TestMethod]
    [AgentCovers("action:Images/Image_PaintBrush")]
    [AgentCovers("action:Images/Image_PaintEraser")]
    [AgentCovers("action:Images/Image_PaintSize")]
    [AgentCovers("action:Images/Image_PaintHardness")]
    [AgentCovers("action:Images/Image_PaintOpacity")]
    [AgentCovers("action:Images/Image_PaintFlow")]
    [CoversNode("images-edit-ai-edit-layers")]
    public void BrushAndEraserStrokes_ArePaintedAsEditLayersPaintsThem() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await ThreeLayersAsync();
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolPaint");
        hand.Choose("Image_PaintBrush");
        hand.Slide("Image_PaintSize", 12);
        hand.Slide("Image_PaintHardness", 40);
        hand.Slide("Image_PaintOpacity", 70);
    hand.Slide("Image_PaintFlow", 50);
        double ownSize = ModelOf(agent).Painting.Size;

        (float, float)[] stroke = [(10, 10), (40, 20), (55, 40)];
        Painted(hand, stroke);
        await DoneAsync(agent, "edit_layers", Ops(Op("paint", ("points", PointsOf(stroke)), ("size", 12), ("hardness", 40), ("opacity", 70), ("flow", 50))));
        Assert.AreEqual(PixelsOf(hand), PixelsOf(agent), "a brush stroke painted and edit_layers' paint leave the pixels alike");

        hand.Choose("Image_PaintEraser");
        (float, float)[] rub = [(20, 5), (22, 25), (20, 45)];
        Painted(hand, rub);
        await DoneAsync(agent, "edit_layers", Ops(Op("paint", ("points", PointsOf(rub)), ("tool", "eraser"), ("size", 12), ("hardness", 40), ("opacity", 70), ("flow", 50))));
        Assert.AreEqual(PixelsOf(hand), PixelsOf(agent), "an eraser stroke and edit_layers' paint with the eraser leave the pixels alike");
        await AssertDescribedAlikeAsync(hand, agent, "strokes painted by hand and by edit_layers");
        Assert.AreEqual(ownSize, ModelOf(agent).Painting.Size, "the panel's own brush is put back after the assistant's stroke");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_LayersColourMode")]
    [AgentCovers("action:Images/Image_LayersColourDepth")]
    [AgentCovers("action:Images/Image_LayersConvertColour")]
    [AgentCovers("action:Images/Image_PaintIntensity")]
    [CoversNode("images-edit-ai-edit-layers")]
    public void ThePicturesColour_IsConvertedAsEditLayersConvertsIt_AndLightIsPaintedInto32Bits() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await ThreeLayersAsync();
        using var hand = byHand;
        using var agent = byAgent;
        await SelectAndFillAsync(hand, agent);
        var layers = ModelOf(hand).Layers;

        foreach (var (model, depth, mode, bits) in new[] { (ColourModel.Grey, ChannelDepth.U16, "grey", 16), (ColourModel.Rgb, ChannelDepth.F32, "rgb", 32) })
        {
            hand.Pick("Image_LayersColourMode", layers.ColourModes.First(c => c.Model == model));
            hand.Pick("Image_LayersColourDepth", layers.ColourDepths.First(c => c.Depth == depth));
            hand.Press("Image_LayersConvertColour");
            await DoneAsync(agent, "edit_layers", Ops(Op("colour", ("mode", mode), ("depth", bits))));
            await AssertDescribedAlikeAsync(hand, agent, $"the picture converted to {mode} {bits}-bit by hand and by edit_layers");
            Assert.AreEqual(PixelsOf(hand), PixelsOf(agent), $"the picture converted to {mode} {bits}-bit leaves the pixels alike");
        }

        // Held as light now, a stroke three stops brighter than the ink.
        hand.Choose("Image_EditToolPaint");
        hand.Choose("Image_PaintBrush");
        hand.Slide("Image_PaintIntensity", 3);
        (float, float)[] stroke = [(8, 8), (50, 30)];
        Painted(hand, stroke);
        await DoneAsync(agent, "edit_layers", Ops(Op("paint", ("points", PointsOf(stroke)), ("intensity", 3))));
        Assert.AreEqual(PixelsOf(hand), PixelsOf(agent), "a stroke painted three stops bright and edit_layers' paint at intensity 3 leave the pixels alike");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_LayersIsolated")]
    [CoversNode("images-edit-ai-edit-layers")]
    public void AGroupsIsolation_IsSetAsEditLayersSetsIt() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await ThreeLayersAsync();
        using var hand = byHand;
        using var agent = byAgent;
        foreach (var page in new[] { hand, agent }) await DoneAsync(page, "edit_layers", Ops(Op("add", ("kind", "group"))));

        hand.Toggle("Image_LayersIsolated");
        bool isolated = ((GroupLayer)ModelOf(hand).CurrentDocument!.Picture.Active!).Isolated;
        await DoneAsync(agent, "edit_layers", Ops(Op("set", ("isolated", isolated))));
        await AssertDescribedAlikeAsync(hand, agent, "a group's isolation toggled and edit_layers' isolated");
    });
}
