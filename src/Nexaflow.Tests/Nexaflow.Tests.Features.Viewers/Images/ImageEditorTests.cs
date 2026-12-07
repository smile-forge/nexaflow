using Nexaflow.IO.Common;
using System.IO;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Features.Images.FileActions;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using NSubstitute;
using SkiaSharp;
using static Nexaflow.Tests.Features.Images.EditingFixtures;
using System.Collections.Immutable;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Localization;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// Edit mode's controls, at the view-model behind each: the crop frame and its presets, straightening and the level
/// line, the sliders and auto enhance, every markup tool, resize, export, compare, revert, save and save as copy.
/// <para>
/// Each test opens a copy of the generated photo stored on its side (<see cref="OrientedPhotoSample"/>) with a
/// shell that really runs what is marshalled to the UI and queued in the background, so the editor sees a decoded
/// picture and a presented frame exactly as it does in the app.
/// </para>
/// </summary>
[TestClass]
public class ImageEditorTests
{
    private string _dir = string.Empty;
    private string _photo = string.Empty;
    private ViewerUiThread _ui = null!;

    [TestInitialize]
    public void CopyThePhoto()
    {
        _dir = TempDirectory();
        _photo = CopyOfSample(_dir, OrientedPhotoSample.FileName);
        _ui = new ViewerUiThread();
    }

