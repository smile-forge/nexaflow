using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Assistant;
using Nexaflow.Features.Common;
using Nexaflow.Session.Models;
using Nexaflow.Shell.Controls;
using Nexaflow.Shell.Services;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Shell.Controls;

/// <summary>
/// The reply card builds what it shows the first time it opens: a window opens with the card closed, and pays nothing for a text
/// surface laying out a reply it has not had.
/// </summary>
[TestClass]
[CoversNode("chrome-aibar")]
public class AiReplyCardTests
{
    /// <summary>A bar with no page and no run: the card is only opened and closed here, never asked to answer anything.</summary>
    private sealed class IdleBar : IBarReplyHost
    {
        public WorkspaceRuntime CurrentRuntime => throw new InvalidOperationException("the card is never asked to run a request");
        public Nexaflow.Features.Common.Page? ActiveTab => null;
        public IPageViewModel? ActivePageViewModel => null;
    }

    [TestMethod]
    public void AClosedCard_BuildsNothing_UntilItFirstOpens() => HeadlessShell.Run(() =>
    {
        var reply  = new ShellAIResponseHandler(new BarReply(new AvaloniaUiThread(Dispatcher.UIThread), new IdleBar()));
        var card   = new AiReplyCard { DataContext = reply };
        var window = new Window { Width = 800, Height = 600, Content = card };
        window.Show();

        var whileClosed = card.GetVisualDescendants().OfType<NexaTextSurface>().Count();

        reply.Card.HasContent = true;
        reply.Card.TogglePinCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var onceOpen = card.GetVisualDescendants().OfType<NexaTextSurface>().Count();
        window.Close();

        Assert.AreEqual(0, whileClosed, "a closed card should build no text surface");
        Assert.AreEqual(1, onceOpen, "an open card shows the reply in its text surface");
    });
}
