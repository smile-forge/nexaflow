using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Nexaflow.Shell.Controls;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Controls;

/// <summary>
/// A shell tab answers UI Automation as a click does: a screen reader's Select, or Invoke, brings its page to the front — the strip is a
/// panel, not a list that selects, so the stock item peer had nothing to select into. It reads as a tab, selected while its page is in
/// front, and says so when that changes.
/// </summary>
[TestClass]
[CoversNode("chrome-tab-activate")]
public class ShellTabItemTests
{
    [TestMethod]
    public void SelectOrInvoke_BringsItsPageForward() => HeadlessShell.Run(() =>
    {
        var activated = 0;
        var tab    = new ShellTabItem(() => activated++) { Content = "A tab" };
        var window = new Window { Width = 300, Height = 80, Content = tab };
        window.Show();

        var peer = ControlAutomationPeer.CreatePeerForElement(tab);
        ((ISelectionItemProvider)peer).Select();
        ((IInvokeProvider)peer).Invoke();
        ((ISelectionItemProvider)peer).RemoveFromSelection();
        window.Close();

        Assert.AreEqual(2, activated, "Select and Invoke each bring the page forward; taking a tab out of selection does nothing");
    });

    [TestMethod]
    public void ItReadsAsATab_SelectedWhileItsPageIsInFront() => HeadlessShell.Run(() =>
    {
        var tab    = new ShellTabItem(() => { }) { Content = "A tab" };
        var window = new Window { Width = 300, Height = 80, Content = tab };
        window.Show();

        var peer      = ControlAutomationPeer.CreatePeerForElement(tab);
        var selection = (ISelectionItemProvider)peer;
        var told      = new List<bool>();
        peer.PropertyChanged += (_, e) =>
        {
            if (e.Property == SelectionItemPatternIdentifiers.IsSelectedProperty) told.Add((bool)e.NewValue!);
        };

        Assert.AreEqual(AutomationControlType.TabItem, peer.GetAutomationControlType());
        Assert.IsTrue(peer.IsControlElement(), "listed as a control, not passed over as a container");
        Assert.IsFalse(selection.IsSelected);
        tab.IsSelected = true;
        Assert.IsTrue(selection.IsSelected, "selected once its page is in front");
        tab.IsSelected = false;
        window.Close();

        CollectionAssert.AreEqual(new[] { true, false }, told, "each change is told to UI Automation");
    });
}
