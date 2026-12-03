using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// The insertion line: one adorner on the list, standing in the gap it was shown at — midway across the margin
/// between two items, on the edge past the last — moved rather than re-added, and gone once cleared. Also the gap a
/// laid-out list reads under the pointer, a wrapped one included.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class InsertionMarkerTests
{
    /// <summary>A list of 20-high rows with 10 between them, shown in a window of its own.</summary>
    static void WithList(Action<ListBox, ListBoxItem[]> body, int count = 3)
    {
        var list = new ListBox { Width = 200, Height = 300 };
        var rows = new ListBoxItem[count];
        for (var i = 0; i < count; i++)
            list.Items.Add(rows[i] = new ListBoxItem { Content = $"row {i}", Height = 20, Margin = new Thickness(0, 0, 0, 10) });

        Themed.Showing(list, _ => body(list, rows));
    }

    static double Top(Visual row, Visual list)    => row.TranslatePoint(default, list)!.Value.Y;
    static double Bottom(Visual row, Visual list) => Top(row, list) + row.Bounds.Height;

    static Control[] Adorners(Visual list)
        => [.. AdornerLayer.GetAdornerLayer(list)!.Children.Where(child => ReferenceEquals(AdornerLayer.GetAdornedElement(child), list))];

    /// <summary>Where the line stands, along the list's vertical axis: the adorner covers the list, so it is drawn over
    /// the list's own size.</summary>
    static double LineY(Control line, Control list)
    {
        var (from, to) = ((InsertionMarker.LineAdorner)line).Segment(list.Bounds.Size);
        return (from.Y + to.Y) / 2;
    }

    [TestMethod]
    public void Show_AddsOneLine_MidwayAcrossTheGap() => AvaloniaSession.Run(() => WithList((list, rows) =>
    {
        var marker = new InsertionMarker();

        marker.Show(list, 1);

        var adorners = Adorners(list);
        Assert.AreEqual(1, adorners.Length);
        Assert.IsFalse(adorners[0].IsHitTestVisible, "a drop goes through it to the list");
        Assert.AreEqual(1, marker.Gap);
        Assert.AreEqual((Bottom(rows[0], list) + Top(rows[1], list)) / 2, LineY(adorners[0], list), 0.5);
    }));

    [TestMethod]
    public void ShowingAnotherGap_MovesTheSameLine() => AvaloniaSession.Run(() => WithList((list, rows) =>
    {
        var marker = new InsertionMarker();
        marker.Show(list, 1);
        var first = Adorners(list).Single();
        var firstY = LineY(first, list);

        marker.Show(list, 3);

        var moved = Adorners(list).Single();
        Assert.AreSame(first, moved);
        Assert.AreEqual(3, marker.Gap);
        Assert.AreEqual(Bottom(rows[2], list), LineY(moved, list), 0.5, "past the last row, on its edge");
        Assert.AreNotEqual(firstY, LineY(moved, list));
    }));

    [TestMethod]
    public void Clear_TakesItDown() => AvaloniaSession.Run(() => WithList((list, _) =>
    {
        var marker = new InsertionMarker();
        marker.Show(list, 0);

        marker.Clear();

        Assert.AreEqual(0, Adorners(list).Length);
        Assert.IsNull(marker.Gap);
        marker.Clear();   // twice is harmless
    }));

    [TestMethod]
    public void AGapWithNoItemOnScreen_ShowsNothing() => AvaloniaSession.Run(() => WithList((list, _) =>
    {
        var marker = new InsertionMarker();

        marker.Show(list, 0);

        Assert.AreEqual(0, Adorners(list).Length);
        Assert.IsNull(marker.Gap);
    }, count: 0));

    [TestMethod]
    public void GapAt_ReadsTheMarginsAndThePastTheEnd() => AvaloniaSession.Run(() => WithList((list, rows) =>
    {
        double At(int row, double offset) => Top(rows[row], list) + offset;

        Assert.AreEqual(0, ItemGaps.GapAt(list, new Point(50, At(0, 3))));
        Assert.AreEqual(1, ItemGaps.GapAt(list, new Point(50, At(0, 25))), "the margin under row 0");
        Assert.AreEqual(2, ItemGaps.GapAt(list, new Point(50, At(1, 18))));
        Assert.AreEqual(3, ItemGaps.GapAt(list, new Point(50, 280)), "the empty space after the last");
    }));

    [TestMethod]
    public void GapAt_InAWrapPanel_ReadsTheLineUnderThePointer() => AvaloniaSession.Run(() =>
    {
        // Two 50-wide tiles to a line: tiles 0 1 on the first, 2 3 on the second.
        var list = new ItemsControl
        {
            Width = 120, Height = 200,
            ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel()),
        };
        for (var i = 0; i < 4; i++) list.Items.Add(new Border { Width = 50, Height = 40 });

        Themed.Showing(list, _ =>
        {
            Assert.AreEqual(2, ItemGaps.GapAt(list, new Point(110, 20)), "past the end of the first line");
            Assert.AreEqual(2, ItemGaps.GapAt(list, new Point(10, 60)), "the start of the second");
            Assert.AreEqual(3, ItemGaps.GapAt(list, new Point(30, 60)));
            Assert.AreEqual(4, ItemGaps.GapAt(list, new Point(110, 150)), "below everything, the end of the last line");
        });
    });
}
