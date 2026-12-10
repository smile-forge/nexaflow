using Avalonia;
using Avalonia.Controls;
using Nexaflow.Features.UsbProbe.Controls;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Features.UsbProbe;

/// <summary>
/// The tile panel's promises: one column when narrow, more as it widens, each tile to the shortest column, and a wide
/// tile across them all below what came before it.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("usbprobe-device")]
public class ColumnTilePanelTests
{
    static Border Tile(double height, bool wide = false)
    {
        var tile = new Border { Height = height };
        ColumnTilePanel.SetIsWide(tile, wide);
        return tile;
    }

    static ColumnTilePanel Laid(double width, params Border[] tiles)
    {
        var panel = new ColumnTilePanel { MinColumnWidth = 300, Spacing = 10 };
        foreach (var tile in tiles) panel.Children.Add(tile);
        panel.Measure(new Size(width, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
        return panel;
    }

    [TestMethod]
    public void Narrow_TheTilesStack() => HeadlessShell.Run(() =>
    {
        var a = Tile(100);
        var b = Tile(50);
        var panel = Laid(400, a, b);

        Assert.AreEqual(1, panel.ColumnsFor(400));
        Assert.AreEqual(new Rect(0, 0, 400, 100), a.Bounds);
        Assert.AreEqual(new Rect(0, 110, 400, 50), b.Bounds);
        Assert.AreEqual(160, panel.DesiredSize.Height);
    });

    [TestMethod]
    public void Wide_EachTileGoesToTheShortestColumn() => HeadlessShell.Run(() =>
    {
        var a = Tile(200);
        var b = Tile(50);
        var c = Tile(80);
        Laid(930, a, b, c);   // three 303-pixel columns

        Assert.AreEqual(0, a.Bounds.X);
        Assert.AreEqual(313.33, b.Bounds.X, 0.5);
        Assert.AreEqual(626.67, c.Bounds.X, 0.5);

        var d = Tile(30);
        var panel = Laid(620, Tile(200), Tile(50), Tile(80), d);   // two columns: d goes under the 50, the shorter
        Assert.AreEqual(2, panel.ColumnsFor(620));
        Assert.AreEqual(new Point(315, 150), d.Bounds.TopLeft);
    });

    [TestMethod]
    public void AWideTile_TakesARowOfItsOwn_BelowEverythingBefore() => HeadlessShell.Run(() =>
    {
        var a = Tile(200);
        var b = Tile(50);
        var wide = Tile(40, wide: true);
        var after = Tile(10);
        var panel = Laid(620, a, b, wide, after);

        Assert.AreEqual(new Rect(0, 210, 620, 40), wide.Bounds, "under the taller column, the full width");
        Assert.AreEqual(new Point(0, 260), after.Bounds.TopLeft, "and what follows starts below it");
        Assert.AreEqual(270, panel.DesiredSize.Height);
    });

    [TestMethod]
    public void AHiddenTile_TakesNoRoom() => HeadlessShell.Run(() =>
    {
        var gone = Tile(500);
        gone.IsVisible = false;
        var panel = Laid(400, gone, Tile(20));
        Assert.AreEqual(20, panel.DesiredSize.Height);
    });
}
