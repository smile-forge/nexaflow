using System.IO;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Features.Compressed.Handlers;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.WindowsFileSystem.Model;

/// <summary>
/// What a selection's actions act on, with no strip over them: the selected paths, or the open folder when nothing is
/// selected — where "New" comes first — and nothing at all on This PC with nothing clicked.
/// </summary>
[TestClass]
[CoversNode("winfs-action-backing")]
[DoNotParallelize]   // what a file is offered is the process-wide FileMapManager.Instance's to say
public class SelectionActionsTests
{
    private string _scratch = string.Empty;
    private string _file = string.Empty;

    [ClassInitialize]
    public static void SeedTheFileMap(TestContext _)
    {
        // What a file is offered, and what a double-click on it does, is the file map's to say, so its bundled defaults are seeded.
        FileMapManager.Instance.Initialize(baseDir: Path.Combine(TestTemp.Root, "nexa-selection-filemap-" + Guid.NewGuid().ToString("N")));
    }

    [TestInitialize]
    public void CreateScratch()
    {
        _scratch = ModelHarness.Scratch();
        _file    = Path.Combine(_scratch, "a.txt");
        File.WriteAllText(_file, "a");
    }

    [TestCleanup]
    public void RemoveScratch() { try { Directory.Delete(_scratch, recursive: true); } catch { } }

    /// <summary>The model over the scratch folder, offered the file browser's own actions and the text viewer, and browsing into a zip.</summary>
    private Task<FileSystemModel> OfferedActionsAsync()
    {
        var vfs = new VirtualFileSystem();
        vfs.RegisterHandler(new ZipArchiveHandler());
        return ModelHarness.AtAsync(_scratch, ModelHarness.ShellOffering(typeof(CopyPaths), typeof(Nexaflow.Features.Text.FileActions.ShowTextAction)), vfs);
    }

    [TestMethod]
    public void WithNothingSelected_TheOpenFolderIsActedOn_AndNewComesFirst() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.AtAsync(_scratch);

        var offered = await model.Actions.ForStripAsync([]);

        CollectionAssert.AreEqual(new[] { _scratch }, offered.Targets.ToArray());
        Assert.IsTrue(offered.OffersNew);
    });

    [TestMethod]
    public void WithAFileSelected_ItIsActedOn_AndNewIsNotOffered() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.AtAsync(_scratch);
        var row   = model.Listing.Entries.Single(e => e.Name == "a.txt");

        var offered = await model.Actions.ForStripAsync([row]);

        CollectionAssert.AreEqual(new[] { _file }, offered.Targets.ToArray());
        Assert.IsFalse(offered.OffersNew);
    });

    [TestMethod]
    public void WithNothingSelected_CopyPathIsOffered_ForTheOpenFolder() => AsyncPump.Run(async () =>
    {
        var model = await OfferedActionsAsync();

        var offered = await model.Actions.ForStripAsync([]);

        Assert.IsTrue(offered.Actions.Any(a => a is FolderActionAdapter { Inner: CopyPaths }), "the open folder's path is a tile away");
    });

    [TestMethod]
    public void TheBuiltInActions_AreOfferedByName_WithOpenWithAfterThem() => AsyncPump.Run(async () =>
    {
        var model = await OfferedActionsAsync();
        var row   = model.Listing.Entries.Single(e => e.Name == "a.txt");

        var builtIn = (await model.Actions.ForStripAsync([row])).Actions.Where(a => a is not ShellVerbAction and not CustomAction).ToList();
        var named   = builtIn.Where(a => a is not OpenWithAction).Select(a => a.DisplayName).ToList();

        Assert.IsTrue(named.Count > 2, "a text file is offered several of the app's own actions: " + string.Join(", ", named));
        CollectionAssert.AreEqual(named.Order(StringComparer.CurrentCultureIgnoreCase).ToList(), named, "found where they are looked for, by name");
        Assert.IsInstanceOfType<OpenWithAction>(builtIn[^1], "Open With, the way to any other program, comes after them");
    });

    [TestMethod]
    public void TheTileADoubleClickRuns_IsTheDefault_AndNoOtherIs() => AsyncPump.Run(async () =>
    {
        var model = await OfferedActionsAsync();
        var row   = model.Listing.Entries.Single(e => e.Name == "a.txt");

        var offered = await model.Actions.ForStripAsync([row]);
        var chosen  = await new DefaultFileOpener(model.Registry).ChooseAsync(_file);

        Assert.IsInstanceOfType<DefaultOpening.ByAction>(chosen, "a text file opens in a viewer of the app's own");
        Assert.AreSame(((DefaultOpening.ByAction)chosen).Action, offered.Default,
                       "the strip marks what the double-click does, of " + string.Join(", ", offered.Actions.Select(a => a.DisplayName)));
        CollectionAssert.Contains(offered.Actions.ToList(), offered.Default);
    });

    [TestMethod]
    public void AnArchive_HasNoDefaultTile_SinceADoubleClickBrowsesIntoIt_AndNothingOrSeveralChosenHaveNone() => AsyncPump.Run(async () =>
    {
        var zip = Path.Combine(_scratch, "b.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            archive.CreateEntry("inside.txt");
        var model = await OfferedActionsAsync();
        var rows  = model.Listing.Entries;

        Assert.IsNull((await model.Actions.ForStripAsync([rows.Single(e => e.Name == "b.zip")])).Default, "a double-click goes into it");
        Assert.IsNull((await model.Actions.ForStripAsync([])).Default, "nothing chosen, nothing to double-click");
        Assert.IsNull((await model.Actions.ForStripAsync([.. rows])).Default, "nor with several");
    });

    [TestMethod]
    public void OnThisPc_NothingClickedHasNoActions_AndNewIsNotOffered() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.ThisPcAsync();

        Assert.AreEqual(0, model.Actions.ForMenu([]).Count);
        Assert.AreEqual(0, model.Actions.TargetsOf([]).Count);
        Assert.IsFalse((await model.Actions.ForStripAsync([])).OffersNew);
    });
}
