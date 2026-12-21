using System;
using System.IO;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The Web tab as a workspace's settings make it, set where a workspace's are — Configure workspace…, then Web — in one launch: /web opens
/// the home page set; words typed in the address bar go to the search address set; with the pages visited no longer remembered, one just
/// visited is not offered back; and a download asks where to save it, in a picker opened on the download folder set, where it then lands.
/// <para>
/// Requires WebView2, as the Web journey does. The search address is never fetched: the address bar shows where the words were sent
/// whether or not it loads.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("web-viewer-ui")]
public class WebSettingsJourneyTests : WebJourney
{
    private const string HomePage = "home.html";
    private const string VisitedPage = "visited.html";
    private const string DownloadPage = "download.html";

    // Distinctive words, so a lookup by name cannot land on the app's own chrome.
    private const string HomeHeading = "Spotted Caracal";
    private const string VisitedHeading = "Striped Okapi";
    private const string DownloadHeading = "Ringed Numbat";
    private const string DownloadLink = "Save the list";
    private const string DownloadName = "list.txt";

    /// <summary>Where words typed in the address bar are sent: a host that never answers, so nothing leaves the machine.</summary>
    private const string SearchAddress = "https://example.invalid/find?q=%s";
    private const string SearchedFor = "banded mongoose";

    private string _folder = string.Empty;

    /// <summary>The journey's pages: a home page, one to visit, and one whose link downloads a file.</summary>
    private string Pages()
    {
        if (_folder.Length > 0) return _folder;

        _folder = TestTemp.CreateSubdirectory("ux-web-settings-").FullName;
        Directory.CreateDirectory(Downloads());
        File.WriteAllText(Path.Combine(_folder, HomePage),
            $"<html><head><title>Home</title></head><body><h1>{HomeHeading}</h1></body></html>");
        File.WriteAllText(Path.Combine(_folder, VisitedPage),
            $"<html><head><title>Visited</title></head><body><h1>{VisitedHeading}</h1></body></html>");
        File.WriteAllText(Path.Combine(_folder, DownloadPage),
            $"<html><head><title>Download</title></head><body><h1>{DownloadHeading}</h1>" +
            $"<p><a download=\"{DownloadName}\" href=\"data:text/plain,Hello\">{DownloadLink}</a></p></body></html>");
        return _folder;
    }

    /// <summary>The download folder the workspace's settings set.</summary>
    private string Downloads() => Path.Combine(Pages(), "downloads");

    [TestMethod]
    [SecondLaunch(SecondLaunchReason.SecondState, "These start from a workspace whose Web settings are as they come and restart it with the ones they set, where the Web journey seeds its own home page and download folder; together the two would also pass two minutes.")]
    [JourneyCovers("config:WebConfig.HomePage")]
    [JourneyCovers("config:WebConfig.SearchAddress")]
    [JourneyCovers("config:WebConfig.RecordHistory")]
    [JourneyCovers("config:WebConfig.DownloadFolder")]
    [JourneyCovers("config:WebConfig.AskWhereToSave")]
    public void The_Web_tab_goes_home_searches_remembers_and_saves_where_the_workspace_says()
    {
        RunStep("the workspace's settings set the Web tab's home page, search, history and downloads", SetInTheWorkspace);
        RunStep("/web opens the home page set", OpensTheHomePage);
        RunStep("words typed in the address bar go to the search address set", SearchesWhereItSays);
        RunStep("with history off, a page just visited is not offered back", RemembersNothing);
        RunStep("a download asks where to save it, starting in the download folder set", AsksWhereToSave);

        AssertJourney();
    }

