using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Behaviors;

/// <summary>Opening a row as a file list does: a double-click on it, or Enter on the one selected — and nothing else.</summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ListActivationTests
{
    private static ListBox Rows(List<object> opened)
    {
        var list = new ListBox { Width = 200, Height = 300, ItemsSource = new[] { "a", "b", "c" } };
        ListActivation.SetCommand(list, new RelayCommand<object>(item => opened.Add(item!)));
        return list;
    }

    [TestMethod]
    public void DoubleClickingARow_OpensIt() => AvaloniaSession.Run(() =>
    {
        var opened = new List<object>();
        var list = Rows(opened);

        Themed.Showing(list, window =>
        {
            var at = list.ContainerFromIndex(1)!.TranslatePoint(new Point(10, 5), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);

            CollectionAssert.AreEqual(new object[] { "b" }, opened);
        });
    });

    [TestMethod]
    public void DoubleClickingTheEmptySpaceBelowTheRows_OpensNothing() => AvaloniaSession.Run(() =>
    {
        var opened = new List<object>();
        var list = Rows(opened);

        Themed.Showing(list, window =>
        {
            var below = list.TranslatePoint(new Point(10, 280), window)!.Value;
            window.MouseDown(below, MouseButton.Left);
            window.MouseUp(below, MouseButton.Left);
            window.MouseDown(below, MouseButton.Left);
            window.MouseUp(below, MouseButton.Left);

            Assert.AreEqual(0, opened.Count);
        });
    });

    [TestMethod]
    public void EnterOnTheSelectedRow_OpensIt() => AvaloniaSession.Run(() =>
    {
        var opened = new List<object>();
        var list = Rows(opened);

        Themed.Showing(list, window =>
        {
            list.SelectedIndex = 2;
            list.ContainerFromIndex(2)!.Focus();   // where a click on it leaves the focus
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);

            CollectionAssert.AreEqual(new object[] { "c" }, opened);
        });
    });
}
