using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// What counts as a list's blank space, where a click clears the selection: the list itself, not a row or anything in
/// one.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ListSelectionTests
{
    [TestMethod]
    public void TheListItself_IsBlank() => AvaloniaSession.Run(() =>
    {
        var list = new ListBox();
        Assert.IsTrue(ListSelection.IsBlank(list, list));
    });

    [TestMethod]
    public void ARow_AndWhatIsInIt_AreNot() => AvaloniaSession.Run(() =>
    {
        var inside = new TextBlock { Text = "a" };
        var row = new ListBoxItem { Content = inside };
        var list = new ListBox { Width = 200, Height = 300 };
        list.Items.Add(row);

        Themed.Showing(list, _ =>
        {
            Assert.IsFalse(ListSelection.IsBlank(list, row));
            Assert.IsFalse(ListSelection.IsBlank(list, inside));
        });
    });

    [TestMethod]
    public void AClickBelowTheRows_ClearsTheSelection_AndOneWithCtrlDoesNot() => AvaloniaSession.Run(() =>
    {
        var list = new ListBox { Width = 200, Height = 300, SelectionMode = SelectionMode.Multiple, ItemsSource = new[] { "a", "b" } };
        ListSelection.SetClearOnBlankClick(list, true);

        Themed.Showing(list, window =>
        {
            var below = list.TranslatePoint(new Point(10, 280), window)!.Value;
            list.SelectedIndex = 1;

            window.MouseDown(below, MouseButton.Left, RawInputModifiers.Control);
            window.MouseUp(below, MouseButton.Left, RawInputModifiers.Control);
            Assert.AreEqual(1, list.SelectedIndex, "adding to the selection, not clearing it");

            window.MouseDown(below, MouseButton.Left);
            window.MouseUp(below, MouseButton.Left);
            Assert.AreEqual(-1, list.SelectedIndex);
        });
    });
}
