using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Session.Models;
using Nexaflow.Shell.Controls.Ribbon;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Controls;

/// <summary>
/// The workspace selector's switcher closes on a click away and lets that click through, so it lands where it was aimed; the selector
/// stays live under it — pressed again it closes the list, right-clicked it trades the list for its menu.
/// </summary>
[TestClass]
[CoversNode("ws-profile-selector")]
public class WorkspaceSelectorTests
{
    [TestMethod]
    public void PressingTheSelectorAgain_ClosesTheSwitcher() => HeadlessShell.Run(() =>
    {
        var (window, trigger, _) = SelectorBesideAButton();

        Click(window, trigger, MouseButton.Left);
        Assert.IsTrue(Switcher(trigger).IsOpen, "a press on the selector opens the switcher");

        Click(window, trigger, MouseButton.Left);
        window.Close();

        Assert.IsFalse(Switcher(trigger).IsOpen, "a second press on the selector closes the switcher rather than opening it again");
    });

    [TestMethod]
    public void AClickAway_ClosesTheSwitcher_AndLandsWhereItWasAimed() => HeadlessShell.Run(() =>
    {
        var (window, trigger, beside) = SelectorBesideAButton();
        var clicked = 0;
        beside.Click += (_, _) => clicked++;

        Click(window, trigger, MouseButton.Left);
        Assert.IsTrue(Switcher(trigger).IsOpen, "a press on the selector opens the switcher");

        Click(window, beside, MouseButton.Left);
        window.Close();

        Assert.IsFalse(Switcher(trigger).IsOpen, "a click away closes the switcher");
        Assert.AreEqual(1, clicked, "the click that closes the switcher is not spent closing it: it reaches the button it was aimed at");
    });

    [TestMethod]
    public void RightClickingTheSelector_TradesTheSwitcherForItsMenu() => HeadlessShell.Run(() =>
    {
        var (window, trigger, _) = SelectorBesideAButton();

        Click(window, trigger, MouseButton.Left);
        Assert.IsTrue(Switcher(trigger).IsOpen, "a press on the selector opens the switcher");

        Click(window, trigger, MouseButton.Right);
        var menuOpen = trigger.ContextFlyout?.IsOpen == true;
        window.Close();

        Assert.IsFalse(Switcher(trigger).IsOpen, "the menu takes the switcher's place");
        Assert.IsTrue(menuOpen, "a right-click on the selector opens its menu, though the switcher was open");
    });

    /// <summary>A window holding the selector, two workspaces to switch between, and a button beside it standing for the rest of the
    /// ribbon.</summary>
    private static (Window Window, Button Trigger, Button Beside) SelectorBesideAButton()
    {
        var current  = new Workspace { Name = "Work" };
        var selector = new WorkspaceSelectorControl
        {
            Width            = 42,
            CanSwitch        = true,
            CurrentWorkspace = current,
            Workspaces       = new ObservableCollection<Workspace> { current, new() { Name = "Home" } },
        };
        var beside = new Button { Content = "Beside", Width = 120, Height = 40, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        var row    = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(selector, Dock.Left);
        DockPanel.SetDock(beside, Dock.Right);
        row.Children.Add(selector);
        row.Children.Add(beside);

        var window = new Window { Width = 600, Height = 400, Content = row };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var trigger = selector.GetVisualDescendants().OfType<Button>()
                              .Single(button => AutomationProperties.GetAutomationId(button) == "Workspace_Selector");
        return (window, trigger, beside);
    }

    private static FlyoutBase Switcher(Button trigger) => FlyoutBase.GetAttachedFlyout(trigger)!;

    /// <summary>A mouse press and release at the middle of <paramref name="target"/>, as the pointer arrives there.</summary>
    private static void Click(Window window, Control target, MouseButton button)
    {
        var centre = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseMove(centre);
        window.MouseDown(centre, button);
        window.MouseUp(centre, button);
        Dispatcher.UIThread.RunJobs();
    }
}
