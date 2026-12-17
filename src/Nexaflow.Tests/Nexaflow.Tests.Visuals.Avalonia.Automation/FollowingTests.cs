using Avalonia.Controls;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Automation.Windows;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>
/// Following every top level leaves to Avalonia's own bridge one that has no Win32 window — the headless platform's — rather than
/// refusing it, so an app that follows them all starts on any platform; and following them twice is following them once.
/// </summary>
[TestClass]
[CoversNode("content-text-automation")]
public class FollowingTests
{
    [TestMethod]
    public void A_top_level_with_no_win32_window_is_left_to_Avalonia() => AvaloniaSession.Run(() =>
    {
        AutomationBridge.FollowEveryTopLevel();
        AutomationBridge.FollowEveryTopLevel();

        var window = new Window { Width = 100, Height = 60 };
        window.Show();
        try
        {
            Assert.IsFalse(AutomationBridge.IsInstalled(window), "a headless window has no window procedure to answer from");
        }
        finally
        {
            window.Close();
        }
    });
}
