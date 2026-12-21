using Avalonia.Controls;
using Nexaflow.Localization;
using Nexaflow.Shell.Controls;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Controls;

/// <summary>While a workspace's AI is still connecting — its first window drew first — the AI bar's dot says so before anything else.</summary>
[TestClass]
[CoversNode("aibar-status-dot")]
public class AiStatusDotTests
{
    [TestMethod]
    public void WhileTheAiStarts_TheDotSaysSo_AboveBeingBusyOrWarned() => HeadlessShell.Run(() =>
    {
        var dot = new AiStatusDot { IsBusy = true, Warning = "out of reach", IsStarting = true };

        Assert.IsTrue(dot.Classes.Contains(":starting"));
        Assert.IsFalse(dot.Classes.Contains(":busy") || dot.Classes.Contains(":warning"));
        Assert.AreEqual(Str.Get("Shell.AiBar.Status.Starting"), ToolTip.GetTip(dot));

        dot.IsStarting = false;

        Assert.IsFalse(dot.Classes.Contains(":starting"));
        Assert.IsTrue(dot.Classes.Contains(":busy"), "once started, what it was doing shows");
    });
}
