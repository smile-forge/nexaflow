using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// A list that reorders: a drag of its own rows, dropped in it, asks its owner to move them to the gap under the pointer,
/// with the gap drawn while the drag is over it; anything else dragged over it is not its to take. And a press on a
/// selected row of a multiple selection, held back so a drag can carry the whole selection, is still the ordinary click
/// when no drag follows.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class DragReorderTests
{
    private static ListBox Rows(out List<ReorderRequest> asked, out string[] items)
    {
        var requests = new List<ReorderRequest>();
        asked = requests;
        items = ["a", "b", "c", "d"];
        var list = new ListBox { Width = 200, Height = 300, ItemsSource = items };
        DragReorder.SetCommand(list, new RelayCommand<ReorderRequest>(request => requests.Add(request!)));
        return list;
    }

    private static Control Row(ListBox list, int index) => list.ContainerFromIndex(index)!;

    [TestMethod]
    public void ARowDroppedInTheList_IsAskedToMoveToTheGapUnderThePointer() => AvaloniaSession.Run(() =>
    {
        var list = Rows(out var asked, out var items);

        Themed.Showing(list, window =>
        {
            var drag = new HeadlessDrag(window, DragReorder.Carrying(items[0], [items[0]]), DragDropEffects.Move);

            Assert.AreEqual(DragDropEffects.Move, drag.Over(Row(list, 2), new Point(10, 16)));
            drag.Drop(Row(list, 2), new Point(10, 16));

            var request = asked.Single();
            Assert.AreEqual("a", request.Item);
            Assert.AreEqual(3, request.ToIndex, "the far half of row 2 is the gap after it");
        });
    });

    [TestMethod]
    public void WhileTheDragIsOverIt_TheGapIsDrawn_AndGoneOnceItLands() => AvaloniaSession.Run(() =>
    {
        var list = Rows(out _, out var items);
        DragReorder.SetShowsInsertion(list, true);

        Themed.Showing(list, window =>
        {
            var drag = new HeadlessDrag(window, DragReorder.Carrying(items[0], [items[0]]), DragDropEffects.Move);
            drag.Over(Row(list, 1), new Point(10, 4));

            var marker = DragReorder.MarkerOf(list);
            Assert.AreEqual(1, marker.Gap, "the near half of row 1 is the gap before it");
            Assert.IsNotNull(marker.Line);

            drag.Drop(Row(list, 1), new Point(10, 4));
            Assert.IsNull(marker.Gap);
        });
    });

    [TestMethod]
    public void WhatIsNotTheListsOwn_IsNotItsToTake() => AvaloniaSession.Run(() =>
    {
        var list = Rows(out var asked, out _);
        var words = new DataTransfer();
        words.Add(DataTransferItem.CreateText("words"));

        Themed.Showing(list, window =>
        {
            var drag = new HeadlessDrag(window, words);

            Assert.AreEqual(DragDropEffects.None, drag.Over(Row(list, 1)));
            drag.Drop(Row(list, 1), new Point(10, 4));
            Assert.AreEqual(0, asked.Count);
        });
    });

    [TestMethod]
    public void APressOnTheSelection_ThatNeverBecomesADrag_IsTheOrdinaryClick() => AvaloniaSession.Run(() =>
    {
        var list = Rows(out _, out var items);
        list.SelectionMode = SelectionMode.Multiple;
        DragReorder.SetMovesSelection(list, true);

        Themed.Showing(list, window =>
        {
            list.SelectedItems!.Add(items[0]);
            list.SelectedItems.Add(items[2]);
            var at = Row(list, 2).TranslatePoint(new Point(10, 5), window)!.Value;

            window.MouseDown(at, MouseButton.Left);
            CollectionAssert.AreEquivalent(new[] { "a", "c" }, list.SelectedItems.Cast<object>().ToArray(),
                                           "held back, so a drag could carry both");

            window.MouseUp(at, MouseButton.Left);
            CollectionAssert.AreEqual(new[] { "c" }, list.SelectedItems.Cast<object>().ToArray(), "and then it is the click it was");
        });
    });
}
