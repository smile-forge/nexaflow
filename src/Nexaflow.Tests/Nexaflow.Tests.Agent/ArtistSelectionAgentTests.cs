using System.Text.Json.Nodes;

using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.ViewModels;

using static Nexaflow.Tests.Agent.ArtistPages;
using Nexaflow.Visuals.Avalonia.Common.Controls;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The Artist page's selection, cut-out and erasing, done by its buttons and the canvas and by the agent's tools alike: marquees in
/// each mode, a colour picked, refinements, inverting and clearing, finding a thing by a phrase, removing and keeping the background,
/// and erasing — over <see cref="PictureModelDoubles"/> where picture selection or erasing does the work.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("images-edit-ai")]
public class ArtistSelectionAgentTests
{
    /// <summary>What a photo's selection is kept as: the steps it was made by, and the phrase and box picture selection picked with.</summary>
    private static (string? Steps, string? Phrase, RecipeCutBox? Box) Selected(ImageRecipe recipe) =>
        (recipe.CutOut?.Region?.Describe(), recipe.CutOut?.Phrase, recipe.CutOut?.Box);

    /// <summary>What a page has selected as it stands, before anything uses it: the steps it was made by, and what picture selection
    /// picked — by phrase or box.</summary>
    private static string Marked(OpenedPage page)
    {
        var picked = ModelOf(page).Cutter.PickedCutOut;
        return $"{ModelOf(page).Editor.RegionMarks.Region?.Describe()} | {picked?.Phrase} {picked?.Box}";
    }

    private static JsonArray Box(double left, double top, double right, double bottom) => new(left, top, right, bottom);

    /// <summary>A marquee drawn on the canvas as the overlay draws one: its shape and mode the panel's.</summary>
    private static void Drag(OpenedPage page, double left, double top, double right, double bottom)
    {
        var marks = ModelOf(page).Editor.RegionMarks;
        marks.Add(marks.Marquee == MarqueeShape.Ellipse
            ? new RegionEllipse(left, top, right, bottom) { Mode = marks.Mode }
            : new RegionRectangle(left, top, right, bottom) { Mode = marks.Mode });
        page.Settle();
    }

    [TestMethod]
    [AgentCovers("action:Images/Image_SelectRectangle")]
    [AgentCovers("action:Images/Image_SelectEllipse")]
    [AgentCovers("action:Images/Image_RegionModeReplace")]
    [AgentCovers("action:Images/Image_RegionModeAdd")]
    [AgentCovers("action:Images/Image_RegionModeSubtract")]
    [AgentCovers("action:Images/Image_RegionModeIntersect")]
    [CoversNode("images-ai-act-select-in-picture")]
    public void Marquees_InEachMode_SelectAsSelectInPictureSelects() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolSelect");

        var steps = new (string Shape, string ShapeButton, string Mode, string ModeButton, double L, double T, double R, double B)[]
        {
            ("rectangle", "Image_SelectRectangle", "replace", "Image_RegionModeReplace", 20, 20, 120, 90),
            ("ellipse", "Image_SelectEllipse", "add", "Image_RegionModeAdd", 90, 60, 180, 130),
            ("rectangle", "Image_SelectRectangle", "subtract", "Image_RegionModeSubtract", 20, 20, 60, 90),
            ("ellipse", "Image_SelectEllipse", "intersect", "Image_RegionModeIntersect", 40, 30, 170, 120),
        };
        foreach (var (shape, shapeButton, mode, modeButton, l, t, r, b) in steps)
        {
            hand.Choose(shapeButton);
            hand.Choose(modeButton);
            Drag(hand, l, t, r, b);
            await DoneAsync(agent, "select_in_picture", new JsonObject
            {
                ["shapes"] = new JsonArray(new JsonObject { ["shape"] = shape, ["box"] = Box(l, t, r, b), ["mode"] = mode }),
            });
            await AssertAlikeAsync(hand, agent, Selected, $"a {shape} drawn in {mode} and select_in_picture's");
            Assert.AreEqual(Marked(hand), Marked(agent), $"a {shape} drawn in {mode} and select_in_picture's");
            await AssertDescribedAlikeAsync(hand, agent, $"a {shape} drawn in {mode} and select_in_picture's");
        }
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_RegionRefineBy")]
    [AgentCovers("action:Images/Image_RegionGrow")]
    [AgentCovers("action:Images/Image_RegionShrink")]
    [AgentCovers("action:Images/Image_RegionFeather")]
    [AgentCovers("action:Images/Image_RegionSmooth")]
    [AgentCovers("action:Images/Image_RegionInvert")]
    [AgentCovers("action:Images/Image_RegionDeselect")]
    [AgentCovers("action:Images/Image_CutOutClear")]
    [CoversNode("images-ai-act-select-in-picture")]
    public void Refining_Inverting_AndClearing_ChangeTheSelectionAsSelectInPictureDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        var rectangle = new JsonObject { ["shapes"] = new JsonArray(new JsonObject { ["shape"] = "rectangle", ["box"] = Box(30, 30, 150, 110) }) };
        foreach (var page in new[] { hand, agent }) await DoneAsync(page, "select_in_picture", rectangle.DeepClone().AsObject());
        hand.Choose("Image_EditToolSelect");

