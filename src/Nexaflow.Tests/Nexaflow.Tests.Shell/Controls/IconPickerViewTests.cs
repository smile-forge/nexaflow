using Avalonia.Controls;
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
}
