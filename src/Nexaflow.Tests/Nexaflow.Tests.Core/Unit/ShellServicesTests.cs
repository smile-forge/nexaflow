using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

using Nexaflow.Shell.Models;
using Nexaflow.Shell.Services;
using Nexaflow.Features.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

[TestClass]
public class ShellServicesTests
{
    private static ShellServices CreateSvc() => TestRuntimes.Unstarted().ShellServices;

    /// <summary>
    /// Seeds a page directly into ShellServices' private tab registry.
    /// OpenTab cannot be used in tests because it marshals through the captured UI dispatcher.
    /// </summary>
    private static void SeedTab(ShellServices svc, Page page, FakeWindowHost host)
    {
        var field = typeof(ShellServices)
            .GetField("_tabToWindow", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var dict = (Dictionary<Page, IWindowHost>)field.GetValue(svc)!;
        dict[page] = host;
    }

    [TestMethod]
    public void FindTab_TypeIdentity_MatchesRequestWithParams()
    {
        var svc = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);
        var tab = new Page { PageKind = "Files", PageParams = null };
        SeedTab(svc, tab, host);

        var found = svc.FindTab("Files", new() { { "path", @"C:\foo" } });

        Assert.AreSame(tab, found);
    }

    [TestMethod]
    public void FindTab_LocationIdentity_WrongParams_ReturnsNull()
    {
        var svc = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);
        var tab = new Page { PageKind = "Files", PageParams = new() { { "path", @"C:\foo" } } };
        SeedTab(svc, tab, host);

        var found = svc.FindTab("Files", new() { { "path", @"C:\bar" } });

