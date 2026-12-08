using System.IO;
using System.Text;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Editing.Metadata;
using Nexaflow.Features.Images.Model;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using SkiaSharp;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// Bursts: neighbouring shots taken within two seconds of each other, of one size and alike to look at, marked on their cards with
/// the sharpest of each named — and every other shot of a burst rejected on the reader's word, sparing what is already rated.
/// </summary>
[TestClass]
[CoversNode("images-bursts")]
public class BurstTests
{
    private static readonly DateTime Noon = new(2026, 6, 1, 12, 0, 0);

    // ── Finding them ────────────────────────────────────────────────────────

    [TestMethod]
    public void OnlyShotsWithANeighbourTakenCloseEnough_AreLookedAt()
    {
        DateTime?[] taken = [Noon, Noon.AddSeconds(1), Noon.AddSeconds(10), null, Noon.AddSeconds(11), Noon.AddSeconds(30), Noon.AddSeconds(28)];

        CollectionAssert.AreEqual(new[] { true, true, false, false, false, true, true }, BurstFinder.Neighboured(taken),
            "a shot ten seconds on stands alone, one with no time is never in a burst, and a camera's clock may step back");
    }

    [TestMethod]
    public void ARun_IsBrokenByAGap_ADifferentSize_OrADifferentScene_AndNamesItsSharpest()
    {
        ShotLook Shot(int seconds, double sharpness, ulong look = 0, int width = 600) => new(Noon.AddSeconds(seconds), width, 400, look, sharpness);
        ShotLook?[] shots =
        [
            Shot(0, 10), Shot(1, 30), Shot(2, 20),          // a burst, the second sharpest
            Shot(3, 50, look: ulong.MaxValue),              // another scene
            Shot(4, 40, look: ulong.MaxValue - 1),          // alike to it, one bit apart: a burst of two
            Shot(5, 60, width: 400),                        // another size
            Shot(9, 70), Shot(10, 60),                      // three seconds on, then a pair
            null,                                           // unreadable, breaking the run
            Shot(11, 80),
        ];

        var bursts = BurstFinder.Find(shots);

        Assert.AreEqual(3, bursts.Count);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, bursts[0].Shots.ToArray());
        Assert.AreEqual(1, bursts[0].Sharpest);
        CollectionAssert.AreEqual(new[] { 3, 4 }, bursts[1].Shots.ToArray());
        Assert.AreEqual(3, bursts[1].Sharpest);
        CollectionAssert.AreEqual(new[] { 6, 7 }, bursts[2].Shots.ToArray());
        Assert.AreEqual(6, bursts[2].Sharpest);
    }

    [TestMethod]
    public void Sharpness_IsNoneForAFlatPicture_AndFallsAsItBlurs()
    {
        var flat = Enumerable.Repeat((byte)128, 64 * 64).ToArray();
        Assert.AreEqual(0, ShotLook.LaplacianVariance(flat, 64, 64), 1e-9);

        Assert.IsTrue(ShotLook.LaplacianVariance(Grey(Scene(blur: 0)), 320, 240) > 2 * ShotLook.LaplacianVariance(Grey(Scene(blur: 2.5f)), 320, 240),
            "the picture in focus scores well above the one blurred");
    }

    [TestMethod]
    public void TheLook_HoldsThroughBlurAndExposure_AndTellsAnotherSceneApart()
    {
        var look = ShotLook.DifferenceHash(Grey(Scene(blur: 0)), 320, 240);
        var blurred = ShotLook.DifferenceHash(Grey(Scene(blur: 3)), 320, 240);
        var brighter = ShotLook.DifferenceHash(Grey(Scene(blur: 0, brighten: 40)), 320, 240);
        var other = ShotLook.DifferenceHash(Grey(Scene(blur: 0, mirrored: true)), 320, 240);

        Assert.IsTrue(Alike(look, blurred), "blur leaves the scene alike");
        Assert.IsTrue(Alike(look, brighter), "so does a brighter exposure");
        Assert.IsFalse(Alike(look, other), "the scene the other way round is another");

        static bool Alike(ulong a, ulong b) => new ShotLook(Noon, 1, 1, a, 0).LooksLike(new ShotLook(Noon, 1, 1, b, 0));
    }

    // ── In the viewer ───────────────────────────────────────────────────────

    [TestMethod]
    public void Bursts_AreMarkedOnTheirCards_AndKeepingTheSharpest_RejectsTheRest_SparingWhatIsRated()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-bursts-").FullName;
        try
        {
            var editing = new ImageEditingServices(VirtualFileSystem.Instance);
            string[] paths =
            [
                Shot(editing, dir, "a.jpg", Noon, blur: 1.5f),
                Shot(editing, dir, "b.jpg", Noon.AddSeconds(1), blur: 0),
                Shot(editing, dir, "c.jpg", Noon.AddSeconds(2), blur: 3),
                Shot(editing, dir, "d.jpg", Noon.AddSeconds(3), blur: 0, mirrored: true),
                Shot(editing, dir, "e.jpg", Noon.AddSeconds(4), blur: 2, mirrored: true),
                Shot(editing, dir, "f.jpg", null, blur: 0),
            ];
            var shell = Substitute.For<IShellServices>();
            shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
            shell.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
            using var vm = new ImageViewModel(paths, shell, ImageViewMode.Album, editing);
            vm.RateCommand.Execute(3);   // the first picture, rated before its burst is found

            vm.ShowsBursts = true;
            Assert.IsTrue(Within(() => !vm.IsFindingBursts), "the set read for bursts");

            CollectionAssert.AreEqual(new[] { "1 / 3", "2 / 3", "3 / 3", "1 / 2", "2 / 2", null }, vm.Thumbnails.Select(t => t.BurstMark).ToArray(),
                "a scene shot three times, another twice, and a picture that does not say when it was taken");
            CollectionAssert.AreEqual(new[] { false, true, false, true, false, false }, vm.Thumbnails.Select(t => t.IsSharpest).ToArray(), "the shots in focus");
            Assert.AreEqual("2 bursts", vm.BurstsNote);

            vm.KeepSharpestCommand.Execute(null);

            Assert.AreEqual(PictureRating.FromStars(3), vm.Thumbnails[0].Rating, "a shot already rated keeps its rating");
            CollectionAssert.AreEqual(new[] { false, false, true, false, true, false }, vm.Thumbnails.Select(t => t.IsRejected).ToArray(), "the rest rejected");
            Assert.IsTrue(Within(() => editing.Ratings.Read(paths[2]) == PictureRating.Rejected && editing.Ratings.Read(paths[4]) == PictureRating.Rejected),
                "and written into their files");

            vm.ShowsBursts = false;
            Assert.IsTrue(vm.Thumbnails.All(t => t.BurstMark is null && !t.IsSharpest), "the marks gone with the toggle");
            Assert.IsFalse(vm.KeepSharpestCommand.CanExecute(null));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ── Building blocks ─────────────────────────────────────────────────────

    /// <summary>A scene with edges to judge focus by: a gradient across, and shapes over it; blurred, brightened or mirrored as asked.</summary>
    private static SKBitmap Scene(float blur, int brighten = 0, bool mirrored = false)
    {
        var bitmap = new SKBitmap(320, 240);
        using var canvas = new SKCanvas(bitmap);
        if (mirrored)
        {
            canvas.Translate(320, 0);
            canvas.Scale(-1, 1);
        }
        using var paint = new SKPaint { IsAntialias = true };
        if (blur > 0) paint.ImageFilter = SKImageFilter.CreateBlur(blur, blur);
        paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(320, 0),
            [new SKColor((byte)(20 + brighten), (byte)(30 + brighten), (byte)(40 + brighten)), new SKColor(200, 210, 220)], SKShaderTileMode.Clamp);
        canvas.DrawRect(0, 0, 320, 240, paint);
        paint.Shader = null;
        for (int i = 0; i < 6; i++)
        {
            paint.Color = (i % 2 == 0) ? new SKColor(250, 250, 250) : new SKColor(10, 10, 10);
            canvas.DrawRect(20 + i * 45, 40 + (i % 3) * 50, 30, 30, paint);
            canvas.DrawCircle(40 + i * 45, 190, 12, paint);
        }
        return bitmap;
    }

    private static byte[] Grey(SKBitmap colour)
    {
        using var image = SKImage.FromBitmap(colour);
        using var grey = new SKBitmap(new SKImageInfo(colour.Width, colour.Height, SKColorType.Gray8, SKAlphaType.Opaque));
        Assert.IsTrue(image.ReadPixels(grey.Info, grey.GetPixels(), grey.RowBytes, 0, 0));
        colour.Dispose();
        return grey.GetPixelSpan().ToArray();
    }

    /// <summary>The scene saved as a JPEG whose camera says it was taken at <paramref name="taken"/>, where given.</summary>
    private static string Shot(ImageEditingServices editing, string dir, string name, DateTime? taken, float blur, bool mirrored = false)
    {
        using var scene = Scene(blur, mirrored: mirrored);
        using var data = scene.Encode(SKEncodedImageFormat.Jpeg, 95);
        var file = data.ToArray();
        if (taken is { } when)
            file = editing.Metadata.Write(file, ImageContainer.Jpeg, new MetadataBlocks { Exif = TakenAt(when) });
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, file);
        return path;
    }

    /// <summary>A little-endian EXIF block saying only when the shot was taken: the first directory pointing to the EXIF one, holding DateTimeOriginal.</summary>
    private static byte[] TakenAt(DateTime when)
    {
        var block = new byte[64];
        "II"u8.CopyTo(block);
        BitConverter.TryWriteBytes(block.AsSpan(2), (ushort)42);
        BitConverter.TryWriteBytes(block.AsSpan(4), 8u);
        Entry(8, 0x8769, 4, 1, 26);          // the first directory: where the EXIF one is
        Entry(26, 0x9003, 2, 20, 44);        // the EXIF directory: DateTimeOriginal, out of line
        Encoding.ASCII.GetBytes(when.ToString("yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)).CopyTo(block, 44);
        return block;

        void Entry(int at, ushort tag, ushort type, uint count, uint value)
        {
            BitConverter.TryWriteBytes(block.AsSpan(at), (ushort)1);
            BitConverter.TryWriteBytes(block.AsSpan(at + 2), tag);
            BitConverter.TryWriteBytes(block.AsSpan(at + 4), type);
            BitConverter.TryWriteBytes(block.AsSpan(at + 6), count);
            BitConverter.TryWriteBytes(block.AsSpan(at + 10), value);
            // the next directory's offset, at + 14, stays zero
        }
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
