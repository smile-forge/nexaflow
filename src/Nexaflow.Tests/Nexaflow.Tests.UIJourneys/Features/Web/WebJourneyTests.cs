using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using FlaUI.Core.AutomationElements;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Nexaflow.Tests.Features.Web.UI;

/// <summary>
/// The one UI journey for the Web tab, driven the way a user drives it: open a local page, <b>follow a link on it</b>, walk back
/// and forward through the history that creates, go back to a page the address bar offers from the history, open a pop-up by
/// script — which opens as a tab still reachable from its page, and closes its tab by closing itself — type an address, put the
/// caret back with Ctrl+L from inside the page, take a page out of the history and clear it; then open the workspace's home page
/// with <c>/web</c>, come back to the first tab and find it as it was left, and type an address into the AI bar to open it.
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
    private const string PopupPage = "popup.html";
    private const string ToolsPage = "tools.html";

    // Distinctive words so UIA lookups can't collide with app chrome.
    private const string FirstHeading = "Zeroth Kestrel";
    private const string SecondHeading = "Marbled Quokka";
    private const string HomeHeading = "Speckled Axolotl";
    private const string LinkText = "Onward to page two";
    private const string PopupHeading = "Banded Pangolin";
    private const string PopupButton = "Open the pop-up by script";
    private const string CloseButton = "Shut this window";
    private const string OpenerHeld = "Opener held";
    private const string ToolsHeading = "Painted Tapir";
    private const string FoundWord = "Ocelot";
    private const string DownloadLink = "Save the notes";
    private const string DownloadName = "notes.txt";
    private const string SoundButton = "Make a sound";
    private const string FullScreenButton = "Fill the screen";
    private const string BehindLink = "Open the second page behind";

    /// <summary>A site whose certificate has expired, kept up for testing browsers.</summary>
    private const string ExpiredSite = "https://expired.badssl.com/";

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
            $"<p><a href=\"{SecondPage}\">{LinkText}</a></p>" +
            $"<p><button onclick=\"window.open('{PopupPage}')\">{PopupButton}</button></p></body></html>");

        // A window opened by script, as a sign-in pop-up is: it says whether it can reach the page that opened it, and closes itself.
        File.WriteAllText(Path.Combine(_folder, PopupPage),
            $"<html><head><title>Popup</title></head><body><h1>{PopupHeading}</h1><p id=\"opener\"></p>" +
            $"<p><button onclick=\"window.close()\">{CloseButton}</button></p>" +
            $"<script>document.getElementById('opener').textContent = window.opener ? '{OpenerHeld}' : 'No opener';</script></body></html>");

        File.WriteAllText(Path.Combine(_folder, SecondPage),
            $"<html><head><title>Second</title></head><body><h1>{SecondHeading}</h1></body></html>");

        File.WriteAllText(Path.Combine(_folder, HomePage),
            $"<html><head><title>Home</title></head><body><h1>{HomeHeading}</h1></body></html>");

        // A word three times over in three cases, for find; and a link that downloads a file rather than going to it.
        File.WriteAllText(Path.Combine(_folder, ToolsPage),
            $"<html><head><title>Tools</title></head><body><h1>{ToolsHeading}</h1>" +
            $"<p>{FoundWord}, {FoundWord.ToLowerInvariant()}, {FoundWord.ToUpperInvariant()}.</p>" +
            $"<p><a download=\"{DownloadName}\" href=\"data:text/plain,Hello\">{DownloadLink}</a></p>" +
            // A quiet tone begun by a click, as a page's sound is; and the page asking for full screen, as a video's button does.
            "<p><button onclick=\"const c=new AudioContext();const o=c.createOscillator();const g=c.createGain();g.gain.value=0.01;" +
            $"o.connect(g);g.connect(c.destination);o.start();\">{SoundButton}</button></p>" +
            $"<p><button onclick=\"document.documentElement.requestFullscreen()\">{FullScreenButton}</button></p>" +
            $"<p><a href=\"{SecondPage}\">{BehindLink}</a></p></body></html>");

        return _folder;
    }

    /// <summary>Where the workspace's downloads go in the journey: a folder of its own, so what lands there is the journey's.</summary>
    private string DownloadFolder() => Path.Combine(PageFolder(), "downloads");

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
              "HomePage": "{{home}}",
              "DownloadFolder": {{System.Text.Json.JsonSerializer.Serialize(DownloadFolder())}}
            }
            """);
    }

    [TestCleanup]
    public void RemoveFolder()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); } catch { }
    }

    /// <summary>The address bar's current text.</summary>
    private string Address() => WaitForId("Web_Address", 8)?.AsTextBox().Text ?? string.Empty;

    /// <summary>Puts the caret in the address bar by clicking it, and types <paramref name="text"/> over what is there.</summary>
    private bool TypeInAddressBar(string text)
    {
        var box = WaitForId("Web_Address", 8);
        if (box is null) return false;
        box.Click();
        Wait.UntilInputIsProcessed();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type(text);
        Wait.UntilInputIsProcessed();
        // The app takes the keys as they come; the box reads the whole text once it has caught up.
        return WaitForFs(() => box.AsTextBox().Text == text, 5);
    }

    /// <summary>A control in the list under the address bar, which is a window of its own.</summary>
    private bool Offered(string automationId) => FindInAppWindows(automationId) is not null;

    /// <summary>Whether the page fills the display: the app's window over it all is up.</summary>
    private bool FullScreenShown() =>
        MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Web_FullScreen")) is not null    // owned, it is listed under its owner
        || Automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(App.ProcessId)).Any(window => window.AutomationId == "Web_FullScreen");

    /// <summary>Waits for the rendered document to show <paramref name="heading"/>. WebView2 exposes the
    /// live document to UIA, so this is the real "what is on screen right now" probe.</summary>
    private bool DocumentShows(string heading, int seconds = 15) => WaitForName(heading, seconds) is not null;

    [TestMethod]
    [TestCategory("UI")]
    [CoversNode("web-toolbar")]
    [CoversNode("web-home-page")]
    [CoversNode("web-browser-kept")]
    [CoversNode("web-address-from-ai-bar")]
    [CoversNode("web-address-bar")]
    [CoversNode("web-history")]
    [CoversNode("web-new-windows")]
    [CoversNode("web-page-tools")]
    [CoversNode("web-keys")]
    [CoversNode("web-security")]
    [CoversNode("web-downloads")]
    [CoversNode("web-url-pin")]
    [CoversNode("win-cux-reopen-tab")]
    [CoversNode("web-sound")]
    [CoversNode("web-tab-activity")]
    [CoversNode("web-full-screen")]
    [CoversNode("web-background-links")]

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
        Check("The breadcrumb shows the page's folder, then its name", () => WaitForFs(() =>
            MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Chrome_BreadcrumbBar")) is { } bar
            && bar.FindFirstDescendant(cf => cf.ByName(SecondPage)) is not null
            && bar.FindAllDescendants().Any(crumb => crumb.Name?.EndsWith(Path.GetFileName(PageFolder()), StringComparison.Ordinal) == true), 5));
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

        // ── The address bar offers the pages visited: Down chooses the first page, Enter goes back to it.
        Check("Typing in the address bar offers the pages visited", () =>
            TypeInAddressBar("first") && WaitFor(() => FindInAppWindows("Web_Suggestions"), 5) is not null && Offered("Web_SuggestionRemove"));
        PressKey(VirtualKeyShort.DOWN);
        PressKey(VirtualKeyShort.RETURN);
        Check("Enter went to the page chosen", () => DocumentShows(FirstHeading) && Address().Contains(FirstPage, StringComparison.OrdinalIgnoreCase));

        // ── A window opened by script opens as a Web tab, still reachable from the page that opened it, and closing itself closes the tab.
        var opens = WaitForName(PopupButton, 10);
        Assert.IsNotNull(opens, "The first page's pop-up button was not reachable in the document.");
        opens!.Click();
        Check("The pop-up opened in a Web tab of its own", () => DocumentShows(PopupHeading) && CountOf("TabItem_Html") == 2);
        Check("The page that opened it still holds it", () => WaitForName(OpenerHeld, 10) is not null);
        var shuts = WaitForName(CloseButton, 10);
        Assert.IsNotNull(shuts, "The pop-up's close button was not reachable in the document.");
        shuts!.Click();
        Check("The pop-up closing its window closed its tab", () => WaitForFs(() => CountOf("TabItem_Html") == 1, 10));
        Check("Leaving the page that opened it", () => DocumentShows(FirstHeading));

        // ── An address typed — here a page's path on this PC — is gone to.
        Check("An address typed in the address bar is gone to", () => TypeInAddressBar(Path.Combine(PageFolder(), SecondPage)));
        PressKey(VirtualKeyShort.RETURN);
        Check("Enter went to the address typed", () => DocumentShows(SecondHeading) && Address().Contains(SecondPage, StringComparison.OrdinalIgnoreCase));

        // ── Ctrl+L in the page puts the caret in the address bar; a page offered can be taken out of the history, and the history cleared.
        WaitForName(SecondHeading, 5)?.Click();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_L);
        Keyboard.Type("second");
        Wait.UntilInputIsProcessed();
        Check("Ctrl+L in the page put the caret in the address bar", () => WaitForFs(() => Address() == "second", 5));
        Check("The page offered is taken out of the history by its button", () =>
        {
            var remove = WaitFor(() => FindInAppWindows("Web_SuggestionRemove"), 5);
            if (remove is null) return false;
            remove.Click();
            return WaitForFs(() => !Offered("Web_SuggestionRemove"), 5);
        });
        PressKey(VirtualKeyShort.ESCAPE);
        Check("Escape put the page's address back", () => Address().Contains(SecondPage, StringComparison.OrdinalIgnoreCase));
        Check("The whole history is cleared from the list", () =>
        {
            if (!TypeInAddressBar("first")) return false;
            var clear = WaitFor(() => FindInAppWindows("Web_ClearHistory"), 5);
            if (clear is null) return false;
            clear.Click();
            return WaitForFs(() => !Offered("Web_SuggestionRemove") && !Offered("Web_ClearHistory"), 5);
        });
        PressKey(VirtualKeyShort.ESCAPE);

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

        // ── The tools page, in that tab: a word to find, a link that downloads.
        Check("The tools page is typed in", () => TypeInAddressBar(Path.Combine(PageFolder(), ToolsPage)));
        PressKey(VirtualKeyShort.RETURN);
        Check("The tools page rendered", () => DocumentShows(ToolsHeading));

        // ── The padlock: a page on this PC says nothing crossed a network; and it is no link to pin.
        CheckInvoke("The padlock says how the page came", "Web_Security");
        Check("What it says is shown", () => WaitFor(() => FindInAppWindows("Web_SecurityDetails"), 5) is not null);
        PressKey(VirtualKeyShort.ESCAPE);
        Check("A file on this PC is not pinned as a link", () => WaitForId("Web_Pin", 5)?.IsEnabled == false);
        Check("Print is offered", () => CheckPresent("Print", "Web_Print")?.IsEnabled == true);

        // ── Find, from inside the page: Ctrl+F there opens the bar with the caret in it.
        WaitForName(ToolsHeading, 5)?.Click();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_F);
        Wait.UntilInputIsProcessed();
        Check("Ctrl+F in the page opened the find bar", () => WaitForId("Web_FindText", 5) is not null);
        Keyboard.Type(FoundWord);
        Wait.UntilInputIsProcessed();
        Check("What is typed is found, every case of it", () => WaitForFs(() => WaitForId("Web_FindCount", 2)?.Name == "1 of 3", 8));
        CheckDoes("Next steps on", "Web_FindNext", () => WaitForFs(() => WaitForId("Web_FindCount", 2)?.Name == "2 of 3", 5));
        CheckDoes("Previous steps back", "Web_FindPrevious", () => WaitForFs(() => WaitForId("Web_FindCount", 2)?.Name == "1 of 3", 5));
        CheckDoes("Match case narrows it", "Web_FindMatchCase", () => WaitForFs(() => WaitForId("Web_FindCount", 2)?.Name == "1 of 1", 5));
        CheckDoes("Close takes the bar away", "Web_FindClose", () => WaitForId("Web_FindText", 2) is null);

        // ── Zoom: a preset picked from the chip has to land, then the default is put back.
        CheckInvoke("Zoom label (opens the preset popup)", "Web_ZoomLabel");
        Check("Zoom popup opens", () => WaitForId("Web_Zoom100", 3) is not null);
        CheckDoes("Zoom 120% applies", "Web_Zoom120", () => ZoomLabelReads("Web", "120%"));
        CheckInvoke("Zoom label (reopen)", "Web_ZoomLabel");
        CheckDoes("Zoom 100% restores the default", "Web_Zoom100", () => ZoomLabelReads("Web", "100%"));

        // ── A download goes straight to the workspace's download folder, and is listed.
        Check("The download link is followed", () =>
        {
            var save = WaitForName(DownloadLink, 10);
            save?.Click();
            return save is not null;
        });
        Check("The file came to the download folder", () => WaitForFs(() => File.Exists(Path.Combine(DownloadFolder(), DownloadName)), 15));
        Check("The toolbar offers the downloads", () => WaitForId("Web_Downloads", 5) is not null);
        CheckInvoke("Downloads", "Web_Downloads");
        Check("The download is listed, to open or show in its folder", () =>
            WaitFor(() => FindInAppWindows("Web_DownloadList"), 5) is not null && Offered("Web_DownloadOpen") && Offered("Web_DownloadFolder"));
        Check("One that has come offers no cancel", () => !Offered("Web_DownloadCancel"));
        Check("Clearing the finished empties the list, and the file stays", () =>
        {
            var clear = FindInAppWindows("Web_DownloadsClear");
            if (clear is null) return false;
            clear.Click();
            return WaitForFs(() => !Offered("Web_DownloadOpen"), 5) && File.Exists(Path.Combine(DownloadFolder(), DownloadName));
        });
        PressKey(VirtualKeyShort.ESCAPE);

        // ── Sound: a page is held back until let be, and its tab says which.
        Check("A page starts with its sound held back", () => WaitForId("Web_Sound", 5)?.Name?.Contains("Unmute", StringComparison.OrdinalIgnoreCase) == true);
        Check("Its sound begins", () =>
        {
            var play = WaitForName(SoundButton, 10);
            play?.Click();
            return play is not null;
        });
        Check("The tab says its sound is held back", () => WaitForFs(() => WaitForId("TabBadge_Html", 2)?.Name == "Sound muted", 10));
        CheckDoes("Unmuting lets it be heard", "Web_Sound", () => WaitForFs(() => WaitForId("TabBadge_Html", 2)?.Name == "Playing sound", 5));
        CheckDoes("Muting holds it back again", "Web_Sound", () => WaitForFs(() => WaitForId("TabBadge_Html", 2)?.Name == "Sound muted", 5));

        // ── Full screen: the page's own request fills the display; Escape brings it back to its tab.
        Check("The page asks for full screen", () =>
        {
            var fill = WaitForName(FullScreenButton, 10);
            fill?.Click();
            return fill is not null;
        });
        Check("It fills the display", () => WaitForFs(FullScreenShown, 8));
        PressKey(VirtualKeyShort.ESCAPE);
        Check("Escape brings it back to its tab", () => WaitForFs(() => !FullScreenShown(), 8) && DocumentShows(ToolsHeading));

        // ── The browser ending: the page says so, and Reload brings it back.
        foreach (var browser in System.Diagnostics.Process.GetProcessesByName("msedgewebview2"))
        {
            try { browser.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        }
        Check("The page that stopped is replaced by the panel saying so", () => WaitForId("Web_CrashedHeading", 15) is not null);
        CheckDoes("Reload brings the page back", "Web_CrashedReload", () => DocumentShows(ToolsHeading, 20));

        // ── The window's keys, pressed in the page: a new tab, closed, and reopened.
        var tabs = CountOf("TabItem_Html");
        WaitForName(ToolsHeading, 5)?.Click();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_T);
        Check("Ctrl+T in the page opened a new Web tab", () => WaitForFs(() => CountOf("TabItem_Html") == tabs + 1, 10));
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_W);
        Check("Ctrl+W closed it", () => WaitForFs(() => CountOf("TabItem_Html") == tabs, 10));
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT, VirtualKeyShort.KEY_T);
        Check("Ctrl+Shift+T reopened it", () => WaitForFs(() => CountOf("TabItem_Html") == tabs + 1, 10));
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_W);
        Check("And it closes again", () => WaitForFs(() => CountOf("TabItem_Html") == tabs, 10));

        // ── Ctrl+click: the link opens in a tab behind this one, which stays in front.
        Check("A link Ctrl+clicked opens in a tab behind", () =>
        {
            var link = WaitForName(BehindLink, 10);
            if (link is null) return false;
            Keyboard.Press(VirtualKeyShort.CONTROL);
            try { link.Click(); }
            finally { Keyboard.Release(VirtualKeyShort.CONTROL); }
            return WaitForFs(() => CountOf("TabItem_Html") == tabs + 1, 10);
        });
        Check("And the page in front is still the one clicked in", () => DocumentShows(ToolsHeading, 5) && Address().Contains(ToolsPage, StringComparison.OrdinalIgnoreCase));


        // ── A site whose certificate failed: the panel stands in for it; back, or on to it anyway.
        Check("A site with an expired certificate is typed in", () => TypeInAddressBar(ExpiredSite));
        PressKey(VirtualKeyShort.RETURN);
        Check("The certificate panel stands in for the page", () => WaitForId("Web_CertificateHeading", 20) is not null);
        CheckDoes("Go back leaves the site", "Web_CertificateBack", () => WaitForFs(() => WaitForId("Web_CertificateHeading", 1) is null, 10));
        Check("The site is typed in again", () => TypeInAddressBar(ExpiredSite));
        PressKey(VirtualKeyShort.RETURN);
        Check("The panel is back", () => WaitForId("Web_CertificateHeading", 20) is not null);
        CheckDoes("Continue anyway goes on to the site", "Web_CertificateContinue",
                  () => WaitForFs(() => WaitForId("Web_CertificateHeading", 1) is null && Address().Contains("expired.badssl.com"), 20));

        AssertJourney();
    }
}
