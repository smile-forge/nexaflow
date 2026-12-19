using System.Linq;
using Nexaflow.Features.Common;
using Nexaflow.Features.Web;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// The workspace's home page: Google until it is changed in Configure, gone to by a Web tab given no address, and listed in the
/// page catalog as "Web" on it — the entry "/web" in the AI bar opens, by its title.
/// </summary>
[TestClass]
[TestCategory("Unit")]
[CoversNode("web-home-page")]
public class WebHomePageTests
{
    private static HtmlTabRegistration Registration(WebConfig config)
        => new(Substitute.For<IShellServices>(), VirtualFileSystem.Instance, config,
               new Nexaflow.Features.Web.Model.WebHistory(Substitute.For<IWorkspaceLocalData>(), config),
               new Nexaflow.Features.Web.Model.WebZoomLevels(Substitute.For<IWorkspaceLocalData>()),
               new Nexaflow.Features.Web.ViewModels.WebDownloads(config, Substitute.For<IShellServices>()));

    [TestMethod]
    public void AWorkspaceStartsOnGoogle_AndItsSettingIsAWorkspaces()
    {
        var config = new WebConfig();

        Assert.AreEqual("https://www.google.com/", config.HomePageAddress().AbsoluteUri);
        Assert.IsTrue(typeof(WebConfig).IsDefined(typeof(WorkspaceScopedConfigAttribute), inherit: false),
            "set per workspace, in its Configure page, not in global Options");
    }

    [TestMethod]
    public void AHomePageSet_IsGoneTo_AndOneThatIsNoAddress_FallsBackToGoogle()
    {
        Assert.AreEqual("https://intranet.example/", new WebConfig { HomePage = " https://intranet.example/ " }.HomePageAddress().AbsoluteUri);
        Assert.IsTrue(new WebConfig { HomePage = "file:///C:/start.html" }.HomePageAddress().IsFile, "a local start page");

        Assert.AreEqual(WebConfig.DefaultHomePage, new WebConfig { HomePage = "not an address" }.HomePageAddress().AbsoluteUri);
        Assert.AreEqual(WebConfig.DefaultHomePage, new WebConfig { HomePage = "javascript:alert(1)" }.HomePageAddress().AbsoluteUri);
    }

    [TestMethod]
    public void TheCatalogLists_OneWebPage_OnTheHomePage_SoSlashWebFindsIt()
    {
        var registration = Registration(new WebConfig { HomePage = "https://start.example/" });

        Assert.IsTrue(registration.CanBeContextItem, "openable with nothing given");
        var listed = registration.CreatePageDefinitions().Single();

        Assert.AreEqual(Str.Get("Web.Page.Title"), listed.Title, "\"/web\" is matched against this title");
        Assert.AreEqual("https://start.example/", listed.PageParams?["path"], "and opens the home page");
    }

    [TestMethod]
    public void AWebTabGivenNoAddress_OpensOnTheHomePage()
    {
        var registration = Registration(new WebConfig { HomePage = "https://start.example/" });

        Assert.IsFalse(registration.Parameters.Single(p => p.Name == "path").Required, "an address is optional");
        Assert.AreEqual("start.example", registration.CreatePageDefinition().Breadcrumbs.First().Label, "its breadcrumb starts at the home page's host");
    }
}
