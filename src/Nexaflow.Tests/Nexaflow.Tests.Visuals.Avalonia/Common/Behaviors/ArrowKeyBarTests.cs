using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// A bar of controls the keyboard moves along with the arrows, round from end to end, Home and End going to its ends; a control's
/// own focusable parts are not stops of their own; and Tab goes through the bar in one step.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ArrowKeyBarTests
{
    private static IInputElement? Focused(Window window) => window.FocusManager?.GetFocusedElement();

    private static void Press(Window window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        Dispatcher.UIThread.RunJobs();
    }

    [TestMethod]
    public void TheArrows_MoveAlongTheBar_RoundFromEndToEnd_AndHomeAndEndGoToItsEnds() => AvaloniaSession.Run(() =>
    {
        Button a = new() { Content = "a" }, b = new() { Content = "b" }, c = new() { Content = "c" };
        var bar = new StackPanel { Orientation = global::Avalonia.Layout.Orientation.Horizontal, Children = { a, b, c } };
        ArrowKeyBar.SetIsEnabled(bar, true);

        Themed.Showing(bar, window =>
        {
            window.UpdateLayout();
            a.Focus(NavigationMethod.Tab);

            Press(window, Key.Right, PhysicalKey.ArrowRight);
            Assert.AreSame(b, Focused(window));
            Press(window, Key.End, PhysicalKey.End);
            Assert.AreSame(c, Focused(window));
            Press(window, Key.Right, PhysicalKey.ArrowRight);
            Assert.AreSame(a, Focused(window), "from the last, on round to the first");
            Press(window, Key.Left, PhysicalKey.ArrowLeft);
            Assert.AreSame(c, Focused(window), "and back round to the last");
            Press(window, Key.Home, PhysicalKey.Home);
            Assert.AreSame(a, Focused(window));
        });
    });

    [TestMethod]
    public void AnItemsOwnButton_IsNotAStopOfItsOwn_AndAHiddenItemIsPassedOver() => AvaloniaSession.Run(() =>
    {
        var close = new Button { Content = "x" };
        var tab = new ListBoxItem { Content = new StackPanel { Children = { new TextBlock { Text = "tab" }, close } } };
        var hidden = new Button { Content = "hidden", IsVisible = false };
        var last = new Button { Content = "last" };
        var bar = new StackPanel { Children = { tab, hidden, last } };

        Themed.Showing(bar, window =>
        {
            window.UpdateLayout();
            CollectionAssert.AreEqual(new InputElement[] { tab, last }, ArrowKeyBar.ItemsOf(bar));
        });
    });

    [TestMethod]
    public void Tab_GoesThroughTheBarInOneStep() => AvaloniaSession.Run(() =>
    {
        Button a = new() { Content = "a" }, b = new() { Content = "b" }, c = new() { Content = "c" };
        var bar = new StackPanel { Children = { a, b, c } };
        ArrowKeyBar.SetIsEnabled(bar, true);
        var after = new TextBox();
        var root = new StackPanel { Children = { bar, after } };

        Themed.Showing(root, window =>
        {
            window.UpdateLayout();
            a.Focus(NavigationMethod.Tab);
            Press(window, Key.Tab, PhysicalKey.Tab);
            Assert.AreSame(after, Focused(window), "Tab leaves the bar rather than walking its buttons");
        });
    });

    [TestMethod]
    public void FocusFirst_GivesTheFirstItemTheFocus() => AvaloniaSession.Run(() =>
    {
        Button a = new() { Content = "a" }, b = new() { Content = "b" };
        var list = new StackPanel { Children = { a, b } };
        ArrowKeyBar.SetIsEnabled(list, true);

        Themed.Showing(list, window =>
        {
            window.UpdateLayout();
            b.Focus();
            Assert.IsTrue(ArrowKeyBar.FocusFirst(list));
            Assert.AreSame(a, Focused(window));
        });
    });

    /// <summary>A popup keeps its list between showings, so the list takes the focus on every opening, not only the first.</summary>
    [TestMethod]
    public void AListAPopupShows_TakesTheFocusEachTimeTheKeyboardOpensIt_AndEscGivesItBack() => AvaloniaSession.Run(() =>
    {
        var opener = new Button { Content = "More…" };
        Button first = new() { Content = "first" }, second = new() { Content = "second" };
        var list = new StackPanel { Children = { first, second } };
        ArrowKeyBar.SetIsEnabled(list, true);
        ArrowKeyBar.SetOpenedFrom(list, opener);
        var popup = new Popup { Child = list, PlacementTarget = opener, ShouldUseOverlayLayer = true };
        opener.Click += (_, _) => popup.IsOpen = true;
        var root = new StackPanel { Children = { opener, popup } };

        Themed.Showing(root, window =>
        {
            window.UpdateLayout();
            for (var opening = 1; opening <= 2; opening++)
            {
                if (opening == 1) opener.Focus(NavigationMethod.Tab);
                Press(window, Key.Enter, PhysicalKey.Enter);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.AreSame(first, Focused(window), $"opening {opening}: Enter opened the list and its first item took the focus");

                Press(window, Key.Escape, PhysicalKey.Escape);
                Dispatcher.UIThread.RunJobs();
                Assert.IsFalse(popup.IsOpen, $"opening {opening}: Esc closed the list");
                Assert.AreSame(opener, Focused(window), $"opening {opening}: and gave the opener the focus back");
            }
        });
    });
}
