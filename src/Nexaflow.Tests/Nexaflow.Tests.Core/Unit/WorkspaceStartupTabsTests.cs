using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nexaflow.Shell;
using Nexaflow.Shell.Models;
using Nexaflow.Shell.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// The workspace's startup tabset and the last-session offer beside it: what a captured tabset reopens
/// as, what a closing window records, and what the "never offer to restore" opt-out changes. Reopening
/// itself needs the feature registry to build the pages, so what is asserted here is the plan the
/// restore follows — pane, order and which tab ends up selected — plus the recording that feeds it.
/// Each test saves its workspace in a list of its own, kept in a configuration of its own over a temp config root.
/// </summary>
[TestClass]
[CoversNode("workspaces")]
public class WorkspaceStartupTabsTests
{
    private string _baseDir = string.Empty;

    /// <summary>The test's configuration, over its own config root, which its saved list is kept in.</summary>
    private ConfigManager _config = null!;

    [TestInitialize]
    public void Setup()
    {
        _baseDir = Path.Combine(TestTemp.Root, "nexaflow-tabs-" + Guid.NewGuid().ToString("N"));
        _config  = TestRuntimes.ConfigIn(_baseDir);
    }

    [TestCleanup]
    public void Teardown()
    {
        try { if (Directory.Exists(_baseDir)) Directory.Delete(_baseDir, recursive: true); }
        catch { /* best effort */ }
    }

    private static DefaultTabDescriptor Tab(string kind, int pane = 0, bool active = false)
        => new() { PageKind = kind, Pane = pane, IsActive = active, Title = kind };

    // ── The plan a saved tabset reopens by ──

    [TestMethod]
    public void PlanLayout_OpensEachPanesActiveTabLast_SoItEndsSelected()
    {
        // AddTab makes the newest tab active, so the tab that was selected has to be opened last or the
        // reopened window comes back sitting on the wrong tab.
        var (left, right) = ShellServices.PlanLayout(
            [Tab("Terminal", active: true), Tab("FileSystem"), Tab("Markdown")]);

        CollectionAssert.AreEqual(new[] { "FileSystem", "Markdown", "Terminal" },
                                  left.Select(t => t.PageKind).ToArray());
        Assert.AreEqual(0, right.Count);
    }

    [TestMethod]
    public void PlanLayout_KeepsEachPanesTabsInItsOwnPane()
    {
        var (left, right) = ShellServices.PlanLayout(
            [Tab("FileSystem"), Tab("Terminal", pane: 1, active: true), Tab("Markdown", pane: 1)]);

        CollectionAssert.AreEqual(new[] { "FileSystem" },           left.Select(t => t.PageKind).ToArray());
        CollectionAssert.AreEqual(new[] { "Markdown", "Terminal" }, right.Select(t => t.PageKind).ToArray());
    }

    [TestMethod]
    public void PlanLayout_ARightOnlyTabset_CollapsesIntoOnePane()
    {
        // Splitting off an empty left pane would reopen a window the user never had.
        var (left, right) = ShellServices.PlanLayout([Tab("Terminal", pane: 1)]);

        CollectionAssert.AreEqual(new[] { "Terminal" }, left.Select(t => t.PageKind).ToArray());
        Assert.AreEqual(0, right.Count);
    }

    [TestMethod]
    public void PlanLayout_AnEmptyTabset_OpensNothing()
    {
        var (left, right) = ShellServices.PlanLayout([]);

        Assert.AreEqual(0, left.Count, "an empty startup tabset is an explicit start-blank");
        Assert.AreEqual(0, right.Count);
    }

    // ── Setting the default tabset: the round trip through disk ──

    // ── Only what a feature here opens ──

    [TestMethod]
    public void OnlyRegistered_LeavesOutKindsNoFeatureOpens_AndKeepsTheRestInOrder()
    {
        var unopened = new List<string>();
        var kept = ShellServices.OnlyRegistered(
            [Tab("FileSystem"), Tab("Terminal", pane: 1, active: true), Tab("Markdown")],
            kind => kind != "FileSystem",
            tab => unopened.Add(tab.PageKind));

        CollectionAssert.AreEqual(new[] { "Terminal", "Markdown" }, kept.Select(t => t.PageKind).ToArray());
        Assert.IsTrue(kept[0].IsActive && kept[0].Pane == 1, "what is kept is kept as it was saved");
        CollectionAssert.AreEqual(new[] { "FileSystem" }, unopened, "each tab left closed is reported");
    }

