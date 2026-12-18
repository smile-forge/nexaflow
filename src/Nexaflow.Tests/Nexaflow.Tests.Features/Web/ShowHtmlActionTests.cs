using System.Collections.Generic;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Web.FileActions;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Localization;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// The "Browse" file action that routes an .html / .htm / .url file into a Web tab. No browser is involved —
/// the action's whole job is to ask the shell for an <c>Html</c> page with the right path, so it is asserted
/// against a stub shell.
/// </summary>
[TestClass]
[CoversNode("web-browse-action")]
public class ShowHtmlActionTests
{
    private static (ShowHtmlAction Action, IShellServices Shell) Subject()
    {
        var shell = Substitute.For<IShellServices>();
        return (new ShowHtmlAction(shell), shell);
    }

    private static Dictionary<string, string> Params(string path) => new() { ["path"] = path };

    [TestMethod]
    [TestCategory("Unit")]
    public async Task PerformAction_OpensTheFileInAWebTab()
    {
        var (action, shell) = Subject();

        Assert.IsTrue(await action.PerformActionAsync(@"C:\pages\index.html"));
        shell.Received(1).OpenTab("Html", Arg.Is<Dictionary<string, string>>(p => p["path"] == @"C:\pages\index.html"));
    }

    [TestMethod]
    [TestCategory("Unit")]
    public async Task PerformAction_OnASelection_OpensTheFirstWebFile_AndIgnoresTheRest()
    {
        var (action, shell) = Subject();

        // Single-file action (SupportsMultipleFiles is false): one tab, for the first file it recognises.
        Assert.IsTrue(await action.PerformActionAsync([@"C:\notes.txt", @"C:\site\page.htm", @"C:\other.html"]));
        shell.Received(1).OpenTab("Html", Arg.Any<Dictionary<string, string>>());
        shell.Received(1).OpenTab("Html", Arg.Is<Dictionary<string, string>>(p => p["path"] == @"C:\site\page.htm"));
    }

    [TestMethod]
    [TestCategory("Unit")]
    public async Task PerformAction_OnASelectionWithNothingWebby_OpensNothing_AndReportsFailure()
    {
        var (action, shell) = Subject();

        Assert.IsFalse(await action.PerformActionAsync([@"C:\notes.txt", @"C:\image.png"]));
        shell.DidNotReceive().OpenTab(Arg.Any<string>(), Arg.Any<Dictionary<string, string>>());
    }

    [TestMethod]
    [TestCategory("Unit")]
    public async Task RecognisedExtensions_AreCaseInsensitive_AndIncludeInternetShortcuts()
    {
        var (action, shell) = Subject();

        Assert.IsTrue(await action.PerformActionAsync([@"C:\LINK.URL"]));
        shell.Received(1).OpenTab("Html", Arg.Is<Dictionary<string, string>>(p => p["path"] == @"C:\LINK.URL"));
    }

    [TestMethod]
    [TestCategory("Unit")]
    [DataRow(@"C:\page.xhtml")]
    [DataRow(@"C:\page.shtml")]
    public async Task EveryKindOfPageTheFileMapSendsHere_Opens(string path)
    {
        var (action, shell) = Subject();

        Assert.IsTrue(await action.PerformActionAsync([path]));
        shell.Received(1).OpenTab("Html", Arg.Is<Dictionary<string, string>>(p => p["path"] == path));
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void ActionMetadata_MarksItANonDestructiveViewerForHtml()
    {
        var (action, _) = Subject();

        Assert.AreEqual(Str.Get("Web.Action.AsWebPage"), action.DisplayName);
        Assert.AreEqual("/text/html", action.ExperienceId);
        Assert.AreEqual(ShowHtmlAction.StaticExperienceId, action.ExperienceId, "the static and instance ids must agree");
        Assert.IsTrue(action.OpensViewer);
        Assert.IsFalse(action.IsDestructive);
        Assert.IsFalse(action.SupportsMultipleFiles);
    }
}