        hand.Slide("Image_RegionRefineBy", 6);
        foreach (var (button, how) in new[] { ("Image_RegionGrow", "grow"), ("Image_RegionShrink", "shrink"), ("Image_RegionFeather", "feather"), ("Image_RegionSmooth", "smooth") })
        {
            hand.Press(button);
            await DoneAsync(agent, "select_in_picture", new JsonObject { ["refine"] = new JsonArray(new JsonObject { ["how"] = how, ["by"] = 6 }) });
            await AssertAlikeAsync(hand, agent, Selected, $"{button} by the amount set and select_in_picture's {how}");
            Assert.AreEqual(Marked(hand), Marked(agent), $"{button} by the amount set and select_in_picture's {how}");
        }

        hand.Press("Image_RegionInvert");
        await DoneAsync(agent, "select_in_picture", new JsonObject { ["whole"] = "invert" });
        await AssertAlikeAsync(hand, agent, Selected, "Invert and select_in_picture's");
        Assert.AreEqual(Marked(hand), Marked(agent), "Invert and select_in_picture's");
        await AssertDescribedAlikeAsync(hand, agent, "Invert and select_in_picture's");

        foreach (var deselect in new[] { "Image_RegionDeselect", "Image_CutOutClear" })
        {
            foreach (var page in new[] { hand, agent }) await DoneAsync(page, "select_in_picture", rectangle.DeepClone().AsObject());
            hand.Press(deselect);
            await DoneAsync(agent, "select_in_picture", new JsonObject { ["whole"] = "none" });
            await AssertAlikeAsync(hand, agent, Selected, $"{deselect} and select_in_picture's none");
            Assert.AreEqual(Marked(hand), Marked(agent), $"{deselect} and select_in_picture's none");
            await AssertDescribedAlikeAsync(hand, agent, $"{deselect} and select_in_picture's none");
        }
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_SelectColour")]
    [AgentCovers("action:Images/Image_RegionTolerance")]
    [AgentCovers("action:Images/Image_RegionJoined")]
    [CoversNode("images-ai-act-select-in-picture")]
    public void AColourClicked_SelectsAsSelectInPicturesColourDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolSelect");
        hand.Choose("Image_SelectColour");
        hand.Slide("Image_RegionTolerance", 40);
        hand.Toggle("Image_RegionJoined");

        var marks = ModelOf(hand).Editor.RegionMarks;
        await marks.SelectColourAsync(new MarkupPoint(50, 40), marks.Mode);
        await DoneAsync(agent, "select_in_picture", new JsonObject
        {
            ["colour"] = new JsonObject { ["at"] = new JsonArray(50, 40), ["tolerance"] = 40, ["joined"] = marks.ColourJoined },
        });
        await AssertAlikeAsync(hand, agent, Selected, "a colour clicked and select_in_picture's colour");
        Assert.AreEqual(Marked(hand), Marked(agent), "a colour clicked and select_in_picture's colour");
        await AssertDescribedAlikeAsync(hand, agent, "a colour clicked and select_in_picture's colour");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_RegionEveryLayer")]
    [CoversNode("images-ai-act-select-in-picture")]
    public void AColourClickedOverEveryLayer_SelectsAsSelectInPicturesColourDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(() => LayeredAsync());
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolSelect");
        hand.Choose("Image_SelectColour");
        var marks = ModelOf(hand).Editor.RegionMarks;
        if (marks.ColourEveryLayer) hand.Toggle("Image_RegionEveryLayer");
        hand.Toggle("Image_RegionEveryLayer");

        await marks.SelectColourAsync(new MarkupPoint(10, 10), marks.Mode);
        await DoneAsync(agent, "select_in_picture", new JsonObject
        {
            ["colour"] = new JsonObject
            {
                ["at"] = new JsonArray(10, 10), ["tolerance"] = marks.ColourTolerance, ["joined"] = marks.ColourJoined, ["every_layer"] = true,
            },
        });
        await AssertDescribedAlikeAsync(hand, agent, "a colour clicked over every layer and select_in_picture's every_layer");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_CutOutPhrase")]
    [AgentCovers("action:Images/Image_CutOutFind")]
    [AgentCovers("action:Images/Image_CutOutRemoveBackground")]
    [AgentCovers("action:Images/Image_CutOutKeepBackground")]
    [CoversNode("images-ai-act-select-in-picture")]
    [CoversNode("images-edit-ai-edit-picture")]
    public void FindingAThing_AndRemovingAndKeepingTheBackground_AreAsTheToolsDoThem() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolSelect");

