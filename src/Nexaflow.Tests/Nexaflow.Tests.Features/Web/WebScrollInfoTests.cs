using System.Globalization;
using System.Threading;
using Nexaflow.Features.Web.Model;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// How far down a page is, as the assistant is told it with each picture: read from the page's answer, said as how much of the
/// page shows and which way there is more, and the scroll itself written so a decimal comma never reaches the script.
/// </summary>
[TestClass]
[TestCategory("Unit")]
[CoversNode("web-viewer-ai-act")]
public class WebScrollInfoTests
{
    [TestMethod]
    public void ThePagesAnswer_IsRead_AndAnythingElse_IsNoAnswer()
    {
        Assert.AreEqual(new WebScrollInfo(1200, 5016, 700), WebScrollInfo.Parse("""{"h":5016,"v":700,"y":1200}"""));

        Assert.IsNull(WebScrollInfo.Parse(null), "the page not loaded");
        Assert.IsNull(WebScrollInfo.Parse("null"), "script blocked");
        Assert.IsNull(WebScrollInfo.Parse("""{"y":1}"""), "half an answer");
        Assert.IsNull(WebScrollInfo.Parse("not json"));
    }

    [TestMethod]
    public void APageThatFits_SaysSo()
        => Assert.AreEqual("The whole page fits in this view.", new WebScrollInfo(0, 600, 700).Describe());

    [TestMethod]
    public void APageTallerThanTheView_SaysHowMuchShows_AndWhichWayThereIsMore()
    {
        var top = new WebScrollInfo(0, 3000, 1000).Describe();
        StringAssert.Contains(top, "0–33%");
        StringAssert.Contains(top, "scroll down");
        Assert.IsFalse(top.Contains("scroll up"), "nothing above the top");

        var middle = new WebScrollInfo(1000, 3000, 1000).Describe();
        StringAssert.Contains(middle, "scroll down");
        StringAssert.Contains(middle, "scroll up");

        var bottom = new WebScrollInfo(2000, 3000, 1000).Describe();
        Assert.IsFalse(bottom.Contains("scroll down"), "the end of the page reached");
        StringAssert.Contains(bottom, "scroll up");
    }

    [TestMethod]
    public void APageWithNoHeight_SaysNothing()
        => Assert.AreEqual(string.Empty, new WebScrollInfo(0, 0, 0).Describe());

    [TestMethod]
    public void TheScrollScript_WritesItsFraction_TheWayScriptReadsNumbers()
    {
        var was = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            StringAssert.Contains(WebScrollInfo.ScrollScript(-0.75), "(-0.75)", "a French reader's comma would be a syntax error in the page");
        }
        finally { Thread.CurrentThread.CurrentCulture = was; }
    }
}