    [TestMethod]
    public void OnlyRegistered_WithNoFeatures_StartsBlank()
    {
        var kept = ShellServices.OnlyRegistered([Tab("FileSystem")], _ => false, _ => { });

        Assert.AreEqual(0, kept.Count, "a shell carrying no features opens no tab rather than a missing-feature placeholder");
    }

    [TestMethod]
    public void ADefaultTabsetIsPersisted_AndComesBackFieldForField()
    {
        var workspace = new Workspace { Name = "Dev" };
        var saved     = TestRuntimes.SavedListIn(_config, workspace);

        // What "Use Tabset as Default" writes: the captured layout, its panes, params and selection.
        workspace.DefaultTabs =
        [
            new DefaultTabDescriptor
            {
                PageKind   = "FileSystem",
                PageParams = new() { ["mode"] = "thispc", ["path"] = @"C:\work" },
                Pane       = 0,
                Title      = "This PC",
                IsActive   = false,
            },
            new DefaultTabDescriptor { PageKind = "Terminal", Pane = 1, Title = "Terminal", IsActive = true },
        ];

        saved.SaveWorkspaces();

        var reloaded = ReadBack().Contexts.Single(w => w.Name == "Dev");
        Assert.AreEqual(2, reloaded.DefaultTabs.Count);

        var first = reloaded.DefaultTabs[0];
        Assert.AreEqual("FileSystem", first.PageKind);
        Assert.AreEqual("This PC",    first.Title);
        Assert.AreEqual(0,            first.Pane);
        Assert.IsFalse(first.IsActive);
        Assert.IsNotNull(first.PageParams);
        Assert.AreEqual("thispc",   first.PageParams!["mode"]);
        Assert.AreEqual(@"C:\work", first.PageParams["path"]);

        var second = reloaded.DefaultTabs[1];
        Assert.AreEqual("Terminal", second.PageKind);
        Assert.AreEqual(1,          second.Pane);
        Assert.IsTrue(second.IsActive, "the selected tab is what the next window opens on");

        // And what the restore then does with it: the right-pane tab is still in the right pane.
        var (left, right) = ShellServices.PlanLayout(reloaded.DefaultTabs);
        CollectionAssert.AreEqual(new[] { "FileSystem" }, left.Select(t => t.PageKind).ToArray());
        CollectionAssert.AreEqual(new[] { "Terminal" },   right.Select(t => t.PageKind).ToArray());
    }

    [TestMethod]
    public void AnEmptyDefaultTabset_IsHonoured_ButANullOneIsReseeded()
    {
        var workspace = new Workspace { Name = "Blank", DefaultTabs = [] };
        TestRuntimes.SavedListIn(_config, workspace).SaveWorkspaces();

        Assert.AreEqual(0, ReadBack().Contexts.Single().DefaultTabs.Count,
                        "starting with no tabs is a choice, not a missing value");

        workspace.DefaultTabs = null!;
        Assert.AreEqual("FileSystem", workspace.DefaultTabs.Single().PageKind,
                        "a stray null falls back to the out-of-the-box This PC tab");
    }

    // ── The last-session offer, and the opt-out ──

    [TestMethod]
    public void AClosingWindow_RecordsItsTabs_OnlyWhenTheyDifferFromTheDefault()
    {
        var (workspace, shell, host) = LiveWorkspace("Dev");
        workspace.DefaultTabs = [Tab("FileSystem")];

        host.Layout = [Tab("FileSystem"), Tab("Terminal")];
        shell.CaptureLastSession(host);
        Assert.AreEqual(2, workspace.LastSessionTabs?.Count, "a different tabset is worth offering back");

        host.Layout = [Tab("FileSystem")];
        shell.CaptureLastSession(host);
        Assert.IsNull(workspace.LastSessionTabs, "a session matching the default has nothing to restore");
    }

