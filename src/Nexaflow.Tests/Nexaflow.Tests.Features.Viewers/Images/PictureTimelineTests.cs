using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Editing.Metadata;
using Nexaflow.Features.Images.Model;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Media.Pictures.Metadata;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using SkiaSharp;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// The timeline: when and where each picture was taken, found by seeking to its EXIF block, and the set laid out a day at a time —
/// the newest day first, each day in the order its pictures were taken, a picture its camera did not date going by its file's date.
/// </summary>
[TestClass]
[CoversNode("images-timeline")]
public class PictureTimelineTests
{
    private static readonly DateTime June14 = new(2025, 6, 14, 9, 30, 0);

    [TestMethod]
    [DataRow(SKEncodedImageFormat.Jpeg, ImageContainer.Jpeg)]
    [DataRow(SKEncodedImageFormat.Png, ImageContainer.Png)]
    [DataRow(SKEncodedImageFormat.Webp, ImageContainer.Webp)]
    public async Task WhenAndWhere_AreFoundBySeekingToTheExif(SKEncodedImageFormat format, ImageContainer container)
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-facts-").FullName;
        try
        {
            var editing = new ImageEditingServices(VirtualFileSystem.Instance);
            var path = Picture(editing, dir, "shot." + container.ToString().ToLowerInvariant(), format, container,
                               ExifShots.Block(June14, latitude: -33.8586, longitude: 151.2083));

            var facts = await new ShotFactsCache(VirtualFileSystem.Instance).ReadAsync(path, CancellationToken.None);

            Assert.AreEqual(June14, facts.Taken);
            Assert.AreEqual(-33.8586, facts.Where!.Latitude, 1e-4, "south is negative");
            Assert.AreEqual(151.2083, facts.Where.Longitude, 1e-4);
            Assert.IsNotNull(facts.Modified);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [TestMethod]
    public async Task APictureItsCameraDidNotDate_GoesByItsFilesDate()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-facts-").FullName;
        try
        {
            var path = Picture(new ImageEditingServices(VirtualFileSystem.Instance), dir, "plain.png", SKEncodedImageFormat.Png, ImageContainer.Png, exif: null);
            var written = new DateTime(2024, 1, 2, 3, 4, 5);
            File.SetLastWriteTime(path, written);

            var facts = await new ShotFactsCache(VirtualFileSystem.Instance).ReadAsync(path, CancellationToken.None);

            Assert.IsNull(facts.Taken);
            Assert.IsNull(facts.Where);
            Assert.AreEqual(written, facts.When, "by its file's date");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [TestMethod]
    public void Days_AreTheNewestFirst_EachInTheOrderItsPicturesWereTaken_TheUndatedLast()
    {
        var items = Enumerable.Range(0, 5).Select(i => new ImageThumbItem { FilePath = $"p{i}.jpg", FileName = $"p{i}.jpg" }).ToList();
        ShotFacts[] facts =
        [
            new(June14.AddHours(5), null, null),
            new(null, null, null),
            new(June14, null, null),
            new(June14.AddDays(-30), null, null),
            new(null, null, June14.AddDays(1)),     // undated by its camera, so by its file
        ];

        var days = PictureTimeline.Group(items, facts);

        CollectionAssert.AreEqual(new DateOnly?[] { new(2025, 6, 15), new(2025, 6, 14), new(2025, 5, 15), null }, days.Select(d => d.Day).ToArray());
        CollectionAssert.AreEqual(new[] { "p2.jpg", "p0.jpg" }, days[1].Items.Select(i => i.FileName).ToArray(), "the morning's before the afternoon's");
        CollectionAssert.AreEqual(new[] { "p1.jpg" }, days[3].Items.Select(i => i.FileName).ToArray(), "nothing dates it");
    }

    [TestMethod]
    public async Task TheTimeline_ShowsTheSet_ADayAtATime_WithItsMonths()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-timeline-").FullName;
        try
        {
            var editing = new ImageEditingServices(VirtualFileSystem.Instance);
            string[] paths =
            [
                Picture(editing, dir, "a.jpg", SKEncodedImageFormat.Jpeg, ImageContainer.Jpeg, ExifShots.Block(June14)),
                Picture(editing, dir, "b.jpg", SKEncodedImageFormat.Jpeg, ImageContainer.Jpeg, ExifShots.Block(June14.AddHours(2))),
                Picture(editing, dir, "c.jpg", SKEncodedImageFormat.Jpeg, ImageContainer.Jpeg, ExifShots.Block(June14.AddDays(-40))),
                Picture(editing, dir, "d.png", SKEncodedImageFormat.Png, ImageContainer.Png, exif: null),
            ];
            File.SetLastWriteTime(paths[3], new DateTime(2020, 3, 1));
            var shell = Substitute.For<IShellServices>();
            shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
            await using var vm = new ImageViewModel(paths, shell, ImageViewMode.Album, editing);

            vm.ViewMode = ImageViewMode.Timeline;
            Assert.IsTrue(Within(() => !vm.Timeline.IsReading && vm.Timeline.Days.Count == 3), "every picture's time read");

            CollectionAssert.AreEqual(new[] { "a.jpg", "b.jpg" }, vm.Timeline.Days[0].Items.Select(i => i.FileName).ToArray(), "the newest day first");
            Assert.AreEqual("2 pictures", vm.Timeline.Days[0].Count);
            Assert.AreEqual("d.png", vm.Timeline.Days[2].Items.Single().FileName, "by its file's date, the oldest");
            Assert.AreEqual(3, vm.Timeline.Months.Count, "June, May and March");
            Assert.AreSame(vm.Timeline.Days[0], vm.Timeline.Months[0].First, "a month jumps to its first day");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    /// <summary>A small picture saved in <paramref name="format"/>, carrying <paramref name="exif"/> where given.</summary>
    internal static string Picture(ImageEditingServices editing, string dir, string name, SKEncodedImageFormat format, ImageContainer container, byte[]? exif)
    {
        using var bitmap = new SKBitmap(64, 48);
        bitmap.Erase(new SKColor(120, 160, 200));
        using var data = bitmap.Encode(format, 90);
        var file = data.ToArray();
        if (exif is not null) file = editing.Metadata.Write(file, container, new MetadataBlocks { Exif = exif });
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, file);
        return path;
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
