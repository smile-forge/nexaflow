using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using FlaUI.Core.AutomationElements;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Web.UI;

/// <summary>
/// The one UI journey for the Web tab, driven the way a user drives it: open a local page, <b>follow a link on it</b>, walk back
/// and forward through the history that creates, then open the workspace's home page with <c>/web</c>, come back to the first
/// tab and find it as it was left, and type an address into the AI bar to open it.
/// <para>
/// Every control is asserted by its <em>effect</em>, never by "it was clickable": following the link must change the rendered
/// document and the address bar; Back must return the first page; Forward must return the second; Reload must leave the
/// document still rendered. Back and Forward are also asserted to be <b>disabled</b> at the ends of the history — a navigation
/// button that does nothing when pressed is a defect, not a no-op worth testing. The first tab, switched away from and back to,
/// must still show its page with its history behind it: its browser was kept, not started again.
/// </para>
/// <para>
/// Requires WebView2: without it there is no browser to navigate and the page shows its fallback panel instead, so the test
/// fails rather than quietly downgrading — a machine that cannot run this needs to know. "Open in your default browser" is
/// checked for presence and enablement only; invoking it would launch a real browser on the machine running the test. The
/// address typed into the AI bar is never fetched — the tab it opens shows it in its address bar whether or not it loads.
/// </para>
/// Interactive desktop only — run with <c>--filter "TestCategory=UI"</c>.
/// </summary>
[TestClass]
[CoversNode("web-viewer-ui")]
public class WebJourneyTests : UiJourneyTestBase
{
    private string _folder = string.Empty;

    private const string FirstPage = "first.html";
    private const string SecondPage = "second.html";
    private const string HomePage = "home.html";

    // Distinctive words so UIA lookups can't collide with app chrome.
    private const string FirstHeading = "Zeroth Kestrel";
    private const string SecondHeading = "Marbled Quokka";
    private const string HomeHeading = "Speckled Axolotl";
    private const string LinkText = "Onward to page two";

    /// <summary>An address that is never fetched: the tab it opens shows it whether or not it loads.</summary>
    private const string TypedAddress = "https://example.invalid/journey";

    /// <summary>Two self-contained pages, the first linking to the second — the history the journey needs — and a home page.</summary>
    private string PageFolder()
    {
        if (_folder.Length > 0) return _folder;

        _folder = Directory.CreateDirectory(
            Path.Combine(TestTemp.Root, "nexaflow-webjourney-" + Guid.NewGuid().ToString("N"))).FullName;

        File.WriteAllText(Path.Combine(_folder, FirstPage),
            $"<html><head><title>First</title></head><body><h1>{FirstHeading}</h1>" +
            $"<p><a href=\"{SecondPage}\">{LinkText}</a></p></body></html>");

        File.WriteAllText(Path.Combine(_folder, SecondPage),
            $"<html><head><title>Second</title></head><body><h1>{SecondHeading}</h1></body></html>");

        File.WriteAllText(Path.Combine(_folder, HomePage),
            $"<html><head><title>Home</title></head><body><h1>{HomeHeading}</h1></body></html>");

        return _folder;
    }

    /// <summary>The journey starts in a Web tab on the first page.</summary>
    protected override string? LaunchTabKind => "Html";

    protected override IReadOnlyDictionary<string, string> LaunchTabParams
        => new Dictionary<string, string> { ["path"] = Path.Combine(PageFolder(), FirstPage) };

    /// <summary>The workspace's home page is the local one, so "/web" needs no network.</summary>
    protected override void SeedConfig(string configDir)
    {
        var version = FileVersionInfo.GetVersionInfo(BuiltOutput.App).FileVersion ?? "1.0.0.0";
        var web = Path.Combine(configDir, "Contexts", "Default", "web");
        Directory.CreateDirectory(web);
        var home = new Uri(Path.Combine(PageFolder(), HomePage)).AbsoluteUri;
        File.WriteAllText(Path.Combine(web, $"config_{version}.json"), $$"""
            {
              "ConfigName": "web",
              "FriendlyName": "Web",
              "HomePage": "{{home}}"
            }
            """);
    }

