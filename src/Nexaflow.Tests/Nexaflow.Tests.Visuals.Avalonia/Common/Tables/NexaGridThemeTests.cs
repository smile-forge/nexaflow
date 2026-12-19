using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Tables;

/// <summary>
/// NexaGrid as Generic.axaml draws it. A page's grid takes everything it looks like from these themes, so what is pinned is what
/// a page would otherwise have to set itself: every part the grid finds by name is there (rows are made at all), the header
/// band and its words are the deep and muted tokens, and a row's wash is the surface token under the pointer and the deeper one
/// while selected — resolved from the window's resources, so a theme switch retints them.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("nexa-grid")]
public class NexaGridThemeTests
{
    private static IBrush? Wash(NexaGridRow row) =>
        row.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Wash").Background;

    [TestMethod]
    public void EveryPartTheGridFindsByName_IsThere_SoItsRowsAndCellsAreMade() => NexaGridHarness.Run(NexaGridHarness.Items(3), h =>
    {
        Assert.AreEqual(3, h.Rows.Length, "a template missing a part the grid finds by name makes no rows");
        Assert.IsTrue(h.Row(0).Cells.Any(), "and each row its cells");
    });

    [TestMethod]
    public void TheHeaderBand_IsTheSurfaceToken_ItsWordsTheMutedOne() => NexaGridHarness.Run(NexaGridHarness.Items(3), h =>
    {
        var header = h.Grid.HeadersPresenter!.Children.OfType<NexaGridColumnHeader>().First();
        Assert.AreSame(NexaGridHarness.Surface, h.Grid.HeadersPresenter.Background);
        Assert.AreSame(NexaGridHarness.Muted, header.Foreground);
    });

    [TestMethod]
    public void ARow_KeepsItsSurface_UntilPointedAtOrSelected() => NexaGridHarness.Run(NexaGridHarness.Items(3), h =>
    {
        Assert.AreNotSame(NexaGridHarness.Surface, Wash(h.Row(0)));
        Assert.AreNotSame(NexaGridHarness.Surface2, Wash(h.Row(0)));

        h.Grid.SelectedIndex = 1;
        h.Settle();
        Assert.AreSame(NexaGridHarness.Surface2, Wash(h.Row(1)), "selected: the deeper wash");

        h.Window.MouseMove(h.CentreOf(h.Row(2)), RawInputModifiers.None);
        h.Settle();
        Assert.AreSame(NexaGridHarness.Hover, Wash(h.Row(2)), "under the pointer: the hover wash, Row.HoverBg");
    });

    [TestMethod]
    public void RowLines_AreTheBorderToken_AndCanBeTurnedOff() => NexaGridHarness.Run(NexaGridHarness.Items(3), h =>
    {
        Shapes(h.Row(0), out var line);
        Assert.IsTrue(line.IsVisible);
        Assert.AreSame(NexaGridHarness.Border, line.Fill);

        h.Grid.ShowsRowLines = false;
        h.Settle();
        Assert.IsFalse(line.IsVisible);
    });

    private static void Shapes(NexaGridRow row, out global::Avalonia.Controls.Shapes.Rectangle line)
        => line = row.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Rectangle>().Single(r => r.Name == "Line");
}
