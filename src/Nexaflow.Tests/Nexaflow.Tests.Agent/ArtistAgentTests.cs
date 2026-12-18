using System.Text.Json.Nodes;

using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.CuttingOut;
using Nexaflow.Features.Images.Editing.Erasing;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.Editing.Restoring;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.IO.Common;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the Artist page, over a photo and over a layered picture of the test's own: what the model is told of the picture,
/// that each tool does what it says to the picture on the page, and that a turn, a flip, a selection, a new layer and undo leave it
/// as the editor's buttons do.
/// <para>
/// A photo is never made a layered picture here — its working copy is a draft under the user's own local application data — so the
/// layer tools run over a layered picture already. The tools that need a model this machine does not have are proved to say so and
/// to leave the picture alone.
/// </para>
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("images-edit-ai")]
public class ArtistAgentTests
{
    private static ArtistViewModel ModelOf(OpenedPage page) => (ArtistViewModel)page.ViewModel;

    private static void OnAPhoto(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.Artist().OnACopy(), body);

    private static void OnALayeredPicture(Func<OpenedPage, Task> body) => UiTurns.OnUi(async () =>
    {
        using var page = await OpenedPage.OpenAsync(await LayeredAsync());
        await body(page);
    });

    /// <summary>A layered picture of one empty 64 × 48 layer, as <paramref name="change"/> makes it, written to a folder of its own.</summary>
    private static async Task<PageSample> LayeredAsync(Func<LayeredPicture, LayeredPicture>? change = null)
    {
        var folder = TestTemp.CreateSubdirectory("artist-layers-").FullName;
        var files = VirtualFileSystem.Instance;
        using var services = new ImageEditingServices(files, new ImageRecipeStore(TimeSpan.FromHours(1)),
                                                      new RestoredPictures(Path.Combine(folder, "restored"), RestoredPictures.DefaultBudget),
                                                      new CutOutMasks(Path.Combine(folder, "cutouts"), CutOutMasks.DefaultBudget),
                                                      new ErasedPictures(Path.Combine(folder, "erased"), ErasedPictures.DefaultBudget));
        var path = Path.Combine(folder, "canvas.ora");
        var picture = LayeredPicture.Blank(64, 48, LayerBackground.Transparent, "Layer 1");
        await services.WriteLayeredAsync(change?.Invoke(picture) ?? picture, path);
        return Sample(path);
    }

    private static PageSample Sample(string path) => new("Artist", new Dictionary<string, string> { ["path"] = path });

    /// <summary>Calls a tool and gives what the model was answered.</summary>
    private static async Task<string> AnswerAsync(OpenedPage page, string tool, JsonObject? arguments = null)
    {
        var run = await page.CalledAsync(tool, arguments);
        run.AssertCalledOnce(tool);
        return run.AnswerToStep(0);
    }