        hand.TypeInto("Image_CutOutPhrase", "the mug");
        hand.Press("Image_CutOutFind");
        await DoneAsync(agent, "select_in_picture", new JsonObject { ["find"] = "the mug" });
        await AssertAlikeAsync(hand, agent, Selected, "the mug found by the panel and by select_in_picture");
        Assert.AreEqual(Marked(hand), Marked(agent), "the mug found by the panel and by select_in_picture");
        await AssertDescribedAlikeAsync(hand, agent, "the mug found by the panel and by select_in_picture");

        hand.Press("Image_CutOutRemoveBackground");
        await DoneAsync(agent, "edit_picture", new JsonObject { ["background"] = "remove" });
        await AssertDescribedAlikeAsync(hand, agent, "Remove background and edit_picture's");

        hand.Press("Image_CutOutKeepBackground");
        await DoneAsync(agent, "edit_picture", new JsonObject { ["background"] = "keep" });
        await AssertDescribedAlikeAsync(hand, agent, "Keep background and edit_picture's");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_EraseFillAi")]
    [AgentCovers("action:Images/Image_EraseFillContentAware")]
    [AgentCovers("action:Images/Image_EraseApply")]
    [CoversNode("images-ai-act-erase-in-picture")]
    public void ErasingWhatIsMarked_ErasesAsEraseInPictureErasesWhatItBoxes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, models) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolRetouch");

        foreach (var (button, fill) in new[] { ("Image_EraseFillAi", "ai"), ("Image_EraseFillContentAware", "content-aware") })
        {
            hand.Choose(button);
            var marks = ModelOf(hand).Editor.EraseMarks;
            marks.BeginStroke(new MarkupPoint(80, 60), marks: true);
            marks.ContinueStroke(new MarkupPoint(120, 90), 2);
            marks.EndStroke();
            hand.Settle();
            hand.Press("Image_EraseApply");
            await DoneAsync(agent, "erase_in_picture", new JsonObject { ["box"] = "70,55,130,95", ["fill"] = fill });
            await AssertAlikeAsync(hand, agent, recipe => string.Join(",", recipe.Erasures.Select(erase => erase.Fill)), $"{button} and erase_in_picture's {fill}");
            await AssertDescribedAlikeAsync(hand, agent, $"{button} and erase_in_picture's {fill}");
        }
        Assert.IsTrue(models.Erasing.Asks > 0, "the AI fill erased by the picture model");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_SelectLasso")]
    [AgentCovers("action:Images/Image_SelectPolygon")]
    [CoversNode("images-ai-act-select-in-picture")]
    public void ALassoAndAPolygon_SelectAsSelectInPicturesOutlines() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolSelect");
        var marks = ModelOf(hand).Editor.RegionMarks;

        // A lasso drawn freehand, closed as the canvas closes it.
        MarkupPoint[] lasso = [new(30, 20), new(110, 25), new(140, 80), new(90, 120), new(35, 95)];
        hand.Choose("Image_SelectLasso");
        marks.Add(new RegionPolygon { Points = [.. lasso], Mode = marks.Mode });
        hand.Settle();
        await DoneAsync(agent, "select_in_picture", new JsonObject
        {
            ["shapes"] = new JsonArray(new JsonObject { ["shape"] = "polygon", ["points"] = Points(lasso), ["mode"] = "replace" }),
        });
        await AssertAlikeAsync(hand, agent, Selected, "a lasso drawn and select_in_picture's polygon");
        Assert.AreEqual(Marked(hand), Marked(agent), "a lasso drawn and select_in_picture's polygon");

        // A polygon clicked corner by corner and closed, added to it.
        MarkupPoint[] corners = [new(120, 60), new(180, 60), new(180, 130), new(120, 130)];
        hand.Choose("Image_SelectPolygon");
        hand.Choose("Image_RegionModeAdd");
        foreach (var corner in corners) marks.AddDraftPoint(corner, marks.Mode);
        marks.CloseDraft();
        hand.Settle();
        await DoneAsync(agent, "select_in_picture", new JsonObject
        {
            ["shapes"] = new JsonArray(new JsonObject { ["shape"] = "polygon", ["points"] = Points(corners), ["mode"] = "add" }),
        });
        await AssertAlikeAsync(hand, agent, Selected, "a polygon clicked and select_in_picture's polygon added");
        Assert.AreEqual(Marked(hand), Marked(agent), "a polygon clicked and select_in_picture's polygon added");
        await AssertDescribedAlikeAsync(hand, agent, "outlines drawn by hand and by select_in_picture");
    });

    private static JsonArray Points(IEnumerable<MarkupPoint> points) => new([.. points.Select(p => (JsonNode)new JsonArray(p.X, p.Y))]);

    [TestMethod]
    [AgentCovers("action:Images/Image_SelectDistance")]
    [AgentCovers("action:Images/Image_RegionDistanceSpan")]
    [AgentCovers("action:Images/Image_RegionDistanceSoftness")]
    [CoversNode("images-ai-act-select-in-picture")]
    public void WhatLiesWithinASpanOfDistance_IsSelectedAsSelectInPicturesDistanceSelectsIt() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolSelect");

        hand.Choose("Image_SelectDistance");
        var span = hand.Named<RangeSlider>("Image_RegionDistanceSpan");
        span.UpperValue = 70;
        span.LowerValue = 20;
        hand.Settle();
        hand.Slide("Image_RegionDistanceSoftness", 10);
        await DoneAsync(agent, "select_in_picture", new JsonObject { ["distance"] = new JsonObject { ["near"] = 0.2, ["far"] = 0.7, ["softness"] = 0.1 } });

        await AssertAlikeAsync(hand, agent, Selected, "a span of distance set by the sliders and select_in_picture's distance");
        Assert.AreEqual(Marked(hand), Marked(agent), "a span of distance set by the sliders and select_in_picture's distance");
        await AssertDescribedAlikeAsync(hand, agent, "a span of distance set by the sliders and select_in_picture's distance");
    var spans = (Hand: ModelOf(hand).Editor.RegionMarks.Region?.Describe(), Agent: ModelOf(agent).Editor.RegionMarks.Region?.Describe());
        Assert.AreEqual("distance:Replace:0.2,0.7:0.1", spans.Agent, "a span of distance is what is selected");
        Assert.AreEqual(spans.Hand, spans.Agent, "the span set by the sliders and select_in_picture's distance alike");
    });

    /// <summary>What a photo's erasures are: how each was filled, healed from where, and what it erased.</summary>
    private static string Erased(ImageRecipe recipe) =>
        string.Join(" | ", recipe.Erasures.Select(e => $"{e.Fill} {e.HealFrom} {e.Region?.Describe()} {e.Pick?.Box} {e.Strokes.Length}"));

    [TestMethod]
    [AgentCovers("action:Images/Image_SelectErase")]
    [AgentCovers("action:Images/Image_EraseFillHeal")]
    [CoversNode("images-ai-act-erase-in-picture")]
    public void WhatIsSelected_IsErasedAndHealed_AsEraseInPictureErasesIt() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await PairAsync(PhotoAsync);
        using var hand = byHand;
        using var agent = byAgent;
        var box = new JsonObject { ["shapes"] = new JsonArray(new JsonObject { ["shape"] = "rectangle", ["box"] = new JsonArray(60, 40, 110, 80) }) };

        foreach (var page in new[] { hand, agent }) await DoneAsync(page, "select_in_picture", box.DeepClone().AsObject());
        hand.Choose("Image_EditToolSelect");
        hand.Press("Image_SelectErase");
        hand.Choose("Image_EraseFillContentAware");
        hand.Press("Image_EraseApply");
        await DoneAsync(agent, "erase_in_picture", new JsonObject { ["selection"] = true, ["fill"] = "content-aware" });
        await AssertAlikeAsync(hand, agent, Erased, "Erase on what is selected and erase_in_picture's selection");

        foreach (var page in new[] { hand, agent }) await DoneAsync(page, "select_in_picture", box.DeepClone().AsObject());
        hand.Choose("Image_EditToolSelect");
        hand.Press("Image_SelectErase");
        hand.Choose("Image_EraseFillHeal");
        ModelOf(hand).Editor.EraseMarks.SetHealSource(new MarkupPoint(20, 20));   // as an Alt-click on the canvas sets it
        hand.Settle();
        hand.Press("Image_EraseApply");
        await DoneAsync(agent, "erase_in_picture", new JsonObject { ["selection"] = true, ["fill"] = "heal", ["heal_from"] = new JsonArray(20, 20) });
        await AssertAlikeAsync(hand, agent, Erased, "Heal on what is selected and erase_in_picture's heal");
        await AssertDescribedAlikeAsync(hand, agent, "what is selected erased and healed by hand and by erase_in_picture");
    });
}