        Assert.IsNull(found);
    }

    [TestMethod]
    public void FindTab_LocationIdentity_CorrectParams_ReturnsTab()
    {
        var svc = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);
        var tab = new Page { PageKind = "Files", PageParams = new() { { "path", @"C:\foo" } } };
        SeedTab(svc, tab, host);

        var found = svc.FindTab("Files", new() { { "path", @"C:\foo" } });

        Assert.AreSame(tab, found);
    }

    [TestMethod]
    public void FindTab_LocationIdentity_NullRequest_ReturnsNull()
    {
        var svc = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);
        var tab = new Page { PageKind = "Files", PageParams = new() { { "path", @"C:\foo" } } };
        SeedTab(svc, tab, host);

        var found = svc.FindTab("Files", null);

        Assert.IsNull(found);
    }

    // ── Identity vs location params (a byte offset must not fork a second tab) ──

    private static Page HexTab(string path, string offset) => new()
    {
        PageKind       = "Hex",
        PageParams     = new() { { "path", path }, { "offset", offset } },
        LocationParams = new HashSet<string> { "offset", "length" },
    };

    [TestMethod, CoversNode("win-cux-tab-reuse")]
    public void FindTab_LocationParamDiffers_StillMatches()
    {
        var svc  = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);
        var tab = HexTab(@"C:\a.exe", "0x400");
        SeedTab(svc, tab, host);

        var found = svc.FindTab("Hex", new() { { "path", @"C:\a.exe" }, { "offset", "0x8C00" } });

        Assert.AreSame(tab, found, "offset is a location, not an identity — the open tab should be reused");
    }

    [TestMethod, CoversNode("win-cux-tab-reuse")]
    public void FindTab_LocationParamDiffers_IdentityParamDiffers_ReturnsNull()
    {
        var svc  = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);
        SeedTab(svc, HexTab(@"C:\a.exe", "0x400"), host);

        var found = svc.FindTab("Hex", new() { { "path", @"C:\b.exe" }, { "offset", "0x400" } });

        Assert.IsNull(found, "a different file is a different document, whatever the offset");
    }

    [TestMethod, CoversNode("win-cux-tab-reuse")]
    public void FindTab_LocationParamAbsentFromRequest_StillMatches()
    {
        var svc  = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);
        var tab = HexTab(@"C:\a.exe", "0x400");
        SeedTab(svc, tab, host);

        // "Open this file in hex" with no offset at all — same document, so same tab.
        var found = svc.FindTab("Hex", new() { { "path", @"C:\a.exe" } });

        Assert.AreSame(tab, found);
    }

    [TestMethod, CoversNode("win-cux-tab-reuse")]
    public void OpenTab_SameFileNewOffset_ReusesTab_AndRepointsIt()
    {
        UiTurns.Run(() =>
        {
            var svc  = CreateSvc();
            var host = new FakeWindowHost();
            svc.RegisterWindow(host);

            var vm  = new RecordingVm();
            var tab = HexTab(@"C:\a.exe", "0x400");
            tab.ViewModelFactory = () => vm;
            tab.GetOrCreateViewModel();          // the tab has been activated, so its page is live
            host.AddTab(tab);
            SeedTab(svc, tab, host);

            svc.OpenTab("Hex", new() { { "path", @"C:\a.exe" }, { "offset", "0x8C00" } });

            Assert.AreEqual(1, host.Tabs.Count, "a second 'view in hex' must not open a second tab");
            Assert.AreEqual("0x8C00", vm.LastParams?.GetValueOrDefault("offset"),
                            "the open tab should have been re-pointed at the new offset");
            Assert.AreEqual("0x8C00", tab.PageParams!["offset"],
                            "and it should record where it is now looking");
            Assert.AreEqual(@"C:\a.exe", tab.PageParams["path"], "its identity is untouched");
        });
    }

    [TestMethod, CoversNode("win-cux-tab-reuse")]
    public void OpenTab_NoLocationParams_LeavesRecordedParamsAlone()
    {
        UiTurns.Run(() =>
        {
            var svc  = CreateSvc();
            var host = new FakeWindowHost();
            svc.RegisterWindow(host);

            var vm  = new RecordingVm();
            var tab = new Page
            {
                PageKind         = "Files",
                PageParams       = new() { { "path", @"C:\foo" } },
                ViewModelFactory = () => vm,
            };
            tab.GetOrCreateViewModel();
            host.AddTab(tab);
            SeedTab(svc, tab, host);

            svc.OpenTab("Files", new() { { "path", @"C:\foo" }, { "selectFile", "a.txt" } });

            Assert.AreEqual(1, host.Tabs.Count);
            CollectionAssert.AreEquivalent(new[] { "path" }, tab.PageParams!.Keys.ToArray(),
                "a page kind that declares no location params keeps exactly the params it was opened with");
            Assert.AreEqual("a.txt", vm.LastParams?.GetValueOrDefault("selectFile"),
                "the extra param still reaches the page through Reinitialize");
        });
    }

    [TestMethod]
    public void FindTab_UnknownKind_ReturnsNull()
    {
        var svc = CreateSvc();
        Assert.IsNull(svc.FindTab("DoesNotExist"));
    }

    [TestMethod]
    [CoversNode("win-cux-window-registry")]
    public void CloseTab_RemovesFromRegistry()
    {
        var svc = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);
        var tab = new Page { PageKind = "Files" };
        SeedTab(svc, tab, host);

        svc.CloseTab(tab);

        Assert.IsNull(svc.FindTab("Files"));
    }

    [TestMethod]
    [CoversNode("win-cux-window-registry")]
    public void CloseTab_UnknownTab_IsNoOp()
    {
        var svc = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);

        // Should not throw
        svc.CloseTab(new Page { PageKind = "Files" });
    }

    [TestMethod]
    [CoversNode("win-cux-reopen-tab")]
    public void AClosedTab_IsReopenedOnWhatItShowed_LatestFirst_AndEachOnce()
    {
        UiTurns.Run(() =>
        {
            var svc  = CreateSvc();
            var host = new FakeWindowHost();
            svc.RegisterWindow(host);
            foreach (var address in new[] { "https://first.example/", "https://second.example/" })
            {
                var tab = new Page { PageKind = "Html", PageParams = new() { { "path", address } } };
                host.AddTab(tab);
                SeedTab(svc, tab, host);
                svc.CloseTab(tab);
            }
            Assert.AreEqual(0, host.Tabs.Count);

            Assert.IsTrue(svc.ReopenClosedTab(beside: null));
            Assert.AreEqual("https://second.example/", host.Tabs.Single().PageParams!["path"], "the last closed comes back first");

            Assert.IsTrue(svc.ReopenClosedTab(beside: null));
            Assert.AreEqual(2, host.Tabs.Count);
            Assert.IsFalse(svc.ReopenClosedTab(beside: null), "each closed tab comes back once");
        });
    }

    [TestMethod]
    [CoversNode("win-cux-reopen-tab")]
    public void ATabOfAKindNoFeatureOpens_IsNotOfferedBack()
    {
        var svc  = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);
        var tab = new Page { PageKind = "DoesNotExist" };
        SeedTab(svc, tab, host);

        svc.CloseTab(tab);

        Assert.IsFalse(svc.ReopenClosedTab(beside: null));
    }

    [TestMethod]
    [CoversNode("win-cux-reopen-tab")]
    public void ANewTab_IsAWebPage_OpenedAsAWebAddressIsAnywhere()
    {
        UiTurns.Run(() =>
        {
            var svc  = CreateSvc();
            var host = new FakeWindowHost();
            svc.RegisterWindow(host);

            Assert.IsTrue(svc.OpenNewTab());

            var opened = host.Tabs.Single();
            Assert.AreEqual("Html", opened.PageKind);
            StringAssert.StartsWith(opened.PageParams!["path"], "https://");
        });
    }

    [TestMethod]
    [CoversNode("web-background-links")]
    public void ATabOpenedInTheBackground_JoinsTheWindow_AndTheTabInFrontStaysInFront()
    {
        UiTurns.Run(() =>
        {
            var svc  = CreateSvc();
            var host = new FakeWindowHost();
            svc.RegisterWindow(host);
            var front = new Page { PageKind = "Html", PageParams = new() { { "path", "https://front.example/" } } };
            host.AddTab(front);
            SeedTab(svc, front, host);

            svc.OpenTab("Html", new() { { "path", "https://behind.example/" } }, caller: front, inBackground: true);

            Assert.AreEqual("https://behind.example/", host.AddedInBackground.Single().PageParams!["path"]);
            Assert.AreEqual(2, host.Tabs.Count);
            Assert.IsTrue(svc.FindTab("Html", new() { { "path", "https://behind.example/" } }) is not null, "the shell knows the tab");
        });
    }

    [TestMethod]
    [CoversNode("win-cux-window-registry")]
    public void CloseWindowTabs_RaisesClosedForEachTab_AndClearsRegistry()
    {
        var svc = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);

        var a = new Page { PageKind = "Console" };
        var b = new Page { PageKind = "Html" };
        host.AddTab(a);
        host.AddTab(b);
        SeedTab(svc, a, host);
        SeedTab(svc, b, host);

        int closedA = 0, closedB = 0;
        a.Closed += (_, _) => closedA++;
        b.Closed += (_, _) => closedB++;

        // Simulates a window closing for good (OS close / app shutdown). This is the path that
        // previously dropped tabs without firing Closed, orphaning their view-models' processes.
        svc.CloseWindowTabs(host);

        Assert.AreEqual(1, closedA, "tab A should have Closed raised exactly once");
        Assert.AreEqual(1, closedB, "tab B should have Closed raised exactly once");
        Assert.IsNull(svc.FindTab("Console"), "tab A should be gone from the registry");
        Assert.IsNull(svc.FindTab("Html"),    "tab B should be gone from the registry");
    }

    // ── Central content disposal (safety net for features that forget page.Closed += vm.Dispose()) ──

    [TestMethod]
    public void CloseTab_DisposesContentViewModel_WhenDisposable()
    {
        UiTurns.Run(() =>
        {
            var svc  = CreateSvc();
            var host = new FakeWindowHost();
            svc.RegisterWindow(host);

            var vm   = new DisposableVm();
            var page = new Page { PageKind = "Files", ViewModelFactory = () => vm };
            page.GetOrCreateViewModel();            // simulate the tab having been activated
            host.AddTab(page);
            SeedTab(svc, page, host);

            svc.CloseTab(page);

            Assert.AreEqual(1, vm.DisposeCount, "closing an activated tab must dispose its IDisposable view-model");
        });
    }

    [TestMethod]
    public void CloseWindowTabs_DisposesContentViewModels()
    {
        UiTurns.Run(() =>
        {
            var svc  = CreateSvc();
            var host = new FakeWindowHost();
            svc.RegisterWindow(host);

            var vm   = new DisposableVm();
            var page = new Page { PageKind = "Console", ViewModelFactory = () => vm };
            page.GetOrCreateViewModel();
            host.AddTab(page);
            SeedTab(svc, page, host);

            svc.CloseWindowTabs(host);

            Assert.AreEqual(1, vm.DisposeCount, "a closing window must dispose its tabs' IDisposable view-models");
        });
    }

    [TestMethod]
    public void CloseTab_NeverActivatedTab_DisposesNothing()
    {
        var svc  = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);

        var vm   = new DisposableVm();
        // The view-model is never made (tab never activated), so the factory never runs and there is nothing
        // to dispose — and crucially closing must NOT make the page just to tear it down.
        var page = new Page { PageKind = "Files", ViewModelFactory = () => vm };
        SeedTab(svc, page, host);

        svc.CloseTab(page);

        Assert.AreEqual(0, vm.DisposeCount);
    }

    // ── Work the assistant set going, ended: picked up only where the user still is ──

    [TestMethod]
    [CoversNode("aibar-background-tasks")]
    public void EndedWork_IsPickedUp_WhereTheUserStillIs()
    {
        var svc  = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);
        svc.SetFocused(host);
        var console = new RecordingVm();
        host.ActiveTab = new Page { ViewModelFactory = () => console };
        host.ActiveTab.GetOrCreateViewModel();

        var picked = svc.ContinueWhereTheUserIsAsync(console, "npm install finished", "its output").GetAwaiter().GetResult();

        Assert.IsTrue(picked);
        Assert.AreEqual(1, host.PickedUp.Count);
        Assert.AreSame(console, host.PickedUp[0].Context);
        Assert.AreEqual("npm install finished", host.PickedUp[0].About);
    }

    [TestMethod]
    [CoversNode("aibar-background-tasks")]
    public void EndedWork_IsNotPickedUp_OnceTheUserIsElsewhere()
    {
        var svc  = CreateSvc();
        var host = new FakeWindowHost();
        svc.RegisterWindow(host);
        svc.SetFocused(host);
        var console = new RecordingVm();
        var opened  = new RecordingVm();
        host.ActiveTab = new Page { ViewModelFactory = () => opened };   // e.g. a tab the work itself opened
        host.ActiveTab.GetOrCreateViewModel();

        var picked = svc.ContinueWhereTheUserIsAsync(console, "picture made", "saved").GetAwaiter().GetResult();

        Assert.IsFalse(picked, "the user moved on: told by a notification instead");
        Assert.AreEqual(0, host.PickedUp.Count);
    }

    // ── User-mediated background-task registry (chrome controls beside the activity ticker) ──

    [TestMethod]
    public void RegisterMediatedTask_AddsToCollection_AndDisposeRemoves() => UiTurns.Run(() =>
    {
        var svc = CreateSvc();
        var reg = new MediatedTaskRegistration("Playing", new object());

        var handle = svc.RegisterMediatedTask(reg);
        CollectionAssert.Contains(svc.MediatedTasks, reg);

        handle.Dispose();
        CollectionAssert.DoesNotContain(svc.MediatedTasks, reg);
    });

    [TestMethod]
    public void RegisterMediatedTask_DisposeIsIdempotent() => UiTurns.Run(() =>
    {
        var svc = CreateSvc();
        var reg = new MediatedTaskRegistration("Playing", new object());
        var handle = svc.RegisterMediatedTask(reg);

        handle.Dispose();
        handle.Dispose();   // second dispose must be a no-op, not remove a re-registered instance

        Assert.AreEqual(0, svc.MediatedTasks.Count);
    });

    // A page view-model that records how many times it was disposed (to prove idempotent, single teardown).
    private sealed class DisposableVm : IPageViewModel, IDisposable
    {
        public int DisposeCount { get; private set; }
        public string GetContext() => string.Empty;
        public void Dispose() => DisposeCount++;
    }

    // Records the params it was last re-pointed with — stands in for HexViewModel, which re-seeks on these.
    private sealed class RecordingVm : IPageViewModel
    {
        public Dictionary<string, string>? LastParams { get; private set; }
        public string GetContext() => string.Empty;
        public void Reinitialize(Dictionary<string, string> pageParams) => LastParams = pageParams;
    }

    /// <summary>Counts the times its page was shown again.</summary>
    private sealed class ReshownVm : IPageViewModel
    {
        public int Reshown { get; private set; }
        public string GetContext() => string.Empty;
        public void Reinitialize(Dictionary<string, string> pageParams) => Reshown++;
    }

    [TestMethod]
    public void RequestRefresh_ReshowsThePageOfTheFocusedPane_NotTheOtherPanesActivePage()
    {
        UiTurns.Run(() =>
        {
            var svc  = CreateSvc();
            var host = new FakeWindowHost();
            svc.RegisterWindow(host);
            svc.SetFocused(host);

            // A split window: each pane has an active page, and the second pane has the focus.
            var leftVm  = new ReshownVm();
            var rightVm = new ReshownVm();
            var left  = new Page { PageKind = "Files", ViewModelFactory = () => leftVm,  IsActive = true };
            var right = new Page { PageKind = "Files", ViewModelFactory = () => rightVm, IsActive = true };
            left.GetOrCreateViewModel();
            right.GetOrCreateViewModel();
            host.AddTab(right);
            host.AddTab(left);
            host.ActiveTab = right;

            ((IShellServices)svc).RequestRefresh();

            Assert.AreEqual(1, rightVm.Reshown, "the focused pane's page is the one the user is looking at");
            Assert.AreEqual(0, leftVm.Reshown, "the other pane's page is left as it is");
        });
    }
}
