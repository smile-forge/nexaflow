using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>
/// A bridged window as a tree: the root the window's own element, every element under it found by parent, siblings and
/// children as the peers stand, the element at a point and the one with focus found from the root — each through COM.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Automation has no node in the product tree")]
public class NavigationTests
{
    [TestMethod]
    public void Elements_StandAsTheirPeersStand() => AvaloniaSession.Run(() =>
    {
        var (a, b, c) = (new Border { Width = 10, Height = 10 }, new Border { Width = 10, Height = 10 }, new Border { Width = 10, Height = 10 });
        var panel = new StackPanel { Children = { a, b, c } };
        using var bridged = Bridged.Showing(panel);
        var middle = Com.Through<IRawElementProviderFragment>(bridged.NodeOf(b));
        var parent = Com.Through<IRawElementProviderFragment>(bridged.NodeOf(panel));

        Assert.AreSame(bridged.NodeOf(panel), middle.Navigate(NavigateDirection.Parent));
        Assert.AreSame(bridged.NodeOf(a), middle.Navigate(NavigateDirection.PreviousSibling));
        Assert.AreSame(bridged.NodeOf(c), middle.Navigate(NavigateDirection.NextSibling));
        Assert.AreSame(bridged.NodeOf(a), parent.Navigate(NavigateDirection.FirstChild));
        Assert.AreSame(bridged.NodeOf(c), parent.Navigate(NavigateDirection.LastChild));
        Assert.IsNull(Com.Through<IRawElementProviderFragment>(bridged.NodeOf(c)).Navigate(NavigateDirection.NextSibling));
        Assert.IsNull(Com.Through<IRawElementProviderFragment>(bridged.NodeOf(a)).Navigate(NavigateDirection.FirstChild));
    });

    [TestMethod]
    public void EveryElement_IsUnderTheWindowsRoot_WhichIsTheWindowsOwnElement() => AvaloniaSession.Run(() =>
    {
        var button = new Button();
        using var bridged = Bridged.Showing(button);
        var root = Com.Through<IRawElementProviderFragment>(bridged.Bridge.Root);

        Assert.AreSame(bridged.Bridge.Root, Com.Through<IRawElementProviderFragment>(bridged.NodeOf(button)).GetFragmentRoot());
        Assert.AreSame(bridged.Bridge.Root, root.GetFragmentRoot());
        Assert.AreSame(bridged.Bridge.Root, bridged.NodeOf(bridged.Window));
        Assert.IsNull(root.Navigate(NavigateDirection.Parent));
        Assert.IsNull(root.GetRuntimeId(), "a root hosted in a window takes the window's identity");
        Assert.AreEqual((int)UiaControlType.Window, Com.Through<IRawElementProviderSimple>(bridged.Bridge.Root).GetPropertyValue((int)UiaProperty.ControlType));
        Assert.IsNull(Com.Through<IRawElementProviderSimple>(bridged.Bridge.Root).GetHostRawElementProvider(), "a headless window has no window to host it");

        var children = new List<object>();
        for (var child = root.Navigate(NavigateDirection.FirstChild); child is not null; child = Com.Through<IRawElementProviderFragment>(child).Navigate(NavigateDirection.NextSibling))
            children.Add(child);

        CollectionAssert.AreEqual(
            ControlAutomationPeer.CreatePeerForElement(bridged.Window).GetChildren().Select(peer => (object)bridged.Bridge.NodeFor(peer)).ToList(),
            children);
    });

    [TestMethod]
    public void ThePointOnTheScreen_FindsTheElementThere() => AvaloniaSession.Run(() =>
    {
        // Painted, so there is something at the point to hit — an untemplated button draws nothing.
        var left = new Border { Width = 100, Height = 40, Background = Brushes.Gray };
        var right = new Border { Width = 100, Height = 40, Background = Brushes.Gray };
        using var bridged = Bridged.Showing(new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } });
        var root = Com.Through<IRawElementProviderFragmentRoot>(bridged.Bridge.Root);
        var bounds = Com.Through<IRawElementProviderFragment>(bridged.NodeOf(right)).GetBoundingRectangle();

        Assert.AreSame(bridged.NodeOf(right), root.ElementProviderFromPoint(bounds.Left + 5, bounds.Top + 5));
    });

    [TestMethod]
    public void Focus_IsTheFocusedElement_AndSetFocusFocusesIt() => AvaloniaSession.Run(() =>
    {
        var first = new Button { Content = "1" };
        var second = new Button { Content = "2" };
        using var bridged = Bridged.Showing(new StackPanel { Children = { first, second } });

        Com.Through<IRawElementProviderFragment>(bridged.NodeOf(second)).SetFocus();

        Assert.IsTrue(second.IsFocused);
        Assert.AreSame(bridged.NodeOf(second), Com.Through<IRawElementProviderFragmentRoot>(bridged.Bridge.Root).GetFocus());
        Assert.AreEqual(true, Com.Through<IRawElementProviderSimple>(bridged.NodeOf(second)).GetPropertyValue((int)UiaProperty.HasKeyboardFocus));
    });

    /// <summary>
    /// UI Automation asks the window what has the focus while a menu it opened is up: the menu's item, not the window itself. Headless,
    /// the menu is shown in the window's overlay; on Windows it is a popup window that never takes the focus from its owner, a path the
    /// keyboard journeys prove (<c>KeyboardShellJourneyTests</c>).
    /// </summary>
    [TestMethod]
    public void Focus_InAMenuTheWindowOpened_IsTheMenusItem() => AvaloniaSession.Run(() =>
    {
        var item = new MenuItem { Header = "Split right" };
        var opener = new Button { Content = "tab", ContextMenu = new ContextMenu { Items = { item, new MenuItem { Header = "Close" } } } };
        using var bridged = Bridged.Themed(opener);

        opener.ContextMenu.Open(opener);
        bridged.Settle();
        item.Focus(NavigationMethod.Directional);
        bridged.Settle();

        Assert.IsTrue(item.IsFocused, "the menu's first item has the focus");
        var focused = Com.Through<IRawElementProviderFragmentRoot>(bridged.Bridge.Root).GetFocus();
        Assert.IsNotNull(focused, "the window answers with the focus in its menu");
        Assert.AreEqual("Split right", Com.Through<IRawElementProviderSimple>(focused).GetPropertyValue((int)UiaProperty.Name));
        opener.ContextMenu.Close();
    });

    [TestMethod]
    public void AnElementIsMadeOncePerPeer() => AvaloniaSession.Run(() =>
    {
        var button = new Button();
        using var bridged = Bridged.Showing(button);

        Assert.AreSame(bridged.NodeOf(button), bridged.NodeOf(button));
        Assert.IsInstanceOfType<PeerNode>(bridged.NodeOf(button));
    });
}
