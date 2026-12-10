using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.CuttingOut;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Features.Images.Editing.SceneDepth;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using SkiaSharp;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// The photo on show fixed with one key: its horizon levelled from the lines in it, its tone from its histogram, its background
/// removed round the subject its depth finds, and its size stepped up by AI or down — each one undoable edit.
/// </summary>
[TestClass]
[CoversNode("images-fixes")]
public class PictureFixesTests
{
    // ── Levelling ───────────────────────────────────────────────────────────

    [TestMethod]
    [DataRow(3.0)]
    [DataRow(-2.0)]
    [DataRow(6.5)]
    public void ATiltedHorizon_IsTurnedBackLevel(double tilt)
    {
        using var scene = Scene(tilt);
        using var image = SKImage.FromBitmap(scene);

        var turn = LevelFinder.Straightening(image);

        Assert.IsNotNull(turn, "the horizon and the posts are lines to go by");
        Assert.AreEqual(-tilt, turn!.Value, 0.2, "turned back by as much as it leans");
    }

    [TestMethod]
    public void ALevelPicture_OrOneWithNoLines_SaysNothing()
    {
        using var level = Scene(0);
        using var levelImage = SKImage.FromBitmap(level);
        Assert.IsNull(LevelFinder.Straightening(levelImage), "level already");

        using var flat = new SKBitmap(320, 240);
        flat.Erase(new SKColor(90, 120, 150));
        using var flatImage = SKImage.FromBitmap(flat);
        Assert.IsNull(LevelFinder.Straightening(flatImage), "no lines to go by");
    }

    // ── The main subject ────────────────────────────────────────────────────

    [TestMethod]
    public void TheSubject_IsTheNearThingInTheMiddle_NotTheFloorAlongTheBottom()
    {
        const int W = 200, H = 150;
        var nearness = new float[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                double dx = x - 100, dy = y - 70;
                nearness[y * W + x] = dx * dx + dy * dy < 30 * 30 ? 0.9f      // the subject, in the middle
                                    : y >= 135 ? 0.85f                          // the floor in front, along the bottom
                                    : 0.1f;                                     // the room behind
            }
        var plane = new SceneDepthPlane(nearness, W, H);

        var found = MainSubject.Find(plane, 2000, 1500);

        Assert.IsNotNull(found);
        Assert.AreEqual(700, found!.Box.Left, 50, "the disc's left, in the photo's pixels, let out a little");
        Assert.AreEqual(400, found.Box.Top, 50);
        Assert.AreEqual(1300, found.Box.Right, 50);
        Assert.AreEqual(1000, found.Box.Bottom, 50, "not reaching down to the floor");
        Assert.AreEqual(1000, found.Heart.X, 30, "picked at its heart");
        Assert.AreEqual(700, found.Heart.Y, 30);
        Assert.IsTrue(found.Heart.Include);
    }

    [TestMethod]
    public void AScene_AllAtOneDepth_HasNoSubject()
    {
        var plane = new SceneDepthPlane(Enumerable.Repeat(0.5f, 100 * 80).ToArray(), 100, 80);
        Assert.IsNull(MainSubject.Find(plane, 1000, 800));
    }

    [TestMethod]
    public void AMainSubjectCutOut_IsWrittenAsVersion7_FiledByBothModels_AndReadBackWhole()
    {
        var recipe = ImageRecipe.Identity with { CutOut = new RecipeCutOut { MainSubject = true } };
        Assert.AreEqual(7, recipe.WrittenVersion);
        Assert.AreEqual(3, (ImageRecipe.Identity with { CutOut = new RecipeCutOut { Phrase = "dog" } }).WrittenVersion, "a cut-out by phrase is as old as it was");

        var read = ImageRecipeJson.Deserialize(ImageRecipeJson.Serialize(recipe));
        Assert.AreEqual(RecipeReadStatus.Read, read.Status);
        Assert.AreEqual(recipe, read.Recipe);
        StringAssert.Contains(ImageRecipeJson.Serialize(ImageRecipe.Identity with { CutOut = new RecipeCutOut { Phrase = "dog" } }), "dog");
        Assert.IsFalse(ImageRecipeJson.Serialize(ImageRecipe.Identity with { CutOut = new RecipeCutOut { Phrase = "dog" } }).Contains("mainSubject"),
                       "nothing written of it where it is not asked");

        var selection = Substitute.For<IPictureSelection>();
        selection.ModelsVersion.Returns("sam");
        var depth = Substitute.For<ISceneDepth>();
        depth.ModelsVersion.Returns("depth");
        Assert.IsTrue(recipe.CutOut!.AsksPictureSelection);
        Assert.AreEqual("sam+depth", CutOutMasks.ModelsVersionFor(recipe.CutOut, selection, depth), "its mask is the subject both models found");
        Assert.AreEqual("subject", recipe.CutOut.Describe());
    }

    // ── In the viewer ───────────────────────────────────────────────────────

