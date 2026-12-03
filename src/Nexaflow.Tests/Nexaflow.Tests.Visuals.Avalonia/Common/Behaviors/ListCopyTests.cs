using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Nexaflow.Interaction;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Dropping;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// What a copy out of a list says. A reader picks rows in whatever order they click them; the clipboard gets them as
/// the list shows them, each as the line its row chooses.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ListCopyTests
{
    sealed record Row(string Name, string Size) : IClipboardText
    {
        public string ClipboardText => $"{Name}\t{Size}";
    }

    [TestMethod]
    public void SelectedRowsCopyInTheOrderTheListShowsThem() => AvaloniaSession.Run(() =>
    {
        var list = new ListBox { SelectionMode = SelectionMode.Multiple };
        foreach (var name in new[] { "a", "b", "c", "d" }) list.Items.Add(new Row(name, "1 KB"));
        list.SelectedItems!.Add(list.Items[2]);
        list.SelectedItems.Add(list.Items[0]);

        Assert.AreEqual($"a\t1 KB{Environment.NewLine}c\t1 KB", ListCopy.SelectionText(list));
    });

    [TestMethod]
    public void ARowWithoutClipboardTextCopiesAsItsString() => AvaloniaSession.Run(() =>
    {
        var list = new ListBox();
        list.Items.Add(42);
        list.SelectedIndex = 0;

        Assert.AreEqual("42", ListCopy.SelectionText(list));
    });

    [TestMethod]
    public void NothingSelectedCopiesNothing() => AvaloniaSession.Run(() =>
    {
        var list = new ListBox();
        list.Items.Add(new Row("a", "1 KB"));

        Assert.IsNull(ListCopy.SelectionText(list));
    });

    [TestMethod]
    public void ATreeCopiesItsSelectedNode() => AvaloniaSession.Run(() =>
    {
        var tree = new TreeView { ItemsSource = new[] { "hub", "spoke" } };
        tree.SelectedItem = "hub";

        Assert.AreEqual("hub", ListCopy.SelectionText(tree));
    });

    [TestMethod]
    public void EnablingItGivesTheListACopyMenu_ThatCopiesOnlyWhatIsSelected() => AvaloniaSession.Run(() =>
    {
        var list = new ListBox();
        list.Items.Add(new Row("a", "1 KB"));
        ListCopy.SetEnabled(list, true);

        Assert.IsNotNull(list.ContextMenu);
        var copy = ListCopy.CopyCommandOf(list)!;
        Assert.IsFalse(copy.CanExecute(null), "nothing selected");

        list.SelectedIndex = 0;
        Assert.IsTrue(copy.CanExecute(null));

        ListCopy.SetEnabled(list, false);
        Assert.IsFalse(copy.CanExecute(null), "not once copying is turned off");
    });

    [TestMethod]
    public void CtrlC_PutsTheSelectionOnTheClipboardTheWindowOffers() => AvaloniaSession.Run(() =>
    {
        var clipboard = new MemoryClipboard();
        var list = new ListBox { Focusable = true };
        list.Items.Add(new Row("a", "1 KB"));
        list.SelectedIndex = 0;
        ListCopy.SetEnabled(list, true);
        var window = new Window { Width = 100, Height = 100, Content = list };
        ClipboardRouter.SetClipboard(window, clipboard);
        window.Show();
        try
        {
            list.Focus();
            window.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");

            Assert.AreEqual("a\t1 KB", clipboard.Held?.Text());
        }
        finally
        {
            window.Close();
        }
    });
}
