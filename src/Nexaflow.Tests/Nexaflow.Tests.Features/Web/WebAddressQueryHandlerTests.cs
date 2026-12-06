using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Web;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// An address typed alone in the AI bar opens a Web tab rather than going to the assistant: claimed outright — so the bar runs
/// it without asking the model — only when the whole input is an <c>http(s)://</c> address, and opened silently, the tab being
/// the answer.
/// </summary>
[TestClass]
[TestCategory("Unit")]
[CoversNode("web-address-from-ai-bar")]
public class WebAddressQueryHandlerTests
{
    private static (WebAddressQueryHandler Handler, IShellServices Shell) Subject()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call =>
        {
            call.Arg<Action>()();
            return Task.CompletedTask;
        });
        return (new WebAddressQueryHandler(shell), shell);
    }

    [TestMethod]
    public void AnAddressAlone_IsClaimedOutright_AndAnythingElse_NotAtAll()
    {
        var (handler, _) = Subject();

        Assert.AreEqual(1f, handler.CanProcess("https://example.com/docs", prefixed: false), "a clear winner: the model is not asked");
        Assert.AreEqual(0f, handler.CanProcess("www.example.com", prefixed: false));
        Assert.AreEqual(0f, handler.CanProcess("summarise https://example.com", prefixed: false));
        Assert.IsNull(((IQueryHandler)handler).Symbol, "no prefix: the address is typed as it is");
    }

    [TestMethod]
    public async Task ItOpensTheAddressInAWebTab_AndSaysNothing()
    {
        var (handler, shell) = Subject();

        var reply = await handler.ProcessAsync(" https://example.com/read ", prefixed: false);

        Assert.IsNull(reply, "the tab is the answer");
        shell.Received(1).OpenTab(HtmlTabRegistration.StaticPageKind,
            Arg.Is<Dictionary<string, string>>(p => p["path"] == "https://example.com/read"));
    }

    [TestMethod]
    public async Task WordsThatReachItAnyway_OpenNothing()
    {
        var (handler, shell) = Subject();

        Assert.IsNull(await handler.ProcessAsync("what is this", prefixed: false));
        shell.DidNotReceive().OpenTab(Arg.Any<string>(), Arg.Any<Dictionary<string, string>>());
    }
}
