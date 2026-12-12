using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// F6 goes from one part of a window to the next and round again: a part that marks parts of its own is gone through part by
/// part, a hidden one or one with nothing to focus is passed over, and coming back puts the focus where it was.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class KeyboardRegionTests
{
    private static Control Region(Control control)
    {
        KeyboardRegion.SetIsRegion(control, true);
        return control;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static IInputElement? Focused(Window window) => window.FocusManager?.GetFocusedElement();

    [TestMethod]
    public void F6_GoesRoundTheRegions_InTheOrderDeclared_AndShiftF6GoesBack() => AvaloniaSession.Run(() =>
    {
        var ribbon = new Button { Content = "ribbon" };
        var list = new TextBox();
        var bar = new TextBox();
        var root = new StackPanel { Children = { Region(ribbon), Region(list), Region(bar) } };

        Themed.Showing(root, window =>
        {
            Settle(window);
            bar.Focus();

            Assert.IsTrue(KeyboardRegion.MoveFocus(window, Focused(window), backwards: false));
            Assert.AreSame(ribbon, Focused(window), "from the last region F6 goes round to the first");

            KeyboardRegion.MoveFocus(window, Focused(window), backwards: false);
            Assert.AreSame(list, Focused(window));

            KeyboardRegion.MoveFocus(window, Focused(window), backwards: true);
            KeyboardRegion.MoveFocus(window, Focused(window), backwards: true);
            Assert.AreSame(bar, Focused(window), "Shift+F6 goes back, round to the last");
        });
    });

    [TestMethod]
    public void ARegionHoldingRegions_IsGoneThroughPartByPart() => AvaloniaSession.Run(() =>
    {
        var tree = new TextBox();
        var files = new TextBox();
        var page = Region(new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Children = { Region(tree), Region(files) } });
        Grid.SetColumn(files, 1);
        var bar = new TextBox();
        var root = new StackPanel { Children = { page, Region(bar) } };

        Themed.Showing(root, window =>
        {
            Settle(window);
            CollectionAssert.AreEqual(new Control[] { tree, files, bar }, KeyboardRegion.RegionsUnder(window),
                                      "the page stands aside for the parts it marks");
        });
    });

    [TestMethod]
    public void AHiddenRegion_AndOneWithNothingToFocus_ArePassedOver() => AvaloniaSession.Run(() =>
    {
        var hidden = new TextBox { IsVisible = false };
        var empty = new Border { Child = new TextBlock { Text = "nothing to focus" } };
        var disabled = new TextBox { IsEnabled = false };
        var shown = new TextBox();
        var root = new StackPanel { Children = { Region(hidden), Region(empty), Region(disabled), Region(shown) } };

        Themed.Showing(root, window =>
        {
            Settle(window);
            CollectionAssert.AreEqual(new Control[] { shown }, KeyboardRegion.RegionsUnder(window));
        });
    });

    [TestMethod]
    public void ComingBackToARegion_PutsTheFocusWhereItWas_AndFirstTime_OnItsFirstTabStop() => AvaloniaSession.Run(() =>
    {
        var first = new Button { Content = "first" };
        var second = new Button { Content = "second" };
        var toolbar = Region(new StackPanel { Children = { new TextBlock { Text = "label" }, first, second } });
        var bar = new TextBox();
        var root = new StackPanel { Children = { toolbar, Region(bar) } };

        Themed.Showing(root, window =>
        {
            Settle(window);
            bar.Focus();

            KeyboardRegion.MoveFocus(window, Focused(window), backwards: false);
            Assert.AreSame(first, Focused(window), "a region gone into for the first time gives its first tab stop the focus");

            second.Focus();
            KeyboardRegion.MoveFocus(window, Focused(window), backwards: false);
            Assert.AreSame(bar, Focused(window));

            KeyboardRegion.MoveFocus(window, Focused(window), backwards: false);
            Assert.AreSame(second, Focused(window), "coming back, the focus goes where it last was");
        });
    });

    [TestMethod]
    public void FromOutsideEveryRegion_F6GoesToTheFirst_AndShiftF6ToTheLast() => AvaloniaSession.Run(() =>
    {
        var outside = new Button { Content = "outside" };
        var a = new TextBox();
        var b = new TextBox();
        var root = new StackPanel { Children = { outside, Region(a), Region(b) } };

        Themed.Showing(root, window =>
        {
            Settle(window);
            outside.Focus();
            KeyboardRegion.MoveFocus(window, Focused(window), backwards: false);
            Assert.AreSame(a, Focused(window));

            outside.Focus();
            KeyboardRegion.MoveFocus(window, Focused(window), backwards: true);
            Assert.AreSame(b, Focused(window));
        });
    });
}
