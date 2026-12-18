using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexaflow.Features.Common;
using Nexaflow.Features.Web;
using Nexaflow.Tests.Fixtures;
using System.Linq;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// Tab title and breadcrumb derivation from a live URL (<see cref="WebPageChrome"/>). This is the Web
/// viewer's own title/breadcrumb leaf, and it doubles as the worked example for Core's same-tab crumb
/// navigation — hence the two covered nodes.
/// </summary>
[TestClass]
public class WebPageChromeTests
{
    private const string Deep = "https://www.example.com/somedir/anotherdir/source.py?gh=213123123123123sdasd";

    // ── Title ─────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("web-breadcrumbs")]
    [TestCategory("Unit")]
    public void Title_NoPageTitle_UsesWebFormWithLastSegment()
        => Assert.AreEqual("web:/.../source.py", WebPageChrome.Title(Deep, null));

    [TestMethod]
    [CoversNode("web-breadcrumbs")]
    [TestCategory("Unit")]
    public void Title_LongLastSegment_ClippedToTenChars()
        => Assert.AreEqual("web:/.../abcdefghij",
            WebPageChrome.Title("https://x.com/abcdefghijklmnop", null));

    [TestMethod]
    [CoversNode("web-breadcrumbs")]
    [TestCategory("Unit")]
    public void Title_ShortPageTitle_UsedAsIs()
        => Assert.AreEqual("Example", WebPageChrome.Title(Deep, "Example"));

    [TestMethod]
    [CoversNode("web-breadcrumbs")]
    [TestCategory("Unit")]
    public void Title_LongPageTitle_TruncatedToFourteenPlusEllipsis()
        => Assert.AreEqual("ABCDEFGHIJKLMN…",
            WebPageChrome.Title(Deep, "ABCDEFGHIJKLMNOPQRSTUVWXYZ"));

    // ── Breadcrumbs ───────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("web-breadcrumbs")]
    [TestCategory("Unit")]
    public void Crumbs_HostThenPathSegments_QueryStripped()
    {
        var labels = WebPageChrome.Crumbs(Deep, _ => { }).Select(c => c.Label).ToArray();
        CollectionAssert.AreEqual(
            new[] { "www.example.com", "somedir", "anotherdir", "source.py" }, labels);
    }

    [TestMethod]
    [CoversNode("chrome-breadcrumb-navigate")]
    [TestCategory("Unit")]
    public void Crumbs_HostNavigatesToRoot_SegmentToCumulativeUrl()
    {
        string? navigated = null;
        var crumbs = WebPageChrome.Crumbs(Deep, url => navigated = url);

        crumbs[0].Navigate!();
        Assert.AreEqual("https://www.example.com/", navigated);

        crumbs[2].Navigate!();   // "anotherdir"
        Assert.AreEqual("https://www.example.com/somedir/anotherdir", navigated);
    }

    [TestMethod]
    [CoversNode("web-breadcrumbs")]
    [TestCategory("Unit")]
    public void ALocalFile_ShowsItsFolder_ThenItsName_AndAWebPageAfterIt_ItsHostAndPath()
    {
        var page = new Page();

        WebPageChrome.ShowCrumbs(page, new Uri(@"C:\docs\page.html").AbsoluteUri, _ => { });
        CollectionAssert.AreEqual(new[] { @"C:\docs", "page.html" }, page.Breadcrumbs.Select(c => c.Label).ToArray());
        Assert.AreEqual(FileBreadcrumbs.FileSystemPageKind, page.Breadcrumbs[0].TargetPageKind, "the folder opens in a file tab");

        WebPageChrome.ShowCrumbs(page, Deep, _ => { });
        CollectionAssert.AreEqual(new[] { "www.example.com", "somedir", "anotherdir", "source.py" },
                                  page.Breadcrumbs.Select(c => c.Label).ToArray(), "the crumbs are replaced, not added to");
    }
}
