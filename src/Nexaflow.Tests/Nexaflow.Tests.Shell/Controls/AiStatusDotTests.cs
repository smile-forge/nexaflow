using Avalonia.Automation.Peers;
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

    [TestMethod]
    public void WhateverItsState_AScreenReaderIsToldWhatTheTooltipSays() => HeadlessShell.Run(() =>
    {
        (AiStatusDot Dot, string Says)[] states =
        [
            (new AiStatusDot(),                              Str.Get("Shell.AiBar.Status.Ready")),
            (new AiStatusDot { IsStarting = true },          Str.Get("Shell.AiBar.Status.Starting")),
            (new AiStatusDot { IsBusy = true },              Str.Get("Shell.AiBar.Status.Busy")),
            (new AiStatusDot { HandlerSymbol = ">" },        Str.Format("Shell.AiBar.Status.HandlerFormat", ">")),
            (new AiStatusDot { Warning = "out of reach" },   "out of reach"),
            (new AiStatusDot { IsListening = true },         Str.Get("Shell.AiBar.Status.Listening")),
        ];

        foreach (var (dot, says) in states)
        {
            Assert.AreEqual(says, ToolTip.GetTip(dot));
            var told = ControlAutomationPeer.CreatePeerForElement(dot);
            Assert.IsTrue(told.IsControlElement() && told.IsContentElement(), "the dot is among what a screen reader goes through");
            Assert.AreEqual(Str.Get("Shell.AiBar.Status.Name"), told.GetName());
            Assert.AreEqual(says, told.GetItemStatus());
        }
    });
}
