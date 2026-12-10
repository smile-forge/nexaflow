using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Map;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using SkiaSharp;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// The map: the world's land from the basemap carried in the feature, the pictures placed by the positions their cameras wrote, pins
/// gathered as the map is zoomed out, and a pin pressed listing its pictures.
/// </summary>
[TestClass]
[CoversNode("images-map")]
public class PictureMapTests
{
    [TestMethod]
    [DataRow(2.35, 48.85, true, "Paris")]
    [DataRow(31.24, 30.04, true, "Cairo")]
    [DataRow(151.21, -33.87, true, "Sydney")]
    [DataRow(28.25, -29.6, true, "Lesotho, inside South Africa's hole")]
    [DataRow(-30, 30, false, "the middle of the Atlantic")]
    [DataRow(-150, 0, false, "the middle of the Pacific")]
    public void TheBasemap_HoldsTheLand_AndNotTheSea(double longitude, double latitude, bool land, string where)
    {
        bool inside = WorldOutline.Polygons.Any(p => Inside(p, longitude, latitude));
        Assert.AreEqual(land, inside, where);
        Assert.IsTrue(WorldOutline.Polygons.Count > 1000, "every country's polygons");
    }

    [TestMethod]
    public void Mercator_PutsTheWorldInASquare_NorthUp_AndComesBack()
    {
        var (x, y) = Mercator.Project(0, 0);
        Assert.AreEqual(0.5, x, 1e-12);
        Assert.AreEqual(0.5, y, 1e-12);
        Assert.IsTrue(Mercator.Project(0, 60).Y < Mercator.Project(0, 30).Y, "north is up");

        var (lon, lat) = Mercator.Unproject(Mercator.Project(151.21, -33.87).X, Mercator.Project(151.21, -33.87).Y);
        Assert.AreEqual(151.21, lon, 1e-9);
        Assert.AreEqual(-33.87, lat, 1e-9);
    }

    [TestMethod]
    public void Pins_GatherFromAfar_AndComeApartAsTheMapIsZoomedIn()
    {
        (double X, double Y)[] places = [(100, 100), (101, 100), (300, 300)];

        var far = PlaceClusters.Of(places, scale: 0.1, cell: 44);
        Assert.AreEqual(1, far.Count, "a world away, all one pin");
        Assert.AreEqual(3, far[0].Members.Count);

        var near = PlaceClusters.Of(places, scale: 1, cell: 44);
        Assert.AreEqual(2, near.Count, "closer, the far one apart");

        var close = PlaceClusters.Of(places, scale: 100, cell: 44);
        Assert.AreEqual(3, close.Count, "close in, every one its own");
    }

    [TestMethod]
    public async Task TheMap_PlacesThePicturesThatSayWhere_AndAPinListsItsPictures()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-map-").FullName;
        try
        {
            var editing = new ImageEditingServices(VirtualFileSystem.Instance);
            string[] paths =
            [
                PictureTimelineTests.Picture(editing, dir, "sydney.jpg", SKEncodedImageFormat.Jpeg, ImageContainer.Jpeg,
                                             ExifShots.Block(latitude: -33.87, longitude: 151.21)),
                PictureTimelineTests.Picture(editing, dir, "paris.jpg", SKEncodedImageFormat.Jpeg, ImageContainer.Jpeg,
                                             ExifShots.Block(latitude: 48.85, longitude: 2.35)),
                PictureTimelineTests.Picture(editing, dir, "nowhere.jpg", SKEncodedImageFormat.Jpeg, ImageContainer.Jpeg, exif: null),
            ];
            var shell = Substitute.For<IShellServices>();
            shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
            await using var vm = new ImageViewModel(paths, shell, ImageViewMode.Album, editing);

            vm.ViewMode = ImageViewMode.Map;
            Assert.IsTrue(Within(() => !vm.Map.IsReading && vm.Map.Places.Count == 2), "the two that say where");

            Assert.AreEqual("2 of 3 pictures say where they were taken", vm.Map.Note);
            var sydney = vm.Map.Places.Single(p => p.Item.FileName == "sydney.jpg");
            Assert.IsTrue(sydney.X > 0.9 && sydney.Y > 0.5, "far east and south of the middle");
            Assert.IsFalse(vm.Map.HasChosen);

            vm.Map.Choose([sydney.Item]);
            Assert.IsTrue(vm.Map.HasChosen);
            Assert.AreEqual("1 picture here", vm.Map.ChosenTitle);
            vm.Map.CloseChosenCommand.Execute(null);
            Assert.IsFalse(vm.Map.HasChosen, "the list put away");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    /// <summary>Whether a point lies in a polygon — inside its outer ring and outside its holes — by counting the rings' edges a ray from it crosses.</summary>
    private static bool Inside(WorldPolygon polygon, double x, double y)
    {
        int crossings = 0;
        foreach (var ring in polygon.Rings)
        {
            int n = ring.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                double xi = ring[2 * i], yi = ring[2 * i + 1], xj = ring[2 * j], yj = ring[2 * j + 1];
                if (yi > y != yj > y && x < (xj - xi) * (y - yi) / (yj - yi) + xi) crossings++;
            }
        }
        return crossings % 2 == 1;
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
