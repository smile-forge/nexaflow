using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Web;
using Nexaflow.Features.Web.Model;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// The workspace's browsing history: the pages its Web tabs load, kept in the workspace's local folder for the next session, offered
/// back best first — what is being typed out, then pages whose words match, the most visited lately first — and gone from the disk
/// when forgotten, cleared or aged out. Only web pages are kept, and nothing while the workspace records no history.
/// </summary>
[TestClass]
[TestCategory("Unit")]
[CoversNode("web-history")]
public class WebHistoryTests
{
    private string _folder = null!;
    private IWorkspaceLocalData _local = null!;
    private DateTimeOffset _now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    [TestInitialize]
    public void Setup()
    {
        _folder = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "nexaflow-webhistory-" + Guid.NewGuid().ToString("N"))).FullName;
        _local  = Substitute.For<IWorkspaceLocalData>();
        _local.FolderFor(Arg.Any<string>()).Returns(call => Path.Combine(_folder, call.Arg<string>()));
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); } catch { }
    }

    private WebHistory History(WebConfig? config = null) => new(_local, config ?? new WebConfig(), () => _now);

    private string FileText() => File.ReadAllText(Path.Combine(_folder, "Web", "history.jsonl"));

    private static WebVisit Page(string address, string title, int visits, int daysAgo, DateTimeOffset now)
        => new(new Uri(address), title, now.AddDays(-daysAgo), visits);

    [TestMethod]
    public async Task APageVisited_IsRememberedByTheNextSession_WithItsVisitsAndItsLatestTitle()
    {
        var history = History();
        await history.RecordVisitAsync(new Uri("https://news.example.com/"), "News");
        await history.RecordVisitAsync(new Uri("https://news.example.com/"), string.Empty);
        await history.RetitleAsync(new Uri("https://news.example.com/"), "News today");
        await history.RecordVisitAsync(new Uri("https://other.example.org/"), "Other");
        await history.WhenWrittenAsync();

        var next = await History().SuggestAsync("news", 8);

        Assert.AreEqual(1, next.Count, "only the page matching what was typed");
        Assert.AreEqual("https://news.example.com/", next[0].Address.AbsoluteUri);
        Assert.AreEqual(2, next[0].Visits, "two visits, one page");
        Assert.AreEqual("News today", next[0].Title, "a visit with no title keeps the one known; a retitle replaces it");
        Assert.AreEqual(_now, next[0].LastVisited);
    }

    [TestMethod]
    public void WhatIsBeingTypedOut_ComesFirst_ThenPagesHoldingTheWords_EachMostVisitedLatelyFirst()
    {
        var pages = new[]
        {
            Page("https://www.example.org/story", "Breaking news tonight", visits: 9, daysAgo: 1, _now),
            Page("https://news.b.example/", "B", visits: 3, daysAgo: 60, _now),
            Page("https://news.a.example/", "A", visits: 1, daysAgo: 1, _now),
            Page("https://weather.example/", "Weather", visits: 50, daysAgo: 1, _now),
        };

        var ranked = WebHistory.Rank(pages, "news", _now, count: 8).Select(page => page.Title).ToArray();

        CollectionAssert.AreEqual(new[] { "A", "B", "Breaking news tonight" }, ranked,
            "the addresses being typed out first, a visit yesterday outweighing three two months ago; then the title's words; never a page that matches nothing");

        Assert.AreEqual("Breaking news tonight", WebHistory.Rank(pages, "example.org/st", _now, 8).Single().Title,
            "an address is matched without its scheme and www.");
        Assert.AreEqual("Breaking news tonight", WebHistory.Rank(pages, "tonight breaking", _now, 8).Single().Title,
            "every word, in any order");
        Assert.AreEqual(2, WebHistory.Rank(pages, "news", _now, count: 2).Count, "no more than asked for");
        Assert.AreEqual(0, WebHistory.Rank(pages, "   ", _now, 8).Count, "nothing typed, nothing offered");
    }

    [TestMethod]
    public async Task WebPagesAndFiles_AreKept_NotTheBrowsersBlankPage_AndNothingWhileTheWorkspaceRecordsNoHistory()
    {
        var history = History();
        await history.RecordVisitAsync(new Uri("file:///C:/pages/local.html"), "Local page");
        await history.RecordVisitAsync(new Uri("about:blank"), string.Empty);
        Assert.AreEqual("Local page", (await history.SuggestAsync("local", 8)).Single().Title, "a file opened in a Web tab is kept, as a browser keeps it");
        Assert.AreEqual(0, (await history.SuggestAsync("blank", 8)).Count, "the browser's own empty page is not");
        await history.WhenWrittenAsync();

        var off = History(new WebConfig { RecordHistory = false });
        await off.ClearAsync();
        await off.RecordVisitAsync(new Uri("https://private.example/"), "Private");
        await off.WhenWrittenAsync();
        Assert.AreEqual(0, (await off.SuggestAsync("private", 8)).Count);
        Assert.IsFalse(File.Exists(Path.Combine(_folder, "Web", "history.jsonl")), "nothing written");
    }

    [TestMethod]
    public async Task APageForgotten_OrTheWholeHistoryCleared_IsGoneFromTheDisk()
    {
        var history = History();
        await history.RecordVisitAsync(new Uri("https://keep.example/"), "Keep");
        await history.RecordVisitAsync(new Uri("https://forget.example/"), "Forget");

        await history.ForgetAsync(new Uri("https://forget.example/"));
        await history.WhenWrittenAsync();
        StringAssert.DoesNotMatch(FileText(), new System.Text.RegularExpressions.Regex("forget\\.example"), "the file is written again without it");
        Assert.AreEqual(0, (await History().SuggestAsync("forget", 8)).Count);
        Assert.AreEqual(1, (await History().SuggestAsync("keep", 8)).Count);

        await history.ClearAsync();
        await history.WhenWrittenAsync();
        Assert.IsFalse(File.Exists(Path.Combine(_folder, "Web", "history.jsonl")), "clearing deletes the file");
        Assert.AreEqual(0, (await History().SuggestAsync("keep", 8)).Count);
    }

    [TestMethod]
    public async Task APageNotVisitedFor90Days_AgesOut_AndAFileOfManyLines_IsWrittenAfreshAsOneAPage()
    {
        var history = History();
        _now = _now.AddDays(-100);
        await history.RecordVisitAsync(new Uri("https://old.example/"), "Old");
        _now = _now.AddDays(100);
        for (var visit = 0; visit < 200; visit++)
            await history.RecordVisitAsync(new Uri("https://daily.example/"), "Daily");
        await history.WhenWrittenAsync();

        var next = History();
        Assert.AreEqual(0, (await next.SuggestAsync("old", 8)).Count, "last visited 100 days ago");
        Assert.AreEqual(200, (await next.SuggestAsync("daily", 8)).Single().Visits);
        await next.WhenWrittenAsync();

        var lines = File.ReadAllLines(Path.Combine(_folder, "Web", "history.jsonl"));
        Assert.AreEqual(1, lines.Length, "one line for the one page left");
        StringAssert.DoesNotMatch(lines[0], new System.Text.RegularExpressions.Regex("old\\.example"));
    }

    [TestMethod]
    public async Task ALineCutShort_IsPassedOver_AndTheRestRead()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "Web"));
        File.WriteAllText(Path.Combine(_folder, "Web", "history.jsonl"),
            "{\"u\":\"https://whole.example/\",\"t\":\"Whole\",\"at\":\"2026-12-17T12:00:00+00:00\",\"n\":1}\n{\"u\":\"https://cut.exa");

        var pages = await History().SuggestAsync("example", 8);

        Assert.AreEqual("Whole", pages.Single().Title);
    }

    [TestMethod]
    [CoversNode("web-address-bar")]
    public async Task ATab_RecordsThePagesItLoads_NotThoseThatFailed_AndTheirTitlesAsTheyArrive()
    {
        var history = History();
        var tab = new HtmlViewModel("https://start.example/", VirtualFileSystem.Instance, Substitute.For<IShellServices>(), history);
        await tab.Loaded;

        tab.ReportNavigationCompleted("https://broken.example/", string.Empty, succeeded: false);
        tab.ReportNavigationCompleted("https://loaded.example/", string.Empty, succeeded: true);
        tab.ReportDocumentTitle("Loaded at last");
        await Until(async () => (await history.SuggestAsync("loaded", 8)).SingleOrDefault()?.Title == "Loaded at last");

        Assert.AreEqual(0, (await history.SuggestAsync("broken", 8)).Count, "a page that never loaded is not history");
    }

    /// <summary>Waits up to ten seconds for <paramref name="condition"/>: a tab records its pages in the background, and suites run side by
    /// side.</summary>
    private static async Task Until(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(10);
        }
        Assert.Fail("the condition was never met");
    }
}