    [TestCleanup]
    public void RemoveFolder()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); } catch { }
    }

    /// <summary>The address bar's current text (a TextBlock, so UIA exposes it as the element's Name).</summary>
    private string Address() => WaitForId("Web_Address", 8)?.Name ?? string.Empty;

    /// <summary>Waits for the rendered document to show <paramref name="heading"/>. WebView2 exposes the
    /// live document to UIA, so this is the real "what is on screen right now" probe.</summary>
    private bool DocumentShows(string heading, int seconds = 15) => WaitForName(heading, seconds) is not null;

    [TestMethod]
    [TestCategory("UI")]
    [CoversNode("web-toolbar")]
    [CoversNode("web-home-page")]
    [CoversNode("web-browser-kept")]
    [CoversNode("web-address-from-ai-bar")]
    public void Web_UserNavigatesForwardAndBack_ThroughRealHistory()
    {
        var view = WaitForId("Web_View", 15);
        Assert.IsNotNull(view, "The Web view did not open on the page it was launched with.");

        Assert.IsNull(MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Web_FallbackPanel")),
            "WebView2 could not start on this machine, so the navigation journey cannot run. "
            + "Install the Edge WebView2 runtime.");
        Check("No offer of the default browser in place of the page while the browser runs",
              () => !Exists("Web_FallbackOpenExternal") && !Exists("Web_FallbackInstallRuntime"));

        Assert.IsTrue(DocumentShows(FirstHeading), $"The first page never rendered ('{FirstHeading}' not found).");
        StringAssert.Contains(Address(), FirstPage, "The address bar does not show the opened page.");

        // ── At the start of history, there is nowhere to go: both must be disabled.
        Check("Back is disabled with no history", () => WaitForId("Web_Back", 5)?.IsEnabled == false);
        Check("Forward is disabled with no history", () => WaitForId("Web_Forward", 5)?.IsEnabled == false);

        // ── Follow the link in the page, as a user would. WebView2 surfaces the anchor to UIA.
        var link = WaitForName(LinkText, 10);
        Assert.IsNotNull(link, "The link on the first page was not reachable in the document.");
        link!.Click();

        Check("Following the link rendered the second page", () => DocumentShows(SecondHeading));
        Check("Following the link updated the address bar", () => Address().Contains(SecondPage, StringComparison.OrdinalIgnoreCase));
        Check("Back became available once there was history", () => WaitForId("Web_Back", 8)?.IsEnabled == true);

        // ── Back: must actually return to the first page.
        CheckDoes("Back", "Web_Back", () => DocumentShows(FirstHeading), seconds: 8);
        Check("Back restored the first page's address", () => Address().Contains(FirstPage, StringComparison.OrdinalIgnoreCase));
        Check("Forward became available after going back", () => WaitForId("Web_Forward", 8)?.IsEnabled == true);

        // ── Forward: must actually return to the second page.
        CheckDoes("Forward", "Web_Forward", () => DocumentShows(SecondHeading), seconds: 8);
        Check("Forward restored the second page's address", () => Address().Contains(SecondPage, StringComparison.OrdinalIgnoreCase));

        // ── Reload: the same document must come back, and the toolbar must survive it.
        CheckDoes("Reload", "Web_Reload", () => DocumentShows(SecondHeading), seconds: 8);
        Check("View survived reload", () => WaitForId("Web_View", 8) is not null);

        // ── Present and enabled only: invoking this launches the machine's real browser.
        var external = CheckPresent("Open in default browser", "Web_OpenExternal");
        Check("Open in default browser is enabled for a real page", () => external?.IsEnabled == true);

        // ── "/web": a second Web tab, on the workspace's home page.
        Check("/web is taken by the AI bar", () => AskTheAiBar("/web"));
        Check("/web opened the home page in a tab of its own",
              () => DocumentShows(HomeHeading) && CountOf("TabItem_Html") == 2);

        // ── Back to the first tab: its browser was kept, page and history, while another tab was in front.
        Check("The first Web tab is brought back", () =>
        {
            // Found by its title — the second page's, where it was left — not by its place: a new tab may open beside it either side.
            var first = MainWindow.FindAllDescendants(cf => cf.ByAutomationId("TabItem_Html"))
                .FirstOrDefault(tab => tab.FindFirstDescendant(cf => cf.ByName("Second")) is not null);
            if (first is null) return false;
            first.Click();
            return DocumentShows(SecondHeading);
        });
        Check("It is still on the page it was left on", () => Address().Contains(SecondPage, StringComparison.OrdinalIgnoreCase));
        Check("With its history behind it", () => WaitForId("Web_Back", 8)?.IsEnabled == true);

        // ── An address typed alone opens in a Web tab, rather than going to the assistant.
        Check("The address is taken by the AI bar", () => AskTheAiBar(TypedAddress));
        Check("It opened in a Web tab of its own", () => CountOf("TabItem_Html") == 3);
        Check("Which shows the address typed", () => Address().Contains("example.invalid", StringComparison.OrdinalIgnoreCase));

        AssertJourney();
    }
}
