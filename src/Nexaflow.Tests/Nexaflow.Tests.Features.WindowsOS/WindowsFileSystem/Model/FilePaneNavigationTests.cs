using System.IO;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;
using Nexaflow.Tests.Features.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsFileSystem.Model;

/// <summary>
/// Moving a tab about, with no view over it: into a folder and back up, the trail its breadcrumb shows, a path that is no
/// folder leaving the tab where it was, and This PC with its places.
/// </summary>
[TestClass]
[CoversNode("winfs-breadcrumb")]
public class FilePaneNavigationTests
{
    private string _scratch = string.Empty;
    private string _child = string.Empty;

    [TestInitialize]
    public void CreateScratch()
    {
        _scratch = ModelHarness.Scratch();
        _child   = Path.Combine(_scratch, "child");
        Directory.CreateDirectory(_child);
        File.WriteAllText(Path.Combine(_scratch, "note.txt"), "n");
    }

    [TestCleanup]
    public void RemoveScratch() { try { Directory.Delete(_scratch, recursive: true); } catch { } }

    [TestMethod]
    public void BrowsingIn_ThenUp_ReturnsToTheFolder_AndEachArrivalIsAnnounced() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.AtAsync(_scratch);
        var arrivals = 0;
        model.Navigation.Arrived += () => arrivals++;

        await model.Navigation.BrowseToAsync(_child);
        Assert.AreEqual(_child, model.Location.CurrentPath);

        model.Navigation.NavigateUp();
        await model.Navigation.Browsing;
        Assert.AreEqual(_scratch, model.Location.CurrentPath);
        Assert.AreEqual(2, arrivals);
    });

    [TestMethod]
    public void TheTrail_RunsFromTheTreesRoot_ToTheOpenFolder() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.AtAsync(_scratch);
        IReadOnlyList<FilePaneCrumb>? trail = null;
        model.Navigation.NavigationChanged += crumbs => trail = crumbs;

        await model.Navigation.BrowseToAsync(_child);

        Assert.IsNotNull(trail);
        Assert.AreEqual(new FilePaneCrumb(Path.GetFileName(_scratch), _scratch), trail[0]);
        Assert.AreEqual(new FilePaneCrumb("child", _child), trail[^1]);
    });

    [TestMethod]
    public void BesideAFolder_AreTheFoldersOfTheOneAboveIt_ItselfAmongThem() => AsyncPump.Run(async () =>
    {
        var beside = Directory.CreateDirectory(Path.Combine(_scratch, "beside")).FullName;
        var model = await ModelHarness.AtAsync(_child);

        var places = await model.Navigation.PlacesBesideAsync(_child, CancellationToken.None);

        CollectionAssert.AreEquivalent(new[] { _child, beside }, places.Select(place => place.Path).ToArray(), "folders only: note.txt is beside it too");
    });

    [TestMethod]
    public void BesideADrive_AreThisPcsPlaces_InAPaneThatHasNeverBeenThere() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.AtAsync(_scratch);
        var drive = Path.GetPathRoot(_scratch)!;

        var places = await model.Navigation.PlacesBesideAsync(drive, CancellationToken.None);

        Assert.IsTrue(places.All(place => place.Place is not null));
        Assert.IsTrue(places.Any(place => string.Equals(place.Path, drive, StringComparison.OrdinalIgnoreCase)), "the drive itself is among them");
    });

    [TestMethod]
    public void APathThatIsNoFolder_LeavesTheTabWhereItWas() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.AtAsync(_scratch);

        await model.Navigation.BrowseToAsync(Path.Combine(_scratch, "note.txt"));
        await model.Navigation.BrowseToAsync(Path.Combine(_scratch, "missing"));

        Assert.AreEqual(_scratch, model.Location.CurrentPath);
    });

    [TestMethod]
    public void ThisPc_ListsItsPlaces_UnderOneCrumb_WithThisPcAtTheTreesRoot() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.ThisPcAsync();

        Assert.IsTrue(model.Location.IsHome);
        Assert.AreEqual(string.Empty, model.Location.CurrentPath);
        Assert.AreEqual(FilePaneNodeKind.Home, model.Navigation.TreeRoots.Single().Kind);
        Assert.IsTrue(model.Listing.Entries.Count > 0, "this machine has at least one drive");
        Assert.IsTrue(model.Listing.Entries.All(e => e.Place is not null && e.IsFolder));
        Assert.AreEqual(model.Listing.Entries.Count, model.Listing.FolderCount);
    });

    [TestMethod]
    public void GoingToThisPc_LeavesTheFolder_AndWhatDescribedIt() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.AtAsync(_scratch);
        model.Listing.ListingFailure = "stale";

        await model.Navigation.GoHomeAsync();
        await model.Listing.EntriesLoaded;

        Assert.IsTrue(model.Location.IsHome);
        Assert.IsFalse(model.Location.InContainer);
        Assert.IsNull(model.Listing.ListingFailure);
        Assert.IsTrue(model.Listing.Entries.All(e => e.Place is not null));
    });
}
