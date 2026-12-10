using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// A modal host holds the keyboard while it shows something: what it shows takes the focus, Tab goes round inside it rather than out
/// to what it covers, and when it is put away the focus goes back where it was.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ModalFocusTests
{
    private static IInputElement? Focused(Window window) => window.FocusManager?.GetFocusedElement();

    [TestMethod]
    public void WhatTheHostShows_TakesTheFocus_TabStaysInside_AndPutAwayTheFocusGoesBack() => AvaloniaSession.Run(() =>
    {
        var opener = new Button { Content = "opener" };
        var behind = new Button { Content = "behind" };
        var host = new ContentControl();
        ModalFocus.SetIsEnabled(host, true);
        var root = new StackPanel { Children = { opener, host, behind } };

        Themed.Showing(root, window =>
        {
            window.UpdateLayout();
            opener.Focus(NavigationMethod.Tab);

            Button first = new() { Content = "first" }, last = new() { Content = "last" };
            host.Content = new StackPanel { Children = { first, last } };
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.AreSame(first, Focused(window), "what the host shows takes the focus on its first tab stop");

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();
            Assert.AreSame(first, Focused(window), "Tab goes round inside the host, never out to what it covers");

            host.Content = null;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.AreSame(opener, Focused(window), "put away, the focus goes back where it was");
        });
    });

    [TestMethod]
    public void SomethingInsideThatTookTheFocus_KeepsIt() => AvaloniaSession.Run(() =>
    {
        var host = new ContentControl();
        ModalFocus.SetIsEnabled(host, true);

        Themed.Showing(host, window =>
        {
            var box = new TextBox();
            var button = new Button { Content = "ok" };
            host.Content = new StackPanel { Children = { button, box } };
            window.UpdateLayout();
            box.Focus();
            Dispatcher.UIThread.RunJobs();
            Assert.AreSame(box, Focused(window), "a prompt's box that took the focus keeps it");
        });
    });

    [TestMethod]
    public void AControlThatGreysOutUnderTheFocus_HandsItBackInside() => AvaloniaSession.Run(() =>
    {
        var host = new ContentControl();
        ModalFocus.SetIsEnabled(host, true);

        Themed.Showing(host, window =>
        {
            Button first = new() { Content = "first" }, add = new() { Content = "add" };
            host.Content = new StackPanel { Children = { first, add } };
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            add.Focus(NavigationMethod.Tab);

            add.IsEnabled = false;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.AreSame(first, Focused(window), "the focus stays in the host, not lost to nothing");
        });
    });

    [TestMethod]
    public void WhatIsMarkedAsWhereTheKeyboardStarts_TakesTheFocusAheadOfTheFirstTabStop() => AvaloniaSession.Run(() =>
    {
        var host = new ContentControl();
        ModalFocus.SetIsEnabled(host, true);

        Themed.Showing(host, window =>
        {
            var close = new Button { Content = "✕" };
            var sections = new ListBox { ItemsSource = new[] { "Shell", "Security", "Workspaces" }, SelectedIndex = 1 };
            ModalFocus.SetStartsHere(sections, true);
            host.Content = new StackPanel { Children = { close, sections } };
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.AreSame(sections.ContainerFromIndex(1), Focused(window), "the section list's selected row, not the close mark, has the focus");
        });
    });
}
