using System;
using System.Linq;
using Nexaflow.Features.Logs.Model;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Logs;

/// <summary>
/// What the log viewer keeps apart from how it is shown: the lines picked out — numbered as lines of the whole log, and moved on as the
/// history is put before them — and the time range the filter is written as, a day with or without a time on it.
/// </summary>
[TestClass]
public class LogModelTests
{
    [TestMethod]
    [CoversNode("log-viewer-line-select")]
    public void PickingALineTwice_LetsItGo_AndTheLinesStayInFileOrder()
    {
        var picked = new PickedLines();

        picked.Toggle(9);
        picked.Toggle(2);
        picked.Toggle(5);
        picked.Toggle(9);

        CollectionAssert.AreEqual(new long[] { 2, 5 }, picked.Numbers.ToArray());
        Assert.AreEqual(2, picked.Count);
        Assert.IsTrue(picked.Contains(5));
        Assert.IsFalse(picked.Contains(9));
    }

    [TestMethod]
    [CoversNode("log-viewer-line-select")]
    public void LinesPutBefore_MoveEveryLinePickedOut_AndNothingMovesWhereNoneWerePut()
    {
        var picked = new PickedLines();
        picked.Toggle(1);
        picked.Toggle(3);

        Assert.IsFalse(picked.Shift(0), "no lines put before, nothing moved");
        Assert.IsTrue(picked.Shift(100));
        CollectionAssert.AreEqual(new long[] { 101, 103 }, picked.Numbers.ToArray());

        Assert.IsFalse(new PickedLines().Shift(5), "none picked out, none to move");
    }

    [TestMethod]
    [CoversNode("log-viewer-line-select")]
    public void OnlyTheLinesALogHolds_AreTakenFromWhatIsPickedOut()
    {
        var picked = new PickedLines();
        foreach (var line in new long[] { 0, 1, 4, 7 }) picked.Toggle(line);

        CollectionAssert.AreEqual(new long[] { 1, 4 }, picked.Within(5).ToArray());
    }

    [TestMethod]
    [CoversNode("log-viewer-time-filter")]
    public void ARangeWithoutTimes_RunsFromTheStartOfItsFirstDayToTheEndOfItsLast()
    {
        var day = new DateTime(2024, 1, 1, 15, 30, 0);

        Assert.AreEqual(new DateTime(2024, 1, 1), LogTimeRange.Start(day, ""));
        Assert.AreEqual(new DateTime(2024, 1, 2).AddTicks(-1), LogTimeRange.End(day, "not a time"));
        Assert.IsNull(LogTimeRange.Start(null, "08:00:00"), "no day, no range");
    }

    [TestMethod]
    [CoversNode("log-viewer-time-filter")]
    public void ATimeOnTheDay_IsWhereTheRangeStartsOrEnds_AndBothEndsAreIn()
    {
        var day = new DateTime(2024, 1, 1);
        var (start, end) = (LogTimeRange.Start(day, "08:00:01"), LogTimeRange.End(day, "08:00:02"));

        Assert.AreEqual(new DateTime(2024, 1, 1, 8, 0, 1), start);
        Assert.IsTrue(LogTimeRange.Holds(new DateTime(2024, 1, 1, 8, 0, 1), start, end));
        Assert.IsTrue(LogTimeRange.Holds(new DateTime(2024, 1, 1, 8, 0, 2), start, end));
        Assert.IsFalse(LogTimeRange.Holds(new DateTime(2024, 1, 1, 8, 0, 3), start, end));
        Assert.IsTrue(LogTimeRange.Holds(DateTime.MaxValue, start, null), "an open end holds whatever comes after the start");
    }
}
