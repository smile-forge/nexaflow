using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Layout;

/// <summary>
/// Words whose letters stand where they were placed: a letter covers what it was given, a stretch of them reaches from its leftmost
/// letter to its rightmost however they overlap, and the line is never broken into anything else.
/// </summary>
[TestClass]
[CoversNode("layout-words")]
public class LayoutPlacedTextTests
{
    [TestMethod]
    public void EachLetterCoversWhereItWasPlaced_AsTallAsItWasGiven()
    {
        var text = new LayoutPlacedText("ab", [0, 30], [10, 40], height: 20, baseline: 16);

        Assert.AreEqual(new LayoutRect(100, 50, 10, 20), text.Covers(new LayoutPoint(100, 50), 0, 1));
        Assert.AreEqual(new LayoutRect(130, 50, 10, 20), text.Covers(new LayoutPoint(100, 50), 1, 1), "the gap between them is no letter's");
        Assert.AreEqual(40, text.Width, "as far as its furthest letter reaches");
        Assert.AreEqual(16, text.Baseline);
    }

    [TestMethod]
    public void AStretchOfLettersThatStepBack_ReachesFromItsLeftmostToItsRightmost()
    {
        var text = new LayoutPlacedText("abc", [0, 20, 5], [10, 30, 15], height: 10, baseline: 8);

        Assert.AreEqual(new LayoutRect(0, 0, 30, 10), text.Covers(default, 0, 3));
        Assert.AreEqual(new LayoutRect(5, 0, 25, 10), text.Covers(default, 1, 2));
        Assert.IsTrue(text.Covers(default, 3, 1).IsEmpty, "past the last letter is nothing");
    }

    [TestMethod]
    public void ItsLineStaysAsPlaced_WhateverRoomItIsGiven()
    {
        var text = new LayoutPlacedText("ab", [0, 10], [10, 20], height: 10, baseline: 8);

        text.Bound(5, LayoutAlign.Right);

        Assert.AreEqual(new LayoutRect(10, 0, 10, 10), text.Covers(default, 1, 1));
        Assert.IsFalse(text.CutShort);
        Assert.AreEqual(LayoutAlign.Left, text.Align);
    }

    [TestMethod]
    public void EveryCharacterHasAStretch()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new LayoutPlacedText("abc", [0, 10], [10, 20], height: 10, baseline: 8));
    }
}