    [TestMethod]
    public void TheOptOut_StopsTheRecording_AndDropsWhatWasAlreadyRecorded()
    {
        var (workspace, shell, host) = LiveWorkspace("Dev");
        workspace.DefaultTabs = [Tab("FileSystem")];

        host.Layout = [Tab("FileSystem"), Tab("Terminal")];
        shell.CaptureLastSession(host);
        Assert.IsNotNull(workspace.LastSessionTabs);

        // Turned on with a session already held: the offer must not survive the setting.
        workspace.SuppressSessionRestore = true;
        shell.CaptureLastSession(host);

        Assert.IsNull(workspace.LastSessionTabs);
        Assert.IsNull(ReadBack().Contexts.Single().LastSessionTabs, "and the drop reached disk");
    }

    [TestMethod]
    public void AClosingWindow_RecordsWhereItWasMeantToBe_EvenWithTheTabOfferTurnedOff()
    {
        var (workspace, shell, host) = LiveWorkspace("Dev");
        workspace.SuppressSessionRestore = true;

        var placement = new WindowPlacement(new PixelRect(100, 80, 1500, 980), Maximized: true,
                                            new MonitorArea("dell", new PixelRect(1920, 0, 4480, 1440),
                                                            new PixelRect(1920, 0, 4480, 1400), IsPrimary: false));
        host.IntendedPlacement = placement;
        shell.CaptureLastSession(host);

        Assert.AreEqual(placement, workspace.LastWindowPlacement, "reopening where it was is not the offer the setting turns off");
        Assert.AreEqual(placement, ReadBack().Contexts.Single().LastWindowPlacement, "and it reached disk");
    }

    [TestMethod]
    public void AStandbyWindow_RecordsNoSession_ForItWasNeverShownToAnyone()
    {
        var workspace = new Workspace { Name = "Ready", DefaultTabs = [Tab("FileSystem")] };
        var shell = TestRuntimes.Unstarted(workspace, standby: true, _config).ShellServices;   // saved in a list of its own
        var host  = new FakeWindowHost
        {
            Layout            = [Tab("FileSystem"), Tab("Terminal")],
            IntendedPlacement = new WindowPlacement(new PixelRect(0, 0, 800, 600), Maximized: false,
                                                    new MonitorArea("laptop", new PixelRect(0, 0, 1920, 1080),
                                                                    new PixelRect(0, 0, 1920, 1040), IsPrimary: true)),
        };
        shell.RegisterWindow(host);

        shell.CaptureLastSession(host);

        Assert.IsNull(workspace.LastSessionTabs, "a standby's tabs are what the last session left, not a session of its own");
        Assert.IsNull(workspace.LastWindowPlacement, "nor is where it was sized to open a place anyone put a window");
    }

    [TestMethod]
    public void TheOptOut_RoundTripsWithTheWorkspace()
    {
        var workspace = new Workspace { Name = "Fixed", SuppressSessionRestore = true };
        TestRuntimes.SavedListIn(_config, workspace).SaveWorkspaces();

        Assert.IsTrue(ReadBack().Contexts.Single().SuppressSessionRestore);
    }

    // ── Helpers ──

    // Reads the saved list back through the real load path (the property-by-property read that
    // Register/LoadFrom use at startup), so the assertions are about what the app itself will see.
    private WorkspacesConfig ReadBack()
    {
        var fresh = new WorkspacesConfig();
        _config.LoadFrom(_baseDir, fresh, fresh.ConfigName);
        return fresh;
    }

    // A workspace with one live runtime and one registered, focused window.
    private (Workspace, ShellServices, FakeWindowHost) LiveWorkspace(string name)
    {
        var workspace = new Workspace { Name = name };
        var runtime   = TestRuntimes.Unstarted(workspace, config: _config);   // saved in a list of its own, which its window closing writes
        var shell   = runtime.ShellServices;
        var host    = new FakeWindowHost();
        shell.RegisterWindow(host);
        shell.SetFocused(host);
        return (workspace, shell, host);
    }
}
