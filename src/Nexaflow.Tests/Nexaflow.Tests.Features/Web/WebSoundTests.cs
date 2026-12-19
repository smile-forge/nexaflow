using System;
using System.IO;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Web;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// A web page's sound: held back from the start, heard once the person lets it be and only while its tab is in front — the choice
/// kept for when the tab comes back — and what the tab shows of the page at work: turning while it loads, the site's own icon, and
/// whether its sound is playing, heard or held back.
/// </summary>
[TestClass]
[TestCategory("Unit")]
[CoversNode("web-sound")]
public class WebSoundTests
{
    private string _folder = null!;

    [TestInitialize]
    public void Setup() => _folder = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "nexaflow-websound-" + Guid.NewGuid().ToString("N"))).FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); } catch { }
    }

    private async Task<HtmlViewModel> PageAsync()
    {
        var path = Path.Combine(_folder, "page.html");
        File.WriteAllText(path, "<html></html>");
        var vm = new HtmlViewModel(path, VirtualFileSystem.Instance, Substitute.For<IShellServices>());
        await vm.Loaded;
        return vm;
    }

    [TestMethod]
    public async Task APage_IsHeldBack_UntilLetBe_AndThenHeardOnlyWhileItsTabIsInFront()
    {
        var vm = await PageAsync();
        var browser = new NotingBrowser();

        vm.Live = browser;
        Assert.AreEqual("muted", browser.Sound[^1], "held back from the start");

        vm.IsInFront = true;
        Assert.AreEqual("muted", browser.Sound[^1], "in front is not enough: the person lets it be");

        vm.ToggleSoundCommand.Execute(null);
        Assert.AreEqual("heard", browser.Sound[^1]);
        Assert.IsTrue(vm.IsAudible);

        vm.IsInFront = false;
        Assert.AreEqual("muted", browser.Sound[^1], "another tab in front, it goes quiet");

        vm.IsInFront = true;
        Assert.AreEqual("heard", browser.Sound[^1], "and back in front, the choice still stands");

        vm.ToggleSoundCommand.Execute(null);
        Assert.AreEqual("muted", browser.Sound[^1]);
        Assert.AreNotEqual(vm.SoundLabel, string.Empty);
    }

    [TestMethod]
    [CoversNode("web-tab-activity")]
    public async Task TheTab_TurnsWhileThePageLoads_ShowsTheSitesIcon_AndSaysWhetherItsSoundIsHeard()
    {
        var vm = await PageAsync();
        var page = new Page();

        vm.ReportNavigationStarting("https://example.com/");
        HtmlTabRegistration.ShowActivity(page, vm);
        Assert.IsTrue(page.IsBusy, "loading");
        Assert.IsNull(page.Badge, "no sound, nothing said");

        vm.ReportNavigationCompleted("https://example.com/", "Example", succeeded: true);
        var icon = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        vm.ReportSiteIcon(icon);
        vm.ReportPlayingSound(true);
        HtmlTabRegistration.ShowActivity(page, vm);
        Assert.IsFalse(page.IsBusy);
        Assert.AreSame(icon, page.IconPicture);
        Assert.AreEqual("fluent:speaker_mute", page.Badge?.Icon, "playing, but held back");

        vm.IsInFront = true;
        vm.ToggleSoundCommand.Execute(null);
        HtmlTabRegistration.ShowActivity(page, vm);
        Assert.AreEqual("fluent:speaker_2", page.Badge?.Icon, "playing, and heard");
        Assert.IsFalse(string.IsNullOrEmpty(page.Badge?.Description), "its words are the tooltip and what a screen reader hears");
    }
}
