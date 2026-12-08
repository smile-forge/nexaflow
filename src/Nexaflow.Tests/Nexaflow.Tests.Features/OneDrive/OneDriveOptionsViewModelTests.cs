using System.Linq;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.OneDrive;
using Nexaflow.Features.OneDrive.Services;
using Nexaflow.Features.OneDrive.ViewModels;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.OneDrive;

/// <summary>
/// The Options page's view-model: the list it starts from, what counts as a change, adding a folder through the shell's picker,
/// removing one, and what Save writes. The config it is handed is the live one, so nothing reaches it before <c>Apply</c>.
/// </summary>
[TestClass]
[CoversNode("onedrive-options")]
public class OneDriveOptionsViewModelTests
{
    private static OneDriveDetector Detector(FakeRegistryView? registry = null) => new(registry ?? new FakeRegistryView(), _ => null);

    private static FakeRegistryView Contoso(string folder) =>
        new FakeRegistryView().WithAccount("Business1", folder, displayName: "Contoso");

    private static IShellServices Picking(string? folder)
    {
        var shell = Substitute.For<IShellServices>();
        shell.PickFolderAsync(Arg.Any<string?>(), Arg.Any<FileReach>()).Returns(Task.FromResult(folder));
        return shell;
    }

    [TestMethod]
    public void ItListsWhatWasFoundThenWhatWasAdded_WithNothingYetChanged()
    {
        var config = new OneDriveConfig { Custom = [new SyncFolderEntry("onedrive.custom.a", "Archive", @"D:\Archive")] };

        var model = new OneDriveOptionsViewModel(config, Detector(Contoso(@"C:\Users\me\OneDrive - Contoso")));

        CollectionAssert.AreEqual(new[] { "OneDrive - Contoso", "Archive" }, model.Rows.Select(r => r.Label).ToArray());
        Assert.IsTrue(model.Rows[0].IsDetected);
        Assert.IsTrue(model.Rows[1].IsCustom);
        Assert.IsFalse(model.IsEmpty);
        Assert.IsFalse(model.HasChanges);
    }

    [TestMethod]
    public void WithNothingFoundOrAdded_ThePageSaysSo()
        => Assert.IsTrue(new OneDriveOptionsViewModel(new OneDriveConfig(), Detector()).IsEmpty);

    [TestMethod]
    public void RenamingOrHidingIsAChange()
    {
        var model = new OneDriveOptionsViewModel(new OneDriveConfig(), Detector(Contoso(@"C:\Users\me\OneDrive - Contoso")));

        model.Rows[0].Label = "Work";
        Assert.IsTrue(model.HasChanges);

        model.Apply();
        model.Rows[0].Shown = false;
        Assert.IsTrue(model.HasChanges);
    }

    [TestMethod]
    public async Task AddFolder_ListsThePickedFolder_OpeningThePickerOnTheSyncFolder()
    {
        var shell = Picking(@"D:\Archive");
        var model = new OneDriveOptionsViewModel(new OneDriveConfig(), Detector(Contoso(@"C:\Users\me\OneDrive - Contoso")));
        model.AttachShell(shell);

        await model.AddFolderCommand.ExecuteAsync(null);

        await shell.Received(1).PickFolderAsync(@"C:\Users\me\OneDrive - Contoso", FileReach.ThisComputer);
        Assert.AreEqual("Archive", model.Rows.Last().Label);
        Assert.IsTrue(model.Rows.Last().IsCustom);
        Assert.IsTrue(model.HasChanges);
    }

    [TestMethod]
    public async Task AddFolder_WithNothingFound_OpensOnTheUsersOwnFolder()
    {
        var shell = Picking(null);
        var model = new OneDriveOptionsViewModel(new OneDriveConfig(), Detector());
        model.AttachShell(shell);

        await model.AddFolderCommand.ExecuteAsync(null);

        await shell.Received(1).PickFolderAsync(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), FileReach.ThisComputer);
        Assert.IsTrue(model.IsEmpty, "a cancelled picker adds nothing");
        Assert.IsFalse(model.HasChanges);
    }

    [TestMethod]
    public async Task AddFolder_OfAFolderAlreadyListed_SaysUnderWhichName_AndAddsNothing()
    {
        var config = new OneDriveConfig { Custom = [new SyncFolderEntry("onedrive.custom.a", "Old work", @"D:\Archive")] };
        var model  = new OneDriveOptionsViewModel(config, Detector());
        model.AttachShell(Picking(@"d:\archive\"));

        await model.AddFolderCommand.ExecuteAsync(null);

        Assert.AreEqual(1, model.Rows.Count);
        Assert.AreEqual(Str.Format("OneDrive.Options.AlreadyListed", "Old work"), model.AddNotice);
        Assert.IsFalse(model.HasChanges);
    }

    [TestMethod]
    public void RemoveFolder_TakesAnAddedFolderOff_NeverADetectedOne()
    {
        var config = new OneDriveConfig { Custom = [new SyncFolderEntry("onedrive.custom.a", "Archive", @"D:\Archive")] };
        var model  = new OneDriveOptionsViewModel(config, Detector(Contoso(@"C:\Users\me\OneDrive - Contoso")));

        model.RemoveFolderCommand.Execute(model.Rows[0]);
        Assert.AreEqual(2, model.Rows.Count, "a detected folder is OneDrive's; it can only be hidden");
        Assert.IsFalse(model.HasChanges);

        model.RemoveFolderCommand.Execute(model.Rows[1]);
        Assert.AreEqual(1, model.Rows.Count);
        Assert.IsTrue(model.HasChanges);
    }

    [TestMethod]
    public void ApplyWritesTheListIntoTheConfig_AndTellsThisPcToReadItAgain()
    {
        var config = new OneDriveConfig();
        var model  = new OneDriveOptionsViewModel(config, Detector(Contoso(@"C:\Users\me\OneDrive - Contoso")));
        var told   = 0;
        config.Changed += () => told++;

        model.Rows[0].Label = "Work";
        Assert.AreEqual(0, config.Overrides.Count, "nothing reaches the live config before Save");

        model.Apply();

        Assert.AreEqual(new SyncFolderOverride("onedrive.Business1", "Work", Hidden: false), config.Overrides.Single());
        Assert.AreEqual(1, told);
        Assert.IsFalse(model.HasChanges);
    }
}
