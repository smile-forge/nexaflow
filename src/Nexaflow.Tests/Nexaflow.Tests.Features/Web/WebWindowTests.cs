using System;
using System.Collections.Generic;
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
/// A window a page asks for opens as a Web tab beside it, whose page takes the request over — so the page that asked keeps its hold
/// on the window. A request no tab takes, a tab closed before its browser took it and a tab whose browser cannot run all decline
/// it, so the page that asked is never left waiting; a restored tab's stale token opens it on its address; and a page closing the
/// window it was opened as closes its tab. The browser's own side — WebView2 handing the request over — needs a real desktop: the
/// journey drives it.
/// </summary>
[TestClass]
[TestCategory("Unit")]
[CoversNode("web-new-windows")]
public class WebWindowTests
{
    private sealed class Request(string address) : IWebWindowRequest
    {
        public Uri Address { get; } = new(address);
        public int Declined { get; private set; }
        public void Decline() => Declined++;
    }

    private readonly IShellServices _shell = Substitute.For<IShellServices>();
    private HtmlTabRegistration _registration = null!;

    [TestInitialize]
    public void Setup()
    {
        var local = Substitute.For<IWorkspaceLocalData>();
        local.FolderFor(Arg.Any<string>()).Returns(TestTemp.Root);
        _registration = new HtmlTabRegistration(_shell, VirtualFileSystem.Instance, new WebConfig(),
                                                new WebHistory(local, new WebConfig { RecordHistory = false }),
                                                new WebZoomLevels(local), new WebDownloads(new WebConfig(), _shell));
    }

    private (Page Page, HtmlViewModel Model) Open(Dictionary<string, string> pageParams)
    {
        var page = _registration.CreatePageDefinition(pageParams);
        return (page, (HtmlViewModel)page.GetOrCreateViewModel()!);
    }

    /// <summary>The shell making the tab it is asked for, as it does: through the registration, on the parameters given.</summary>
    private Func<Page?> ShellMakesTabs()
    {
        Page? made = null;
        _shell.When(shell => shell.OpenTab(HtmlTabRegistration.StaticPageKind, Arg.Any<Dictionary<string, string>>(), Arg.Any<Page>(), false))
              .Do(call => made = _registration.CreatePageDefinition(call.ArgAt<Dictionary<string, string>>(1)));
        return () => made;
    }

    [TestMethod]
    public void AWindowAPageAsksFor_OpensAsAWebTabBesideIt_WhoseBrowserTakesTheRequestOver()
    {
        var made   = ShellMakesTabs();
        var (page, model) = Open(new() { ["path"] = "https://opener.example/" });
        var request = new Request("https://signin.example/popup");

        model.OpenWindow(request);

        _shell.Received(1).OpenTab(HtmlTabRegistration.StaticPageKind,
            Arg.Is<Dictionary<string, string>>(p => p["path"] == "https://signin.example/popup"), page, false);
        var window = (HtmlViewModel)made()!.GetOrCreateViewModel()!;
        Assert.AreSame(request, window.Opener, "the new tab's page is the window asked for");
        Assert.AreEqual(0, request.Declined);
    }

    [TestMethod]
    public void ARequestNoTabTakes_IsDeclined()
    {
        var (_, model) = Open(new() { ["path"] = "https://opener.example/" });
        var request = new Request("https://popup.example/");

        model.OpenWindow(request);

        Assert.AreEqual(1, request.Declined, "the shell made no tab");
    }

    [TestMethod]
    public void ATabClosedBeforeItsBrowserTookTheRequest_DeclinesIt_AndOneWhoseBrowserCannotRunDoesToo()
    {
        var made = ShellMakesTabs();
        var (_, model) = Open(new() { ["path"] = "https://opener.example/" });

        var closed = new Request("https://closed.example/");
        model.OpenWindow(closed);
        made()!.RaiseClosed();
        Assert.AreEqual(1, closed.Declined);

        var unrunnable = new Request("https://unrunnable.example/");
        model.OpenWindow(unrunnable);
        ((HtmlViewModel)made()!.GetOrCreateViewModel()!).ReportBrowserUnavailable(runtimeMissing: true, "No runtime.");
        Assert.AreEqual(1, unrunnable.Declined);
    }

    [TestMethod]
    public async Task ARestoredTab_CarryingATokenFromAnotherSession_OpensOnItsAddress()
    {
        var (_, model) = Open(new() { ["path"] = "https://restored.example/", [WebWindowRequests.Parameter] = "from-another-session" });
        await model.Loaded;

        Assert.IsNull(model.Opener);
        Assert.AreEqual("https://restored.example/", model.NavigationUri.AbsoluteUri);
    }

    [TestMethod]
    public void APageClosingTheWindowItWasOpenedAs_ClosesItsTab()
    {
        var (page, model) = Open(new() { ["path"] = "https://popup.example/" });

        model.ReportWindowClosing();

        _shell.Received(1).CloseTab(page);
    }

    [TestMethod]
    public void APageWithNothingToOpenATab_DeclinesAWindowRequest()
    {
        var model = new HtmlViewModel("https://alone.example/", VirtualFileSystem.Instance, _shell);
        var request = new Request("https://popup.example/");

        model.OpenWindow(request);

        Assert.AreEqual(1, request.Declined);
    }
}