    /// <summary>
    /// The Web tab's settings are the workspace's, so they are set in its panel; Apply keeps them, and closing the panel restarts the
    /// workspace with them, in a window that replaces the one the journey holds.
    /// </summary>
    private void SetInTheWorkspace()
    {
        Check("Configure workspace… opens the workspace's settings", () =>
            FromSelectorMenu("Configure workspace") && WaitForId("WorkspacePanel_SectionList", 10) is not null);
        if (WaitForId("WorkspacePanel_SectionList", 1) is not { } sections) return;
        SelectSection(sections, "Web", "cfg_HomePage");

        Check("the home page is set", () => Typed("cfg_HomePage", new Uri(Path.Combine(Pages(), HomePage)).AbsoluteUri));
        Check("the search address is set", () => Typed("cfg_SearchAddress", SearchAddress));
        Check("Remember the pages you visit switches off", () => SetToggle("cfg_RecordHistory", false));
        Check("the download folder is set", () => Typed("cfg_DownloadFolder", Downloads()));
        Check("Ask where to save each download switches on", () => SetToggle("cfg_AskWhereToSave", true));

        CheckInvoke("Apply keeps it", "WorkspacePanel_Apply");
        Check("Close restarts the workspace with it, in a window of its own", () =>
        {
            if (!PressNth("WorkspacePanel_Close", 0)) return false;
            FollowReplacedShellWindow();
            return WaitForId("DirectoryTree", 15) is not null;
        });
    }

    private void OpensTheHomePage()
    {
        Check("/web is taken by the AI bar", () => AskTheAiBar("/web"));
        Check("it opens the home page set", () => DocumentShows(HomeHeading));
    }

    private void SearchesWhereItSays()
    {
        Check("/web opens a Web tab", () => AskTheAiBar("/web") && DocumentShows(HomeHeading));
        Check("words are typed in the address bar", () => TypeInAddressBar(SearchedFor));
        PressKey(VirtualKeyShort.RETURN);
        Check("Enter sends them to the search address set", () =>
            WaitForFs(() => Address().StartsWith("https://example.invalid/find?q=banded", StringComparison.OrdinalIgnoreCase), 10));
    }

    private void RemembersNothing()
    {
        Check("/web opens a Web tab", () => AskTheAiBar("/web") && DocumentShows(HomeHeading));
        Check("a page's address is typed in", () => TypeInAddressBar(Path.Combine(Pages(), VisitedPage)));
        PressKey(VirtualKeyShort.RETURN);
        Check("the page is gone to", () => DocumentShows(VisitedHeading));
        Check("typing its name again offers no page visited", () =>
            TypeInAddressBar("visited") && WaitFor(() => FindInAppWindows("Web_SuggestionRemove"), 3) is null);
        PressKey(VirtualKeyShort.ESCAPE);
    }

    private void AsksWhereToSave()
    {
        var saved = Path.Combine(Downloads(), DownloadName);

        Check("/web opens a Web tab", () => AskTheAiBar("/web") && DocumentShows(HomeHeading));
        Check("the page with a download is typed in", () => TypeInAddressBar(Path.Combine(Pages(), DownloadPage)));
        PressKey(VirtualKeyShort.RETURN);
        Check("the page is gone to", () => DocumentShows(DownloadHeading));
        Check("its download link is followed", () =>
        {
            var link = WaitForName(DownloadLink, 10);
            link?.Click();
            return link is not null;
        });

        Check("the file picker asks where to save it", () => WaitFor(() => FindInAppWindows("FileBrowser_Ok"), 10) is not null);
        Check("nothing is saved before it is answered", () => !File.Exists(saved));
        Check("Save is offered for the name the page gave", () => WaitForFs(() => FindInAppWindows("FileBrowser_Ok")?.IsEnabled == true, 5));
        Check("Save puts it in the download folder set, where the picker opened", () =>
            PressInDialog("FileBrowser_Ok") && WaitForFs(() => File.Exists(saved), 15));

        // A picker left open is modal: it would stand over every step after this one.
        if (FindInAppWindows("FileBrowser_Cancel") is not null) PressInDialog("FileBrowser_Cancel");
    }
}
