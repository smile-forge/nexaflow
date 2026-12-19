using System.Text.Json.Nodes;

using Nexaflow.Assistant.ShellAi;
using Nexaflow.Features.Common;
using Nexaflow.Tests.Fixtures;

using NSubstitute;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>close_page closes the tab the user is on, as its close button does — never one holding edits not saved yet.</summary>
[TestClass]
[CoversNode("chat-interface")]
public class ClosePageToolTests
{
    private static (IShellServices Shell, Page Tab, IEditedPage Edited) OneTab()
    {
        var model = Substitute.For<IPageViewModel, IEditedPage>();
        var tab = new Page { ViewModelFactory = () => model };
        tab.GetOrCreateViewModel();
        var shell = Substitute.For<IShellServices>();
        shell.GetOpenTabs().Returns([tab]);
        shell.When(s => s.CloseTab(tab)).Do(_ => shell.GetOpenTabs().Returns([]));
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call =>
        {
            call.Arg<Action>()();
            return Task.CompletedTask;
        });
        return (shell, tab, (IEditedPage)model);
    }

    [TestMethod]
    public async Task ThePageTheUserIsOn_IsClosed_OnceNothingInItWaitsToBeSaved()
    {
        var (shell, tab, edited) = OneTab();
        edited.HoldsUnsavedEdits.Returns(true);
        var tool = new ClosePageTool(shell, tab.ViewModel);

        var refused = await tool.InvokeAsync(new JsonObject(), CancellationToken.None);

        Assert.IsFalse(refused.Success, refused.ModelText);
        StringAssert.Contains(refused.ModelText, "not saved");
        shell.DidNotReceive().CloseTab(Arg.Any<Page>());

        edited.HoldsUnsavedEdits.Returns(false);
        var closed = await tool.InvokeAsync(new JsonObject(), CancellationToken.None);

        Assert.IsTrue(closed.Success, closed.ModelText);
        shell.Received(1).CloseTab(tab);
    }

    [TestMethod]
    public async Task AskedFromNoPage_OrOneClosedSince_NothingIsClosed()
    {
        var (shell, _, _) = OneTab();
        var elsewhere = Substitute.For<IPageViewModel>();

        Assert.IsFalse((await new ClosePageTool(shell, null).InvokeAsync(new JsonObject(), CancellationToken.None)).Success);
        Assert.IsFalse((await new ClosePageTool(shell, elsewhere).InvokeAsync(new JsonObject(), CancellationToken.None)).Success);
        shell.DidNotReceive().CloseTab(Arg.Any<Page>());
    }
}
