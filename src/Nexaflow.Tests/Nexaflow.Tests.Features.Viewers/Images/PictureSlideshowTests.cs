using System.IO;
using System.Text;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Model;
using Nexaflow.Features.Images.Services;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using SkiaSharp;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// The set as a film: each picture's slow move between its widest framing and a closer one on its thirds, the order by date with the
/// rejected and burst repeats left out, the film made into an MP4 with its song, and played in the viewer a move at a time.
/// </summary>
[TestClass]
[CoversNode("images-film")]
public class PictureSlideshowTests
{
    private const double Tol = 1e-9;

    [TestMethod]
    [DataRow(4000, 3000)]
    [DataRow(3000, 4000)]
    [DataRow(6000, 2000)]
    public void AMove_FramesTheFramesShape_InsideThePicture_AndAlternatesInAndOut(int width, int height)
    {
        const double frame = 16.0 / 9;
        for (int seed = 0; seed < 6; seed++)
        {
            var move = KenBurns.For(width, height, frame, seed);
            foreach (var part in new[] { move.From, move.To, move.At(0.37) })
            {
                Assert.IsTrue(part.X >= -Tol && part.Y >= -Tol && part.X + part.Width <= 1 + Tol && part.Y + part.Height <= 1 + Tol, "inside the picture");
                Assert.AreEqual(frame, part.Width * width / (part.Height * height), 1e-6, "at the frame's shape");
            }
            bool movesIn = move.To.Width < move.From.Width;
            Assert.AreEqual(seed % 2 == 0, movesIn, "in, then back, then in");
            Assert.AreEqual(KenBurns.Closer, Math.Max(move.From.Width, move.To.Width) / Math.Min(move.From.Width, move.To.Width), 1e-9);
            Assert.AreEqual(move.From, move.At(0));
            Assert.AreEqual(move.To, move.At(1));
            Assert.AreEqual(Math.Sqrt(move.From.Width * move.To.Width), move.At(0.5).Width, 1e-9, "the size changes at an even rate, as a camera moving in");
        }
    }

    [TestMethod]
    public void TheOrder_IsByDate_LeavingOutTheRejected_AndAllButTheSharpestOfABurst()
    {
        var day = new DateTime(2025, 6, 1, 12, 0, 0);
        ShotFacts[] facts =
        [
            new(day.AddHours(3), null, null),     // 0
            new(day.AddHours(1), null, null),     // 1: rejected
            new(day.AddHours(2), null, null),     // 2: a burst's sharpest
            new(day.AddHours(2), null, null),     // 3: the same burst
            new(null, null, null),                // 4: undated
            new(day, null, null),                 // 5
        ];
        PictureRating[] ratings = [PictureRating.None, PictureRating.Rejected, PictureRating.None, PictureRating.None, PictureRating.None, PictureRating.FromStars(4)];
        Burst[] bursts = [new([2, 3], Sharpest: 2)];

        CollectionAssert.AreEqual(new[] { 5, 2, 0, 4 }, SlideshowOrder.Of(facts, ratings, bursts).ToArray());
    }