    private static int QuarterTurns(OpenedPage page) => ModelOf(page).CurrentRecipe.Geometry.QuarterTurns;

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Artist")]
    [CoversNode("images-edit-ai")]
    public void TheModelIsToldThePictureBeingEdited() => OnAPhoto(async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A photo."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "Artist, editing 'photo_01.bmp' — a photo, the reshape tool out.");
        StringAssert.Contains(told, "describe_picture");
    });

    [TestMethod]
    [CoversNode("images-edit-ai")]
    public void ThePageBecomesReady_WithNoPicture_AndWithOneThatCannotBeRead() => UiTurns.OnUi(async () =>
    {
        using var start = await OpenedPage.OpenAsync(new PageSample("Artist", new Dictionary<string, string>()));
        StringAssert.Contains(start.Context, "no picture open yet");

        var folder = TestTemp.CreateSubdirectory("artist-broken-").FullName;
        foreach (var name in new[] { "broken.png", "broken.ora" })
        {
            File.WriteAllText(Path.Combine(folder, name), "not a picture");
            using var broken = await OpenedPage.OpenAsync(Sample(Path.Combine(folder, name)));
            StringAssert.Contains(broken.Context, name, "a picture that cannot be read still says which it is");
            StringAssert.Contains(broken.Context, "could not be read", "and the model is not told there is a picture to work on");
        }

        using var gone = await OpenedPage.OpenAsync(Sample(Path.Combine(folder, "gone.png")));
        StringAssert.Contains(gone.Context, "gone.png");
        StringAssert.Contains(gone.Context, "could not be read");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_MadeWith")]
    [AgentCovers("action:Images/Image_MadeWithRows")]
    [AgentCovers("action:Images/Image_LayersMadeWith")]
    [CoversNode("images-made-with")]
    public void HowAPictureWasMade_IsToldTheModel_AndHowEachLayerWas() => UiTurns.OnUi(async () =>
    {
        var heron = new MadeWith
        {
            Kind   = MakingKind.Drawn,
            Prompt = "a heron at dawn",
            Seed   = 42,
            Model  = new MadeModel("Nexaflow", "z-image-turbo", "Z-Image Turbo", HighQuality: false),
        };
        var drawn = Path.Combine(TestTemp.CreateSubdirectory("artist-made-").FullName, "heron.png");
        File.WriteAllBytes(drawn, Nexaflow.Media.Pictures.Metadata.PictureXmp.WithProperties(Nexaflow.Media.Png.PngEncoder.EncodeRgb(new byte[8 * 8 * 3], 8, 8),
                                                                                           MadeWith.Namespace, MadeWith.Prefix, heron.Properties(), MadeWith.Lists));
        using (var picture = await OpenedPage.OpenAsync(Sample(drawn)))
        {
            await picture.SettleUntilAsync(() => picture.Context.Contains("It was drawn by"), "the picture's record is read");
            StringAssert.Contains(picture.Context, "It was drawn by Z-Image Turbo from \"a heron at dawn\", seed 42");
        }

        using var layered = await OpenedPage.OpenAsync(await LayeredAsync(p => p.WithLayer(p.All.First().Id, layer => layer with { Made = heron })));
        var described = await AnswerAsync(layered, "describe_picture");
        StringAssert.Contains(described, "\"made\":");
        StringAssert.Contains(described, "Z-Image Turbo");
        StringAssert.Contains(described, "a heron at dawn");
    });

    // ── Reading the picture ───────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Artist/describe_picture")]
    [CoversNode("images-edit-ai-describe")]
    public void DescribePicture_GivesTheModelThePicturesState() => OnAPhoto(async page =>
    {
        var answer = await AnswerAsync(page, "describe_picture");

        StringAssert.Contains(answer, "\"file\": \"photo_01.bmp\"");
        StringAssert.Contains(answer, "\"kind\": \"photo\"");
        StringAssert.Contains(answer, $"\"width\": {(int)ModelOf(page).CurrentSession!.Proxy!.SourceSize.Width}");
        StringAssert.Contains(answer, "\"can_undo\": false");
    });

    [TestMethod]
    [AgentCovers("tool:Artist/capture_image")]
    [CoversNode("images-edit-ai-capture")]
    public void CaptureImage_HandsAModelThatSeesThePicture_AndIsNotOfferedToOneThatDoesNot() => OnAPhoto(async page =>
    {
        var blind = await page.CalledAsync("capture_image");
        blind.AssertNotOffered("capture_image");

        var run = await page.CalledAsync("capture_image", seesPictures: true);

        run.AssertCalledOnce("capture_image");
        StringAssert.Contains(run.AnswerToStep(0), "'photo_01.bmp', as edited");
        Assert.IsTrue(run.Model.Conversations[1].Any(message => message.Attachments is { Count: > 0 }), "the picture rides the turn after the call");
    });

    // ── Changing the picture ──────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Artist/edit_picture")]
    [CoversNode("images-edit-ai-edit-picture")]
    public void EditPicture_ChangesTheEditsOnThePage_AndLeavesTheFileAlone() => OnAPhoto(async page =>
    {
        var path = ModelOf(page).CurrentPath!;
        var before = File.ReadAllBytes(path);

        var answer = await AnswerAsync(page, "edit_picture", new JsonObject
        {
            ["turn"] = 1, ["flip"] = "horizontal", ["adjust"] = new JsonObject { ["exposure"] = 1 },
        });

        StringAssert.Contains(answer, "\"quarter_turns\": 1");
        Assert.AreEqual(1, QuarterTurns(page));
        Assert.AreEqual(1, ModelOf(page).CurrentRecipe.Adjustments.Exposure);
        StringAssert.Contains(page.Context, "with edits");
        CollectionAssert.AreEqual(before, File.ReadAllBytes(path), "saving stays the user's");
    });

    [TestMethod]
    [AgentCovers("tool:Artist/history")]
    [CoversNode("images-edit-ai-history")]
    public void History_TakesBackAndPutsBackSteps() => OnAPhoto(async page =>
    {
        await AnswerAsync(page, "edit_picture", new JsonObject { ["turn"] = 1 });

        var undone = await AnswerAsync(page, "history", new JsonObject { ["undo"] = 1 });
        StringAssert.Contains(undone, "Took back 1 step(s)");
        Assert.AreEqual(0, QuarterTurns(page));

        await AnswerAsync(page, "history", new JsonObject { ["redo"] = 1 });
        Assert.AreEqual(1, QuarterTurns(page));
    });

    [TestMethod]
    [AgentCovers("tool:Artist/select_in_picture")]
    [CoversNode("images-ai-act-select-in-picture")]
    public void SelectInPicture_SetsTheSelectionOnThePage() => OnAPhoto(async page =>
    {
        var size = ModelOf(page).CurrentSession!.Proxy!.SourceSize;

        var answer = await AnswerAsync(page, "select_in_picture", new JsonObject { ["whole"] = "all" });

        StringAssert.Contains(answer, $"covers [0,0,{size.Width},{size.Height}]");
        Assert.IsTrue(ModelOf(page).Editor.RegionMarks.Shown is { IsEmpty: false }, "the page shows the selection");

        var none = await AnswerAsync(page, "select_in_picture", new JsonObject { ["whole"] = "none" });
        StringAssert.Contains(none, "Nothing is selected now.");
    });

    [TestMethod]
    [AgentCovers("tool:Artist/edit_layers")]
    [CoversNode("images-edit-ai-edit-layers")]
    public void EditLayers_AppliesTheOperationsToTheLayersOnThePage() => OnALayeredPicture(async page =>
    {
        var answer = await AnswerAsync(page, "edit_layers", new JsonObject
        {
            ["ops"] = new JsonArray(new JsonObject { ["op"] = "add", ["kind"] = "pixels", ["name"] = "Sky" },
                                    new JsonObject { ["op"] = "set", ["opacity"] = 40 }),
        });

        StringAssert.Contains(answer, "\"Sky\"");
        var sky = ModelOf(page).CurrentDocument!.Picture.Active!;
        Assert.AreEqual(("Sky", 0.4), (sky.Name, Math.Round(sky.Opacity, 2)));
        Assert.AreEqual(2, ModelOf(page).Layers.Items.Count);
        StringAssert.Contains(page.Context, "a layered picture of 2 layer(s)");

        var refused = await AnswerAsync(page, "edit_layers", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "shred" }) });
        StringAssert.Contains(refused, "no operation is 'shred'");
    });

    // ── What needs a model this machine does not have ─────────────────────────

    [TestMethod]
    [AgentCovers("tool:Artist/generate_layer")]
    [CoversNode("images-edit-ai-generate-layer")]
    public void GenerateLayer_SaysTheWorkspaceDrawsNoPictures_AndAddsNone() => OnALayeredPicture(async page =>
    {
        var answer = await AnswerAsync(page, "generate_layer", new JsonObject { ["description"] = "a red kite" });

        StringAssert.Contains(answer, "This workspace draws no pictures");
        Assert.AreEqual(1, ModelOf(page).Layers.Items.Count);
    });

    [TestMethod]
    [AgentCovers("tool:Artist/fill_selection")]
    [AgentCovers("tool:Artist/expand_canvas")]
    [AgentCovers("tool:Artist/change_picture")]
    [CoversNode("images-edit-ai-fill-selection")]
    [CoversNode("images-edit-ai-expand-canvas")]
    [CoversNode("images-edit-ai-change-picture")]
    public void TheGenerativeEdits_AreOfferedOnlyWithAnEditingModel_AndBeginNothingWithoutOne() => OnALayeredPicture(async page =>
    {
        var path = ModelOf(page).CurrentPath!;
        var before = File.ReadAllBytes(path);
        var calls = new (string Tool, JsonObject Arguments)[]
        {
            ("fill_selection", new JsonObject { ["description"] = "a red kite" }),
            ("expand_canvas", new JsonObject { ["left"] = 16 }),
            ("change_picture", new JsonObject { ["instruction"] = "make it night" }),
        };

        foreach (var (name, arguments) in calls)
        {
            var run = await page.CalledAsync(name, (JsonObject)arguments.DeepClone());
            run.AssertNotOffered(name);

            // Called all the same, it says why it did not begin and leaves the picture alone.
            var result = await ModelOf(page).GetClientTools().Single(tool => tool.Name == name).InvokeAsync(arguments, CancellationToken.None);

            Assert.IsFalse(result.Success, result.ModelText);
        }

        var picture = ModelOf(page).CurrentDocument!.Picture;
        Assert.AreEqual((64, 48, 1), (picture.Width, picture.Height, ModelOf(page).Layers.Items.Count));
        CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
    });

    [TestMethod]
    [AgentCovers("tool:Artist/erase_in_picture")]
    [AgentCovers("tool:Artist/cut_out")]
    [CoversNode("images-ai-act-erase-in-picture")]
    [CoversNode("images-ai-act-cut-out")]
    public void ErasingAndCuttingOut_SayPictureSelectionCannotRunHere_AndChangeNothing() => OnAPhoto(async page =>
    {
        Assert.IsFalse(ModelOf(page).Cutter.Available, "the suite runs with no picture models; with one, cutting out would write a draft");

        var erased = await AnswerAsync(page, "erase_in_picture", new JsonObject { ["box"] = "1,1,10,10" });
        var cut = await AnswerAsync(page, "cut_out", new JsonObject { ["box"] = "1,1,10,10" });

        StringAssert.Contains(erased, "This machine cannot run picture selection.");
        StringAssert.Contains(cut, "This machine cannot run picture selection.");
        Assert.AreEqual(0, ModelOf(page).CurrentRecipe.Erasures.Length);
        Assert.IsFalse(ModelOf(page).UndoEditCommand.CanExecute(null));
    });

    [TestMethod]
    [AgentCovers("tool:Artist/restore_picture")]
    [CoversNode("images-ai-act-restore-picture")]
    public void RestorePicture_SaysThePictureToolsCannotRunHere_AndChangesNothing() => OnAPhoto(async page =>
    {
        var answer = await AnswerAsync(page, "restore_picture", new JsonObject { ["scale"] = "2" });

        StringAssert.Contains(answer, "This machine cannot run the picture tools.");
        Assert.IsNull(ModelOf(page).CurrentRecipe.Restore);
    });

    [TestMethod]
    [AgentCovers("tool:Artist/describe_scene_depth")]
    [AgentCovers("tool:Artist/blur_background")]
    [AgentCovers("tool:Artist/add_haze")]
    [CoversNode("images-edit-ai-describe-scene-depth")]
    [CoversNode("images-edit-ai-blur-background")]
    [CoversNode("images-edit-ai-add-haze")]
    public void TheDepthTools_SaySceneDepthCannotRunHere_AndChangeNothing() => OnAPhoto(async page =>
    {
        var described = await AnswerAsync(page, "describe_scene_depth");
        var blurred = await AnswerAsync(page, "blur_background", new JsonObject { ["focus"] = "the wall" });
        var hazed = await AnswerAsync(page, "add_haze", new JsonObject { ["density"] = 40 });

        foreach (var answer in new[] { described, blurred, hazed })
            StringAssert.Contains(answer, "This machine cannot run scene depth.");
        Assert.IsNull(ModelOf(page).CurrentRecipe.LensBlur);
        Assert.IsNull(ModelOf(page).CurrentRecipe.DepthHaze);
    });

    // ── The same as the user ──────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("action:Images/Image_EditRotateRight")]
    [AgentCovers("action:Images/Image_EditRotateLeft")]
    [AgentCovers("action:Images/Image_EditFlipHorizontal")]
    [AgentCovers("action:Images/Image_EditFlipVertical")]
    [AgentCovers("action:Images/Image_EditUndo")]
    [AgentCovers("action:Images/Image_EditRedo")]
    [CoversNode("images-edit-ai-edit-picture")]
    [CoversNode("images-edit-ai-history")]
    public void TurningFlippingAndUndoing_LeaveThePictureAsTheEditorsButtonsDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Artist().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Artist().OnACopy());

        async Task SameAsync(string button, string tool, JsonObject arguments)
        {
            byHand.Press(button);
            byHand.Settle();
            await AnswerAsync(byAgent, tool, arguments);

            var (hand, agent) = (ModelOf(byHand).CurrentRecipe.Geometry, ModelOf(byAgent).CurrentRecipe.Geometry);
            Assert.AreEqual(hand, agent, $"{button} and {tool} leave the same geometry");
        }

        await SameAsync("Image_EditRotateRight", "edit_picture", new JsonObject { ["turn"] = 1 });
        await SameAsync("Image_EditRotateRight", "edit_picture", new JsonObject { ["turn"] = 1 });
        await SameAsync("Image_EditRotateLeft", "edit_picture", new JsonObject { ["turn"] = -1 });
        await SameAsync("Image_EditFlipHorizontal", "edit_picture", new JsonObject { ["flip"] = "horizontal" });
        await SameAsync("Image_EditFlipVertical", "edit_picture", new JsonObject { ["flip"] = "vertical" });
        await SameAsync("Image_EditUndo", "history", new JsonObject { ["undo"] = 1 });
        await SameAsync("Image_EditRedo", "history", new JsonObject { ["redo"] = 1 });
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_RegionSelectAll")]
    [CoversNode("images-ai-act-select-in-picture")]
    public void SelectingAll_SelectsWhatTheSelectToolsButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Artist().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Artist().OnACopy());

        byHand.Named<RadioButton>("Image_EditToolSelect").IsChecked = true;
        byHand.Settle();
        byHand.Press("Image_RegionSelectAll");
        byHand.Settle();

        await AnswerAsync(byAgent, "select_in_picture", new JsonObject { ["whole"] = "all" });

        Assert.AreEqual(ModelOf(byHand).Editor.Tool, ModelOf(byAgent).Editor.Tool);
        var description = await AnswerAsync(byHand, "describe_picture");
        StringAssert.Contains(description, "\"bounds\"");
        Assert.AreEqual(description, await AnswerAsync(byAgent, "describe_picture"), "selection, tool and edits alike");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_LayersAddPixel")]
    [CoversNode("images-edit-ai-edit-layers")]
    public void AddingALayer_LeavesTheLayersAsTheLayersPanelButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(await LayeredAsync());
        using var byAgent = await OpenedPage.OpenAsync(await LayeredAsync());

        byHand.Press("Image_LayersAddPixel");
        byHand.Settle();
        await AnswerAsync(byAgent, "edit_layers", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "add", ["kind"] = "pixels" }) });

        static (string, bool)[] Layers(OpenedPage page) => [.. ModelOf(page).Layers.Items.Select(item => (item.Name, item.IsActive))];
        CollectionAssert.AreEqual(Layers(byHand), Layers(byAgent));
        Assert.AreEqual(2, Layers(byAgent).Length);
    });
}
