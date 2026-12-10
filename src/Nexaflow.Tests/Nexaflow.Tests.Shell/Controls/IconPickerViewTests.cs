using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Shell.Controls;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Controls;

/// <summary>
/// The icon picker holds every icon of every set — thousands — yet builds only the rows in view: shown, it costs a screenful of
/// buttons, not one per icon, so opening it never stalls the window.
/// </summary>
[TestClass]
[CoversNode("ribbon-icon-picker")]
public class IconPickerViewTests
{
    [TestMethod]
    public void OnlyTheRowsInView_AreBuilt() => HeadlessShell.Run(() =>
    {
        var picker = new IconPicker { Width = 680, Height = 300 };
        var window = new Window { Width = 700, Height = 400, Content = picker };
        window.Show();

        var built = picker.GetVisualDescendants().OfType<Button>().Count();
        window.Close();

        Assert.IsTrue(picker.ViewModel.Cells.Count > 1000, "the picker should hold every icon");
        Assert.IsTrue(built < 400, $"{built} of {picker.ViewModel.Cells.Count} icons were built for a picker 300 high");
    });

    /// <summary>The grid is one Tab stop the arrows move through, down past the rows in view, which are made as it goes.</summary>
    [TestMethod]
    public void TheArrows_MoveThroughTheGrid_PastTheRowsInView() => HeadlessShell.Run(() =>
    {
        var picker = new IconPicker { Width = 680, Height = 300 };
        var window = new Window { Width = 700, Height = 400, Content = picker };
        window.Show();
        try
        {
            var first = picker.GetVisualDescendants().OfType<Button>().First(button => button.DataContext is IconCell);
            first.Focus(NavigationMethod.Tab);
            var columns = picker.ViewModel.Columns;

            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Dispatcher.UIThread.RunJobs();
            Assert.AreSame(picker.ViewModel.Cells[1], (window.FocusManager?.GetFocusedElement() as Control)?.DataContext);

            // Twenty rows down, well past the rows the picker first made, each press landing on the cell below.
            for (var row = 1; row <= 20; row++)
            {
                window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
                Dispatcher.UIThread.RunJobs();
                var on = window.FocusManager?.GetFocusedElement() as Control;
                Assert.AreSame(picker.ViewModel.Cells[1 + row * columns], on?.DataContext, $"Down {row} landed on {on?.GetType().Name}");
            }
        }
        finally { window.Close(); }
    });
}