    [TestMethod]
    public async Task TheFilm_IsAnMp4OfItsFrames_WithItsSongWhereOneIsGiven()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-film-").FullName;
        try
        {
            var film = new SlideshowFilm(320, 180, 10, 1, 0.4);
            var pictures = new[] { new SKColor(200, 40, 40), new SKColor(40, 200, 40), new SKColor(40, 40, 200) }
                .Select(colour => (Func<CancellationToken, Task<SKImage>>)(_ => Task.FromResult(Flat(640, 480, colour)))).ToList();
            var song = Path.Combine(dir, "tone.wav");
            WriteTone(song, seconds: 1);

            using var withSong = new MemoryStream();
            var reported = new List<double>();
            await SlideshowVideo.WriteAsync(ViewersSuiteSetup.Slideshow, pictures, film, song, withSong, new Collecting(reported), CancellationToken.None);
            var clip = Mp4Reader.Read(withSong.ToArray());
            Assert.AreEqual(2, clip.Tracks, "its frames and its song");
            Assert.AreEqual((int)Math.Ceiling(film.SecondsFor(3) * film.FramesPerSecond), clip.Frames, "three pictures, each dissolving into the next");
            Assert.AreEqual(1.0, reported[^1], 1e-9, "its progress told to the end");

            using var silent = new MemoryStream();
            await SlideshowVideo.WriteAsync(ViewersSuiteSetup.Slideshow, pictures, film, music: null, silent, null, CancellationToken.None);
            Assert.AreEqual(1, Mp4Reader.Read(silent.ToArray()).Tracks, "no song, no sound");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [TestMethod]
    public async Task PlayedInTheViewer_ThePicturesComeByDate_EachWithItsMove_AtTheirOwnSize_AndStoppingFitsThemAgain()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-film-").FullName;
        try
        {
            var editing = new ImageEditingServices(VirtualFileSystem.Instance);
            var day = new DateTime(2025, 6, 1, 12, 0, 0);
            string[] paths =
            [
                PictureTimelineTests.Picture(editing, dir, "a.jpg", SKEncodedImageFormat.Jpeg, ImageContainer.Jpeg, ExifShots.Block(day.AddDays(2))),
                PictureTimelineTests.Picture(editing, dir, "b.jpg", SKEncodedImageFormat.Jpeg, ImageContainer.Jpeg, ExifShots.Block(day)),
                PictureTimelineTests.Picture(editing, dir, "c.jpg", SKEncodedImageFormat.Jpeg, ImageContainer.Jpeg, ExifShots.Block(day.AddDays(1))),
            ];
            var shell = Substitute.For<IShellServices>();
            shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
            Action? tick = null;
            shell.CreateUiTimer(Arg.Any<TimeSpan>(), Arg.Do<Action>(a => tick = a), Arg.Any<UiTimerPriority>()).Returns(_ => Substitute.For<IUiTimer>());
            await using var vm = new ImageViewModel(paths, shell, ImageViewMode.Album, editing);
            Assert.IsTrue(vm.FitToWindow);

            vm.Slideshow.IsPlaying = true;
            Assert.IsTrue(Within(() => !vm.Slideshow.IsPreparing && vm.Moving is not null), "the film's order worked out");

            Assert.IsTrue(vm.IsCarousel, "the film takes the carousel");
            Assert.IsFalse(vm.FitToWindow, "the picture at its own size, so its slow zoom never blurs it");
            Assert.AreEqual(1, vm.CurrentIndex, "the oldest first");
            Assert.AreEqual(new KenBurnsShot(1, 0, PictureSlideshow.Each), vm.Moving);

            tick!();
            Assert.AreEqual(2, vm.CurrentIndex, "then the next by date");
            Assert.AreEqual(1, vm.Moving!.Seed, "with the other move");

            vm.Slideshow.IsPlaying = false;
            Assert.IsNull(vm.Moving, "stopped, it holds still");
            Assert.IsTrue(vm.FitToWindow, "and is fitted as it was");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    private static SKImage Flat(int width, int height, SKColor colour)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(colour);
        return SKImage.FromBitmap(bitmap);
    }

    /// <summary>A 440 Hz tone as a 48 kHz, 16-bit stereo WAV.</summary>
    private static void WriteTone(string path, double seconds)
    {
        const int rate = 48_000, channels = 2;
        int frames = (int)(rate * seconds);
        using var file = new BinaryWriter(File.Create(path));
        file.Write(Encoding.ASCII.GetBytes("RIFF"));
        file.Write(36 + frames * channels * 2);
        file.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        file.Write(16);
        file.Write((short)1);
        file.Write((short)channels);
        file.Write(rate);
        file.Write(rate * channels * 2);
        file.Write((short)(channels * 2));
        file.Write((short)16);
        file.Write(Encoding.ASCII.GetBytes("data"));
        file.Write(frames * channels * 2);
        for (int i = 0; i < frames; i++)
        {
            short value = (short)(12000 * Math.Sin(2 * Math.PI * 440 * i / rate));
            file.Write(value);
            file.Write(value);
        }
    }

    private sealed class Collecting(List<double> into) : IProgress<double>
    {
        public void Report(double value) => into.Add(value);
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