    [TestMethod]
    public async Task EachFix_IsOneUndoableEdit_AndAPressAgainTakesItsNextStep()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-fixes-").FullName;
        try
        {
            var path = Path.Combine(dir, "tilted.png");
            using (var scene = Scene(3, dark: true))
            using (var data = scene.Encode(SKEncodedImageFormat.Png, 100))
                File.WriteAllBytes(path, data.ToArray());

            var shell = Substitute.For<IShellServices>();
            shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
            var editing = new ImageEditingServices(VirtualFileSystem.Instance, Substitute.For<ISceneDepth>());
            await using var vm = new ImageViewModel([path], shell, ImageViewMode.Carousel, editing,
                                              pictures: Substitute.For<IPictureTools>(), selection: Substitute.For<IPictureSelection>());
            Assert.IsTrue(Within(() => vm.CurrentSession?.Proxy is not null), "the photo is decoded");
            var fixes = vm.Fixes;
            Assert.IsTrue(fixes.CanFix);
            ImageRecipe Recipe() => vm.CurrentSession!.Recipe;

            fixes.StraightenCommand.Execute(null);
            Assert.AreEqual(-3, Recipe().Geometry.StraightenDegrees, 0.25, "levelled from its own lines");

            fixes.AutoToneCommand.Execute(null);
            Assert.IsTrue(Recipe().Adjustments.Exposure > 0, "a dark photo is brightened");

            fixes.RemoveBackgroundCommand.Execute(null);
            Assert.AreEqual(new RecipeCutOut { MainSubject = true }, Recipe().CutOut, "the background removed round its main subject");
            Assert.AreEqual("Put the background back", fixes.BackgroundHeader);
            fixes.RemoveBackgroundCommand.Execute(null);
            Assert.IsNull(Recipe().CutOut, "and put back");

            Assert.AreEqual("AI upscale to 2×", fixes.UpscaleHeader);
            fixes.UpscaleCommand.Execute(null);
            Assert.AreEqual(2, Recipe().Restore!.Scale);
            fixes.UpscaleCommand.Execute(null);
            Assert.AreEqual(4, Recipe().Restore!.Scale);
            fixes.UpscaleCommand.Execute(null);
            Assert.IsNull(Recipe().Restore, "back to its own size");

            fixes.DownscaleCommand.Execute(null);
            Assert.AreEqual(50, Recipe().Resize!.Percent);
            Assert.AreEqual("Quarter size", fixes.DownscaleHeader);
            fixes.DownscaleCommand.Execute(null);
            Assert.AreEqual(25, Recipe().Resize!.Percent);
            fixes.DownscaleCommand.Execute(null);
            Assert.IsNull(Recipe().Resize);

            vm.UndoEditCommand.Execute(null);
            Assert.AreEqual(25, Recipe().Resize!.Percent, "each fix is one step undone");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [TestMethod]
    public async Task WithoutTheModels_NeitherTheBackgroundNorAnAiUpscale_IsOffered()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-fixes-").FullName;
        try
        {
            var path = Path.Combine(dir, "p.png");
            using (var scene = Scene(0))
            using (var data = scene.Encode(SKEncodedImageFormat.Png, 100))
                File.WriteAllBytes(path, data.ToArray());
            var shell = Substitute.For<IShellServices>();
            shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
            await using var vm = new ImageViewModel([path], shell, ImageViewMode.Carousel, new ImageEditingServices(VirtualFileSystem.Instance));
            Assert.IsTrue(Within(() => vm.CurrentSession?.Proxy is not null));

            Assert.IsTrue(vm.Fixes.AutoToneCommand.CanExecute(null), "tone, level and size need no models");
            Assert.IsFalse(vm.Fixes.RemoveBackgroundCommand.CanExecute(null), "finding the subject needs scene depth and picture selection");
            Assert.IsFalse(vm.Fixes.UpscaleCommand.CanExecute(null), "an AI upscale needs the picture tools");

            vm.Fixes.StraightenCommand.Execute(null);
            Assert.AreEqual(0, vm.CurrentSession!.Recipe.Geometry.StraightenDegrees, "a level picture is left as it is");
            shell.Received().ShowNotification(Arg.Is<string>(s => s.Contains("level")));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ── Building blocks ─────────────────────────────────────────────────────

    /// <summary>A landscape leaning by <paramref name="tilt"/> degrees clockwise: sky over ground, and posts standing on it.</summary>
    private static SKBitmap Scene(double tilt, bool dark = false)
    {
        var bitmap = new SKBitmap(640, 480);
        using var canvas = new SKCanvas(bitmap);
        canvas.RotateDegrees((float)tilt, 320, 240);
        byte lift = dark ? (byte)0 : (byte)90;
        using var paint = new SKPaint { IsAntialias = true };
        paint.Color = new SKColor((byte)(60 + lift), (byte)(70 + lift), (byte)(90 + lift));
        canvas.DrawRect(-400, -400, 1440, 640, paint);   // the sky, past every edge so no corner is left bare
        paint.Color = new SKColor((byte)(15 + lift / 3), (byte)(20 + lift / 3), (byte)(10 + lift / 3));
        canvas.DrawRect(-400, 240, 1440, 640, paint);    // the ground, from the horizon down
        paint.Color = new SKColor((byte)(5 + lift / 4), (byte)(5 + lift / 4), (byte)(5 + lift / 4));
        for (int x = 80; x < 640; x += 120) canvas.DrawRect(x, 120, 8, 120, paint);   // posts standing on it
        return bitmap;
    }

    private static bool Within(Func<bool> condition, int seconds = 20)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            if (condition()) return true;
            Thread.Sleep(20);
        }
        return condition();
    }
}
