using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Web;
using Nexaflow.Features.Web.Model;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// Find on page, the page's zoom, printing and pinning: what is typed in the find bar is found as it is typed and stepped through,
/// closing it clears the highlights; a site is read at the zoom it was last set to, in this session and the next, whether set by
/// the chip or by Ctrl+wheel in the page; Print opens the browser's print preview; and the star pins a web page to the ribbon.
/// </summary>
[TestClass]
[TestCategory("Unit")]
[CoversNode("web-page-tools")]
public class WebPageToolsTests
{
    private string _folder = null!;
    private IWorkspaceLocalData _local = null!;

    [TestInitialize]
    public void Setup()
    {
        _folder = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "nexaflow-webtools-" + Guid.NewGuid().ToString("N"))).FullName;
        _local  = Substitute.For<IWorkspaceLocalData>();
        _local.FolderFor(Arg.Any<string>()).Returns(call => Path.Combine(_folder, call.Arg<string>()));
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); } catch { }
    }

    private async Task<(HtmlViewModel Page, NotingBrowser Browser)> PageAsync(IShellServices? shell = null, WebZoomLevels? zoom = null)
    {
        var path = Path.Combine(_folder, "page.html");
        File.WriteAllText(path, "<html></html>");
        var vm = new HtmlViewModel(path, VirtualFileSystem.Instance, shell ?? Substitute.For<IShellServices>(), zoomLevels: zoom);
        await vm.Loaded;
        var browser = new NotingBrowser();
        vm.Live = browser;
        return (vm, browser);
    }

    [TestMethod]
    public async Task WhatIsTyped_IsFoundAsItIsTyped_SteppedThrough_AndClosingClearsIt()
    {
        var (vm, browser) = await PageAsync();
        var find = vm.FindBar;

        find.OpenCommand.Execute(null);
        Assert.IsTrue(find.IsOpen);
        Assert.IsFalse(find.NextCommand.CanExecute(null), "nothing found to step to");

        find.Text = "nexa";
        find.MatchCase = true;
        find.Report(matches: 4, active: 1);
        Assert.IsTrue(find.NextCommand.CanExecute(null));
        Assert.AreNotEqual(string.Empty, find.Count);

        find.NextCommand.Execute(null);
        find.PreviousCommand.Execute(null);
        find.CloseCommand.Execute(null);

        CollectionAssert.AreEqual(new[] { "find nexa", "find nexa (case)", "next", "previous", "stop finding" }, browser.Asked);
        Assert.IsFalse(find.IsOpen);
        Assert.AreEqual(0, find.Matches);
    }

    [TestMethod]
    public async Task FindingIsTheLastPages_OnceAnotherShows()
    {
        var (vm, _) = await PageAsync();
        vm.FindBar.Text = "x";
        vm.FindBar.Report(3, 2);

        vm.ReportNavigationStarting("https://example.com/");

        Assert.AreEqual(0, vm.FindBar.Matches);
        Assert.AreEqual(0, vm.FindBar.Active);
    }

    [TestMethod]
    public async Task ASitesZoom_IsKept_AndPutBackOnItsPages_InTheNextSessionToo()
    {
        var zoom = new WebZoomLevels(_local);
        var (vm, browser) = await PageAsync(zoom: zoom);
        vm.ReportNavigationStarting("https://news.example.com/today");

        vm.Zoom.Percent = 150;
        Assert.AreEqual("zoom 1.5", browser.Asked.Last(), "the chip zooms the page");

        vm.ReportNavigationStarting("https://other.example.org/");
        Assert.AreEqual(100, vm.Zoom.Percent, "another site is read at its own zoom");

        vm.ReportNavigationStarting("https://NEWS.example.com/yesterday");
        Assert.AreEqual(150, vm.Zoom.Percent, "every page of a site is read at the site's");

        await zoom.WhenWrittenAsync();
        Assert.AreEqual(150, new WebZoomLevels(_local).For(new Uri("https://news.example.com/")), "kept for the next session");
    }

    [TestMethod]
    public async Task ZoomingInThePage_MovesTheChip_WithoutAskingTheBrowserAgain_AndIsKept()
    {
        var zoom = new WebZoomLevels(_local);
        var (vm, browser) = await PageAsync(zoom: zoom);
        vm.ReportNavigationStarting("https://docs.example.com/");
        browser.Asked.Clear();

        vm.ReportZoom(1.25);

        Assert.AreEqual(125, vm.Zoom.Percent);
        Assert.IsFalse(browser.Asked.Any(asked => asked.StartsWith("zoom")), "the browser already is at it");
        Assert.AreEqual(125, zoom.For(new Uri("https://docs.example.com/other")));
    }

    [TestMethod]
    public async Task ASiteBackAtOneHundred_IsForgotten_AndFilesShareOneZoom()
    {
        var zoom = new WebZoomLevels(_local);
        zoom.Remember(new Uri("https://a.example/"), 90);
        zoom.Remember(new Uri("https://a.example/"), WebZoomLevels.Unzoomed);
        await zoom.WhenWrittenAsync();
        Assert.IsFalse(File.Exists(Path.Combine(_folder, "Web", "zoom.json")), "nothing left to keep, no file");

        zoom.Remember(new Uri("file:///C:/one.html"), 80);
        Assert.AreEqual(80, zoom.For(new Uri("file:///D:/two.html")));
        Assert.AreEqual(WebZoomLevels.Unzoomed, zoom.For(null));
    }

    [TestMethod]
    public async Task Print_OpensTheBrowsersPrintPreview()
    {
        var (vm, browser) = await PageAsync();
        vm.PrintCommand.Execute(null);
        CollectionAssert.AreEqual(new[] { "print" }, browser.Asked);
    }

    [TestMethod]
    [CoversNode("web-passwords")]
    public async Task Passwords_AreOfferedToBeSaved_UnlessTheWorkspaceSaysNot()
    {
        Assert.IsTrue(new WebConfig().SavePasswords, "on unless turned off");

        var path = Path.Combine(_folder, "signin.html");
        File.WriteAllText(path, "<html></html>");
        var saving = new HtmlViewModel(path, VirtualFileSystem.Instance, Substitute.For<IShellServices>(), config: new WebConfig());
        var not    = new HtmlViewModel(path, VirtualFileSystem.Instance, Substitute.For<IShellServices>(), config: new WebConfig { SavePasswords = false });
        await Task.WhenAll(saving.Loaded, not.Loaded);

        Assert.IsTrue(saving.SavesPasswords);
        Assert.IsFalse(not.SavesPasswords);
    }

    [TestMethod]
    [CoversNode("web-background-links")]
    public async Task ALinkCtrlClicked_IsOpenedInATabBehind()
    {
        var (vm, _) = await PageAsync();
        Uri? behind = null;
        vm.BackgroundTabRequested += address => behind = address;

        vm.OpenInBackground(new Uri("https://example.com/later"));

        Assert.AreEqual("https://example.com/later", behind?.AbsoluteUri);
    }

    [TestMethod]
    [CoversNode("web-url-pin")]
    public async Task TheStar_PinsAWebPageToTheRibbon_AndNotAFile()
    {
        var shell = Substitute.For<IShellServices>();
        var (vm, _) = await PageAsync(shell);

        Assert.IsFalse(vm.PinToRibbonCommand.CanExecute(null), "a file on this PC is opened from the file pane, not pinned as a link");

        vm.ReportNavigationStarting("https://www.bbc.co.uk/news");
        Assert.IsTrue(vm.PinToRibbonCommand.CanExecute(null));
        vm.PinToRibbonCommand.Execute(null);

        shell.Received(1).PinToRibbon(DragKinds.Link, "https://www.bbc.co.uk/news");
        shell.Received(1).ShowNotification(Arg.Any<string>());
    }
}