    [TestCleanup]
    public void RemoveTheCopy()
    {
        _ui.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    /// <summary>A shell whose UI hops and background tasks run, the confirmations say yes, and the save picker returns <paramref name="saveAs"/>.</summary>
    private IShellServices Shell(string? saveAs = null)
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => _ui.Run(call.Arg<Action>()));
        shell.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        shell.PickSaveFileAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<string?>(), Arg.Any<long>()).Returns(saveAs);
        ViewerUiThread.RunQueuedTasksAtOnce(shell);
        shell.When(s => s.ShowConfirmation(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Action>(), Arg.Any<Action>()))
             .Do(call => call.ArgAt<Action>(2)());
        return shell;
    }

    /// <summary>The viewer in edit mode over the copied photo, once a frame of it is on screen.</summary>
    private ArtistViewModel Editing(IShellServices? shell = null)
    {
        var vm = _ui.Invoke(() => new ArtistViewModel(_photo, shell ?? Shell(), new ImageEditingServices(VirtualFileSystem.Instance, new ImageRecipeStore(TimeSpan.FromHours(1)))));
        Settle(vm);
        Assert.IsNotNull(vm.Canvas, "the photo was never decoded and presented");
        return vm;
    }

    /// <summary>Waits for whatever render the last change asked for to land.</summary>
    private static void Settle(ArtistViewModel vm, Func<bool>? until = null) => Settle(vm.Stage, until, () => vm.Editor.ShowOriginal);

    /// <summary>Waits until the stage has drawn the picture as its recipe stands — the photo as it was, while the original is shown.</summary>
    private static void Settle(PictureStage stage, Func<bool>? until = null, Func<bool>? original = null)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(10))
        {
            if (stage.Canvas is { } canvas && canvas.Recipe.Equals(original?.Invoke() == true ? ImageRecipe.Identity : stage.CurrentRecipe)
                && (until?.Invoke() ?? true)) return;
            Thread.Sleep(10);
        }
    }

    /// <summary>Runs a gesture on the UI thread, where the editor reads the ink it draws with, and waits for it.</summary>
    private void OnUi(Action gesture) => _ui.Run(gesture).GetAwaiter().GetResult();

    private static int Steps(ArtistViewModel vm)
    {
        int steps = 0;
        while (vm.UndoEditCommand.CanExecute(null)) { vm.UndoEditCommand.Execute(null); steps++; }
        for (int i = 0; i < steps; i++) vm.RedoEditCommand.Execute(null);
        return steps;
    }

    // The annotations of the markup layer the Markup tool marks.
    private static ImmutableArray<MarkupElement> Notes(ArtistViewModel vm)
        => vm.CurrentDocument?.Picture.Active is MarkupLayer layer ? layer.Elements : [];

    // The sample is stored 64×32 on its side, so upright it is 32 wide and 64 tall.
    private static readonly SKSize Upright = new(OrientedPhotoSample.StoredHeight, OrientedPhotoSample.StoredWidth);

    // ── Crop ────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-edit-crop")]
    public void DraggingACropHandle_IsOneStep_AndStopsAtThePicturesEdge()
    {
        var vm = Editing();
        var editor = vm.Editor;
        var shown = editor.ShownCrop!.Value;
        var corner = new SKPoint(shown.Right, shown.Bottom);

        Assert.AreEqual(CropHandle.BottomRight, editor.CropHandleAt(corner, 4));
        editor.BeginCropDrag(CropHandle.BottomRight, corner);
        editor.ContinueCropDrag(corner - new SKPoint(shown.Width / 4, shown.Height / 4));
        editor.ContinueCropDrag(corner - new SKPoint(shown.Width / 2, shown.Height / 2));
        editor.EndCropDrag();

        var crop = vm.CurrentRecipe.Geometry.Crop!.Value;
        Assert.AreEqual(Upright.Width / 2, crop.Width, 0.5, "half the picture across");
        Assert.AreEqual(1, Steps(vm), "a drag is one undo step, however far it went");

        editor.BeginCropDrag(CropHandle.Move, new SKPoint(shown.Left + 1, shown.Top + 1));
        editor.ContinueCropDrag(new SKPoint(shown.Left + 10_000, shown.Top + 1));
        editor.EndCropDrag();
        Assert.AreEqual(Upright.Width, vm.CurrentRecipe.Geometry.Crop!.Value.Right, 0.5, "moved as far as the edge, no further");
    }

    [TestMethod]
    [CoversNode("images-edit-aspect")]
    public void AnAspectPreset_ShapesTheCrop_AndPortraitTurnsIt()
    {
        var editor = Editing().Editor;

        editor.Aspect = AspectPreset.Square;
        var square = editor.ShownCrop!.Value;
        Assert.AreEqual(square.Width, square.Height, 0.5);

        editor.Aspect = AspectPreset.FourThree;
        var across = editor.ShownCrop!.Value;
        Assert.AreEqual(4.0 / 3, across.Width / across.Height, 0.02);

        editor.AspectPortrait = true;
        var upright = editor.ShownCrop!.Value;
        Assert.AreEqual(3.0 / 4, upright.Width / upright.Height, 0.02);
    }

    [TestMethod]
    [CoversNode("images-edit-straighten")]
    public void StraighteningThroughASteepAngleAndBack_LeavesTheCropAsItWas()
    {
        var vm = Editing();
        var editor = vm.Editor;
        editor.Aspect = AspectPreset.Square;
        var before = vm.CurrentRecipe.Geometry.Crop;

        editor.BeginGesture();
        editor.Straighten = 30;
        Assert.IsTrue(vm.CurrentRecipe.Geometry.Crop!.Value.Width < before!.Value.Width, "shrunk to stay on the picture");
        editor.Straighten = 0;
        editor.EndGesture();

        Assert.AreEqual(before, vm.CurrentRecipe.Geometry.Crop, "the drag is measured from where it began");
        Assert.IsTrue(CropGeometry.Contains(Upright, vm.CurrentRecipe.Geometry.StraightenDegrees, vm.CurrentRecipe.Geometry.Crop!.Value));
    }

    [TestMethod]
    [CoversNode("images-edit-level")]
    public void ALevelLine_StraightensAndDisarmsTheTool()
    {
        var editor = Editing().Editor;
        editor.IsLevelTool = true;

        editor.Level(new SKPoint(0, 0), new SKPoint(100, (float)(100 * Math.Tan(4 * Math.PI / 180))));

        Assert.AreEqual(-4, editor.Straighten, 0.11);
        Assert.IsFalse(editor.IsLevelTool, "one line, then the tool puts itself away");
    }

    [TestMethod]
    [CoversNode("images-edit-crop")]
    public void EscWhileCropping_GoesBackToTheCropTheToolOpenedWith()
    {
        var vm = Editing();
        vm.Editor.Aspect = AspectPreset.Square;
        Assert.IsTrue(vm.Editor.CancelCrop());
        Assert.IsNull(vm.CurrentRecipe.Geometry.Crop);
        Assert.IsFalse(vm.Editor.CancelCrop(), "nothing changed since: Esc means leave");
    }

    // ── Adjust ──────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-edit-adjust")]
    public void ASliderDrag_IsOneStep_AndDoubleClickingResetsIt()
    {
        var vm = Editing();
        var editor = vm.Editor;

        editor.BeginGesture();
        for (int i = 1; i <= 10; i++) editor.Contrast = i * 5;
        editor.EndGesture();
        editor.Shadows = 20;

        Assert.AreEqual(50, vm.CurrentRecipe.Adjustments.Contrast);
        Assert.AreEqual(2, Steps(vm));

        editor.ResetAdjustmentsCommand.Execute(null);
        Assert.IsTrue(vm.CurrentRecipe.Adjustments.IsIdentity);
    }

    [TestMethod]
    [CoversNode("images-edit-auto")]
    public void AutoEnhance_SetsTheSliders_AsOneUndoableStep()
    {
        var vm = Editing();
        vm.Editor.AutoEnhanceCommand.Execute(null);

        Assert.IsFalse(vm.CurrentRecipe.Adjustments.IsIdentity, "the quadrant photo is far from neutral");
        vm.UndoEditCommand.Execute(null);
        Assert.IsTrue(vm.CurrentRecipe.Adjustments.IsIdentity);
    }

    // ── Markup ──────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-edit-markup-tools")]
    public void EachDrawingToolLeavesItsAnnotation_AndAClickThatDrewNothingLeavesNone()
    {
        var vm = Editing();
        var editor = vm.Editor;
        editor.Tool = EditTool.Markup;

        OnUi(() =>
        {
            foreach (var tool in new[] { MarkupTool.Arrow, MarkupTool.Box, MarkupTool.Pen, MarkupTool.Highlighter })
            {
                editor.MarkupTool = tool;
                editor.MarkupPress(new SKPoint(4, 4), 1);
                editor.MarkupDrag(new SKPoint(14, 20), 0.5f);
                editor.MarkupDrag(new SKPoint(24, 40), 0.5f);
                editor.MarkupRelease();
            }
        });
        CollectionAssert.AreEqual(new[] { typeof(MarkupArrow), typeof(MarkupBox), typeof(MarkupStroke), typeof(MarkupStroke) },
                                  Notes(vm).Select(m => m.GetType()).ToArray(), "drawn on a markup layer made for them");
        Assert.AreEqual(2, vm.CurrentDocument!.Picture.Layers.Length, "the photo became a layered picture, the markup layer above it");
        Assert.AreEqual(StrokeStyle.Highlighter, ((MarkupStroke)Notes(vm)[3]).Style);
        Assert.AreEqual(3, ((MarkupStroke)Notes(vm)[2]).Points.Length);
        Assert.AreEqual(4, Steps(vm), "one step per annotation, the first with the layer it made");

        OnUi(() =>
        {
            editor.MarkupTool = MarkupTool.Arrow;
            editor.MarkupPress(new SKPoint(4, 4), 1);
            editor.MarkupRelease();
        });
        Assert.AreEqual(4, Notes(vm).Length, "a click is not an arrow");
    }

    [TestMethod]
    [CoversNode("images-edit-markup-tools")]
    public void TextIsTypedIntoItsAnnotation_AndOneLeftEmptyIsDropped()
    {
        var vm = Editing();
        var editor = vm.Editor;
        editor.Tool = EditTool.Markup;
        editor.MarkupTool = MarkupTool.Text;
        bool asked = false;
        editor.TextEditRequested += () => asked = true;

        OnUi(() => editor.MarkupPress(new SKPoint(5, 5), 1));
        Assert.IsTrue(asked, "the view is asked to focus the text box");
        OnUi(() =>
        {
            editor.SelectedText = "H";
            editor.SelectedText = "Hi";
            editor.EndTextEdit();
        });

        Assert.AreEqual("Hi", ((MarkupText)Notes(vm).Single()).Text);
        Assert.AreEqual(1, Steps(vm), "placing and typing are one step");

        OnUi(() =>
        {
            editor.MarkupPress(new SKPoint(9, 9), 1);
            editor.EndTextEdit();
        });
        Assert.AreEqual(1, Notes(vm).Length, "nothing typed, nothing kept");
    }

    [TestMethod]
    [CoversNode("images-edit-markup-select")]
    public void AnAnnotationCanBeSelected_Moved_AndDeleted()
    {
        var vm = Editing();
        var editor = vm.Editor;
        editor.Tool = EditTool.Markup;
        vm.CurrentSession!.History.Commit(vm.CurrentRecipe with { Markup = [new MarkupBox { Corner = new(2, 2), OppositeCorner = new(20, 20), StrokeWidth = 2 }] });

        editor.MarkupTool = MarkupTool.Select;
        editor.MarkupPress(new SKPoint(2, 10), 2);
        Assert.IsTrue(editor.HasSelection, "what the photo's recipe annotated is chosen, taken over by a markup layer");
        Assert.AreEqual(0, ((PictureLayer)vm.CurrentDocument!.Picture.Layers[0]).Recipe.Markup.Length, "and kept there alone");
        editor.MarkupDrag(new SKPoint(7, 10), 0.5f);
        editor.MarkupRelease();
        Assert.AreEqual(new MarkupPoint(7, 2), ((MarkupBox)Notes(vm)[0]).Corner, "moved where it was, on the layer placed as the photo draws");
        Settle(vm, () => editor.SelectedOutline is not null);
        Assert.IsNotNull(editor.SelectedOutline, "the selection is drawn around it, once the picture with it moved is shown");

        editor.DeleteSelectedCommand.Execute(null);
        Assert.AreEqual(0, Notes(vm).Length);
        Assert.IsFalse(editor.DeleteSelectedCommand.CanExecute(null));

        editor.MarkupPress(new SKPoint(30, 50), 2);
        Assert.IsFalse(editor.HasSelection, "a click on nothing selects nothing");
    }

    [TestMethod]
    [CoversNode("images-edit-markup-style")]
    public void TheStyleControls_ApplyToTheSelectedAnnotation()
    {
        var vm = Editing();
        var editor = vm.Editor;
        editor.Tool = EditTool.Markup;
        vm.CurrentSession!.History.Commit(vm.CurrentRecipe with { Markup = [new MarkupBox { Corner = new(2, 2), OppositeCorner = new(20, 20), StrokeWidth = 2 }] });
        editor.MarkupTool = MarkupTool.Select;
        editor.MarkupPress(new SKPoint(2, 10), 2);
        editor.MarkupRelease();

        editor.InkColour = ColorSpec.Custom(Avalonia.Media.Color.FromRgb(0x12, 0x34, 0x56));
        editor.Weight = 20;
        editor.FillBoxes = true;

        var box = (MarkupBox)Notes(vm)[0];
        Assert.AreEqual(0xFF123456u, box.Color);
        Assert.AreEqual(20 * Math.Max(Upright.Width, Upright.Height) / 800.0, box.StrokeWidth, 1e-6, "weight is relative to the picture");
        Assert.AreEqual(0x40123456u, box.Fill, "a wash of the ink");
    }

    [TestMethod]
    [CoversNode("images-edit-markup-style")]
    public void TheSharedColour_IsChosenFromThePalette_AddedToIt_AndTakenOff_ShownWhereAToolUsesIt()
    {
        var vm = Editing();
        var colours = vm.Colours;
        vm.Editor.Tool = EditTool.Crop;
        Assert.IsFalse(colours.IsShown, "Crop uses no colour");
        vm.Editor.Tool = EditTool.Markup;
        Assert.IsTrue(colours.IsShown, "Markup draws in it");
        vm.Editor.Tool = EditTool.Paint;
        Assert.IsTrue(colours.IsShown, "Paint paints in it");

        var swatch = colours.Palette[2];
        colours.ChooseCommand.Execute(swatch);
        Assert.AreEqual(swatch.Colour, vm.Editor.InkColour, "chosen from the palette, it is what is drawn with");

        var mine = ColorSpec.Custom(Avalonia.Media.Color.FromRgb(0x12, 0x34, 0x56));
        vm.Editor.InkColour = mine;
        int count = colours.Palette.Count;
        colours.AddCommand.Execute(null);
        Assert.AreEqual(mine, colours.Palette[0].Colour, "added first");
        colours.AddCommand.Execute(null);
        Assert.AreEqual(count + 1, colours.Palette.Count, "and only once");
        colours.RemoveCommand.Execute(colours.Palette[0]);
        Assert.AreEqual(count, colours.Palette.Count, "taken off again");
    }

    // ── Resize, export ──────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-edit-resize")]
    public void ResizingByPercentOrPixels_SetsTheSavedSize()
    {
        var vm = Editing();
        var editor = vm.Editor;

        editor.ResizePercent = 50;
        StringAssert.Contains(editor.OutputSizeText, "16");

        editor.ResizeByPixels = true;
        Assert.IsTrue(editor.ResizeByPixels, "the choice holds");
        editor.ResizeWidth = 8;
        Assert.AreEqual(new SKSizeI(8, 16), vm.CurrentSession!.OutputSize(vm.CurrentRecipe), "the height follows, proportions kept");

        editor.ResetResizeCommand.Execute(null);
        Assert.IsNull(vm.CurrentRecipe.Resize);
        editor.ResizeByPixels = true;
        Assert.IsTrue(editor.ResizeByPixels, "choosing pixels without changing the size is no edit, but the panel remembers");
        Assert.IsNull(vm.CurrentRecipe.Resize);
    }

    [TestMethod]
    [CoversNode("images-edit-export")]
    public void ExportOptions_AreKeptWithTheEdits()
    {
        var vm = Editing();
        vm.Editor.StripMetadata = true;
        vm.Editor.Quality = 70;
        Assert.AreEqual(new RecipeExport { StripMetadata = true, JpegQuality = 70 }, vm.CurrentRecipe.Export);
        vm.Editor.Quality = 10;
        Assert.AreEqual(50, vm.CurrentRecipe.Export.JpegQuality, "never below what still looks like the photo");
    }

    // ── The toolbar ─────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-edit-compare")]
    public void BeforeShowsThePhotoAsItIsOnDisk()
    {
        var vm = Editing();
        vm.Stage.RotateRightCommand.Execute(null);
        Settle(vm);
        Assert.AreEqual(1, vm.Canvas!.Recipe.Geometry.QuarterTurns);

        vm.Editor.ShowOriginal = true;
        Settle(vm);
        Assert.IsTrue(vm.Canvas!.Recipe.IsIdentity, "the presented frame is the unedited photo");
        Assert.AreEqual(1, vm.CurrentRecipe.Geometry.QuarterTurns, "and the edits are untouched");
    }

    [TestMethod]
    [CoversNode("images-edit-revert")]
    public void RevertIsUndoable()
    {
        var vm = Editing();
        vm.Stage.RotateRightCommand.Execute(null);
        vm.Stage.RevertEditsCommand.Execute(null);
        Assert.IsFalse(vm.IsEdited);
        vm.UndoEditCommand.Execute(null);
        Assert.IsTrue(vm.IsEdited);
    }

    [TestMethod]
    [CoversNode("images-edit-save")]
    [CoversNode("images-bake")]
    public async Task SaveWritesTheEditsIntoThePhoto_AndSpendsTheRecipe()
    {
        var vm = Editing();
        vm.Stage.RotateRightCommand.Execute(null);
        Assert.IsTrue(vm.Editor.SaveCommand.CanExecute(null));

        await vm.Editor.SaveCommand.ExecuteAsync(null);
        Settle(vm, () => !vm.IsEdited);

        using var saved = await new ImageEditingServices(VirtualFileSystem.Instance).DecodeAsync(_photo, null);
        Assert.AreEqual(SKEncodedOrigin.TopLeft, saved.Origin);
        Assert.AreEqual(new SKSizeI(64, 32), saved.StoredFullSize, "upright, then turned a quarter: 64 wide");
        Assert.IsFalse(File.Exists(ImageRecipeStore.SidecarPath(_photo)), "the edits are in the file now");
        Assert.IsFalse(vm.IsEdited, "and the photo is shown as it now is, with nothing to undo into");
        Assert.IsFalse(vm.UndoEditCommand.CanExecute(null));
    }

    [TestMethod]
    [CoversNode("images-edit-save-copy")]
    public async Task SaveAsCopy_WritesTheFormatItsNameAsks_AndLeavesTheOriginal()
    {
        var copy = Path.Combine(_dir, "copy.png");
        var vm = Editing(Shell(saveAs: copy));
        vm.Stage.RotateRightCommand.Execute(null);
        var original = File.ReadAllBytes(_photo);

        await vm.Editor.SaveCopyCommand.ExecuteAsync(null);

        Assert.AreEqual(ImageContainer.Png, ImageContainers.Sniff(File.ReadAllBytes(copy).AsSpan(0, 16)));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(_photo), "the original is untouched");
        Assert.IsTrue(vm.IsEdited, "and keeps its edits");
    }

    [TestMethod]
    [CoversNode("images-edit-save")]
    public void AnAnimatedOrUnwritableImage_OffersOnlyACopy_AndSaysWhy()
    {
        var ico = Path.Combine(_dir, "icon.ico");
        using (var bmp = Quadrants(16, 16)) File.WriteAllBytes(ico, IcoOf(EncodePng(bmp)));
        _photo = ico;

        var vm = Editing();
        Assert.IsFalse(vm.Editor.CanSaveInPlace);
        Assert.IsFalse(vm.Editor.SaveCommand.CanExecute(null));
        Assert.IsTrue(vm.Editor.SaveCopyCommand.CanExecute(null));
        Assert.IsNotNull(vm.Editor.SaveNote);
    }

    [TestMethod]
    [CoversNode("images-edit-save")]
    public void APhotoWhoseFileIsGone_SaysSo_AndIsOfferedOnlyAsACopy()
    {
        var vm = Editing();
        Assert.IsTrue(_ui.Invoke(() => vm.Editor.CanSaveInPlace));

        File.Delete(_photo);
        Settle(vm, () => _ui.Invoke(() => vm.Stage.ShowsSourceGoneNotice));

        Assert.IsTrue(_ui.Invoke(() => vm.Stage.ShowsSourceGoneNotice), "the editor says the file is gone");
        Assert.IsNull(_ui.Invoke(() => vm.Stage.SessionOnlyNotice), "and says it once");
        Assert.IsFalse(_ui.Invoke(() => vm.Editor.SaveCommand.CanExecute(null)), "Save has nowhere to write");
        Assert.IsTrue(_ui.Invoke(() => vm.Editor.SaveCopyCommand.CanExecute(null)), "a copy keeps the edits");
        Assert.AreEqual(Str.Get("Images.Edit.Save.NoteSourceGone"), _ui.Invoke(() => vm.Editor.SaveNote));
    }

    /// <summary>A one-image ICO wrapping <paramref name="png"/> — the format nothing here writes.</summary>
    private static byte[] IcoOf(byte[] png)
    {
        var ico = new byte[22 + png.Length];
        ico[2] = 1; ico[4] = 1;                                  // type icon, one image
        ico[6] = 16; ico[7] = 16; ico[10] = 1; ico[12] = 32;     // 16×16, one plane, 32 bpp
        BitConverter.GetBytes(png.Length).CopyTo(ico, 14);
        BitConverter.GetBytes(22).CopyTo(ico, 18);
        png.CopyTo(ico, 22);
        return ico;
    }

    [TestMethod]
    [CoversNode("images-edit-banner")]
    public void APhotoChangedSinceItsEdits_AsksBeforeApplyingThem()
    {
        File.WriteAllText(ImageRecipeStore.SidecarPath(_photo),
            """{ "version": 1, "source": { "length": 1, "lastWriteUtc": "2000-01-01T00:00:00Z", "contentHash": "00" }, "geometry": { "quarterTurns": 1 } }""");
        var vm = Editing();

        Assert.IsTrue(vm.Stage.HasChangedSourceNotice);
        vm.Stage.KeepChangedEditsCommand.Execute(null);
        Assert.IsFalse(vm.Stage.HasChangedSourceNotice);
        Assert.AreEqual(1, vm.CurrentRecipe.Geometry.QuarterTurns, "kept");
    }

    // ── Preview and the assistant ───────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-render-preview")]
    public void ThePreview_IsTheEditedPicture_SizedForTheScreen()
    {
        var vm = new ImageViewModel([_photo], Shell(), ImageViewMode.Carousel, new ImageEditingServices(VirtualFileSystem.Instance));
        vm.SetViewport(16, 16, 1);
        vm.Stage.RotateRightCommand.Execute(null);
        Settle(vm.Stage, () => vm.CurrentImage is not null);

        var (width, height) = _ui.Invoke(() => (vm.CurrentImage!.PixelSize.Width, vm.CurrentImage.PixelSize.Height));
        Assert.AreEqual(16, Math.Max(width, height), "fitted to the 16 px viewport");
        Assert.IsTrue(width > height, "and turned: the upright portrait is landscape now");
    }

    [TestMethod]
    [CoversNode("images-ai-act-capture-image")]
    public async Task CaptureImage_HandsTheAssistantTheEditedPicture()
    {
        var vm = Editing();
        vm.Stage.RotateRightCommand.Execute(null);
        var capture = vm.GetClientTools().Single(t => t.Name == "capture_image");

        var result = await capture.InvokeAsync(new JsonObject(), CancellationToken.None);

        Assert.IsTrue(result.Success);
        var png = result.Images!.Single().Bytes;
        using var decoded = SKBitmap.Decode(png);
        Assert.AreEqual(64, decoded.Width, "the picture as edited: upright, then turned");
        Assert.AreEqual(32, decoded.Height);
    }

    [TestMethod]
    [CoversNode("images-header")]
    public void AnEditedPhoto_IsMarkedSo_WhereItIsShownAlone()
    {
        var vm = new ImageViewModel([_photo], Shell(), ImageViewMode.Carousel, new ImageEditingServices(VirtualFileSystem.Instance, new ImageRecipeStore(TimeSpan.FromHours(1))));
        vm.SetViewport(64, 64, 1);
        Settle(vm.Stage);
        Assert.IsFalse(vm.ShowsEditedMark, "nothing edited yet");

        vm.Stage.RotateRightCommand.Execute(null);
        Settle(vm.Stage);
        Assert.IsTrue(vm.ShowsEditedMark, "edited, and shown on its own");

        vm.ViewMode = ImageViewMode.Album;
        Assert.IsFalse(vm.ShowsEditedMark, "a grid of pictures is about none of them");
    }

    // ── Opening, from the file browser ──────────────────────────────────────

    [TestMethod]
    [CoversNode("images-open-edit")]
    public async Task TheEditAction_OpensEachImageInArtist()
    {
        var shell = Shell();
        var other = Path.Combine(_dir, "other.png");
        File.Copy(_photo, other);
        Assert.IsTrue(await new EditImageAction(shell).PerformActionAsync([_photo, Path.Combine(_dir, "notes.txt"), other]));
        shell.Received(1).OpenTab("Artist", Arg.Is<Dictionary<string, string>>(p => p["path"] == _photo));
        shell.Received(1).OpenTab("Artist", Arg.Is<Dictionary<string, string>>(p => p["path"] == other));
        shell.Received(2).OpenTab(Arg.Any<string>(), Arg.Any<Dictionary<string, string>>());
    }

    [TestMethod]
    [CoversNode("images-revert-action")]
    public async Task TheRevertAction_ConfirmsThenRemovesTheEdits_AndAsksForTheCompanion()
    {
        new ImageRecipeStore().Save(_photo, new ImageRecipe { Geometry = new RecipeGeometry { QuarterTurns = 1 } });
        var shell = Shell();
        var action = new RevertImageEditsAction(shell);

        Assert.AreEqual(ImageRecipeStore.Extension, action.RequiredCompanionSuffix, "offered only on an edited image");
        Assert.IsTrue(((IFileAction)action).RequiresLocalFolder, "the sidecar is removed with Windows' own calls — not offered on a location");
        await action.PerformActionAsync(_photo);

        shell.Received().ShowConfirmation(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Action>(), Arg.Any<Action>());
        Assert.IsFalse(File.Exists(ImageRecipeStore.SidecarPath(_photo)));
        Assert.IsFalse(await action.PerformActionAsync(Path.Combine(_dir, "unedited.jpg")), "nothing to revert");
    }
}
