using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// A combo box that closes on a pick: picked through UI Automation, as a journey or a screen reader picks, or by the model it
/// is bound to, its list closes as a pointer pick closes it — so the next click reaches what it was aimed at. Browsing the
/// open list with the keyboard keeps it open.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class DropDownPickTests
{
    private static void WithOpenBox(Action<ComboBox, Window> test) => AvaloniaSession.Run(() =>
    {
        var box = new ComboBox { ItemsSource = new[] { "User", "Machine", "Process" }, SelectedIndex = 0, Width = 160 };
        DropDownPick.SetClosesOnPick(box, true);
        Themed.Showing(box, window =>
        {
            box.Focus();
            box.IsDropDownOpen = true;
            Themed.Settle(window);
            Assert.IsTrue(box.IsDropDownOpen);
            test(box, window);
        });
    });

    [TestMethod]
    public void APickThroughUiAutomation_ClosesTheList() => WithOpenBox((box, window) =>
    {
        var machine = box.ContainerFromIndex(1)!;
        ControlAutomationPeer.CreatePeerForElement(machine).GetProvider<ISelectionItemProvider>()!.Select();
        Themed.Settle(window);

        Assert.AreEqual("Machine", box.SelectedItem);
        Assert.IsFalse(box.IsDropDownOpen, "a pick through UI Automation ends as a pick by hand does");
    });

    [TestMethod]
    public void APickByTheModel_ClosesTheList() => WithOpenBox((box, window) =>
    {
        box.SelectedIndex = 2;
        Themed.Settle(window);

        Assert.IsFalse(box.IsDropDownOpen);
    });

    [TestMethod]
    public void BrowsingTheOpenListWithTheKeyboard_KeepsItOpen() => WithOpenBox((box, window) =>
    {
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        Dispatcher.UIThread.RunJobs();

        Assert.IsTrue(box.IsDropDownOpen, "moving through the list is not a pick");
    });

    [TestMethod]
    public void WithoutIt_APickThroughUiAutomation_LeavesTheListOpen() => AvaloniaSession.Run(() =>
    {
        var box = new ComboBox { ItemsSource = new[] { "User", "Machine" }, SelectedIndex = 0, Width = 160 };
        Themed.Showing(box, window =>
        {
            box.IsDropDownOpen = true;
            Themed.Settle(window);
            ControlAutomationPeer.CreatePeerForElement(box.ContainerFromIndex(1)!).GetProvider<ISelectionItemProvider>()!.Select();
            Themed.Settle(window);

            Assert.IsTrue(box.IsDropDownOpen, "Avalonia's own combo box keeps its list open after such a pick — what this behaviour is for");
        });
    });
}
