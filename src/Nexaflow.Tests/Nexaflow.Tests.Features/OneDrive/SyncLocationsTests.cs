using System.Linq;
using Nexaflow.Features.OneDrive;
using Nexaflow.Features.OneDrive.Models;
using Nexaflow.Features.OneDrive.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.OneDrive;

/// <summary>
/// What detection and the user's settings make together, and how an edited list is written back. This PC and the Options page
/// both read the list from here, so these are the rules both of them follow.
/// </summary>
[TestClass]
[CoversNode("onedrive-provider")]
[CoversNode("onedrive-options")]
public class SyncLocationsTests
{
    private static readonly SyncAccount Contoso = new("onedrive.Business1", "OneDrive - Contoso", @"C:\Users\me\OneDrive - Contoso", true);

    private static IReadOnlyList<SyncLocation> Merge(OneDriveConfig config, params SyncAccount[] detected) => SyncLocations.Merge(detected, config);

    [TestMethod]
    public void DetectedAccountsComeFirst_ThenTheAddedFolders_EachKnowingWhichItIs()
    {
        var config = new OneDriveConfig { Custom = [new SyncFolderEntry("onedrive.custom.a", "Archive", @"D:\Archive")] };

        var locations = Merge(config, Contoso);

        CollectionAssert.AreEqual(new[] { "onedrive.Business1", "onedrive.custom.a" }, locations.Select(l => l.Id).ToArray());
        Assert.IsTrue(locations[0].IsDetected);
        Assert.IsFalse(locations[1].IsDetected);
        Assert.IsTrue(locations.All(l => l.Shown));
    }

    [TestMethod]
    public void AnOverrideRenamesOrHidesTheAccountItNames_AndOneForAGoneAccountIsIgnored()
    {
        var config = new OneDriveConfig
        {
            Overrides =
            [
                new SyncFolderOverride("onedrive.business1", Label: "Work", Hidden: true),
                new SyncFolderOverride("onedrive.Business9", Label: "Signed out long ago"),
            ],
        };

        var only = Merge(config, Contoso).Single();

        Assert.AreEqual("Work", only.Label, "an override is matched on the id, whatever its case");
        Assert.AreEqual("OneDrive - Contoso", only.DefaultLabel, "the detected name stays known, so clearing the box restores it");
        Assert.IsFalse(only.Shown);
    }

    [TestMethod]
    public void AnAddedFolderKeepsItsOwnHiddenFlag_AndOneMissingItsIdOrPathIsLeftOut()
    {
        var config = new OneDriveConfig
        {
            Custom =
            [
                new SyncFolderEntry("onedrive.custom.a", "Archive", @"D:\Archive", Hidden: true),
                new SyncFolderEntry("", "No id", @"D:\A"),
                new SyncFolderEntry("onedrive.custom.b", "No path", ""),
            ],
        };

        var only = Merge(config).Single();

        Assert.AreEqual("onedrive.custom.a", only.Id);
        Assert.IsFalse(only.Shown);
    }

    [TestMethod]
    public void ABlankName_ShowsTheDefault_AFolderNamedAfterItself()
    {
        var config = new OneDriveConfig
        {
            Custom = [new SyncFolderEntry("onedrive.custom.a", " ", @"D:\Photos\"), new SyncFolderEntry("onedrive.custom.b", "", @"E:\")],
        };

        var locations = Merge(config);

        Assert.AreEqual("Photos", locations[0].ShownLabel);
        Assert.AreEqual(@"E:\", locations[1].ShownLabel, "a drive's root has no name of its own, so it is called by its path");
    }

    [TestMethod]
    public void StoringRecordsAnOverrideOnlyWhereTheUserDepartedFromWhatWasFound()
    {
        var config   = new OneDriveConfig();
        var detected = Merge(config, Contoso).Single();

        SyncLocations.Store([detected], config);
        Assert.AreEqual(0, config.Overrides.Count, "an untouched account stores nothing, so a later change to its detected name shows");

        SyncLocations.Store([detected with { Label = "  Work " }], config);
        Assert.AreEqual(new SyncFolderOverride("onedrive.Business1", "Work", Hidden: false), config.Overrides.Single());

        SyncLocations.Store([detected with { Shown = false }], config);
        Assert.AreEqual(new SyncFolderOverride("onedrive.Business1", null, Hidden: true), config.Overrides.Single(),
                        "hidden but not renamed records no name");

        SyncLocations.Store([detected with { Label = "" }], config);
        Assert.AreEqual(0, config.Overrides.Count, "a name cleared back to blank is the detected name, not a rename");
    }

    [TestMethod]
    public void StoringWritesTheAddedFoldersWhole_AndTheyReadBackAsTheyWere()
    {
        var config = new OneDriveConfig();
        var added  = SyncLocations.Added(@"D:\Archive") with { Label = " Old work ", Shown = false };

        SyncLocations.Store([added], config);

        var entry = config.Custom.Single();
        Assert.AreEqual(new SyncFolderEntry(added.Id, "Old work", @"D:\Archive", Hidden: true), entry);
        Assert.AreEqual(added with { Label = "Old work" }, Merge(config).Single());
    }

    [TestMethod]
    public void AnAddedFolderIsNamedAfterItself_UnderAnIdOfItsOwn()
    {
        var one = SyncLocations.Added(@"D:\Archive");
        var two = SyncLocations.Added(@"D:\Archive");

        Assert.AreEqual("Archive", one.Label);
        Assert.AreEqual("Archive", one.DefaultLabel);
        Assert.IsTrue(one.Id.StartsWith("onedrive.custom.", StringComparison.Ordinal));
        Assert.AreNotEqual(one.Id, two.Id);
        Assert.IsTrue(one.Shown);
        Assert.IsFalse(one.IsDetected);
    }

    [TestMethod]
    public void TheSameFolder_WhateverItsCaseOrTrailingSeparator()
    {
        Assert.IsTrue(SyncLocations.SameFolder(@"D:\Archive\", @"d:\archive"));
        Assert.IsFalse(SyncLocations.SameFolder(@"D:\Archive", @"D:\Archive2"));
    }

    [TestMethod]
    public void ReadingSurvivesADetectorThatFails()
    {
        var locations = SyncLocations.Read(new OneDriveDetector(new ThrowingRegistryView(), _ => null), new OneDriveConfig());
        Assert.AreEqual(0, locations.Count, "no OneDrive is the normal case, not a failure");
    }

    private sealed class ThrowingRegistryView : IRegistryView
    {
        public IReadOnlyList<string> SubKeyNames(string path) => throw new UnauthorizedAccessException();
        public string? GetString(string path, string valueName) => throw new UnauthorizedAccessException();
    }
}
