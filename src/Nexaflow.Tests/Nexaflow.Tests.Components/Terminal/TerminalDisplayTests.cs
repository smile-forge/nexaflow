using System.Linq;
using Nexaflow.Terminal;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Terminal;

/// <summary>
/// The display a surface draws: caught up a frame at a time, its scrollback kept to a bound with the oldest let go, every line numbered so
/// a place stays on its words, a line unchanged staying the same object, and the text of the screen, the whole or a stretch.
/// </summary>
[TestClass]
[CoversNode("terminal-display")]
public sealed class TerminalDisplayTests
{
    private static (TerminalScreen Screen, TerminalDisplay Display) Showing(int capacity = 100, int columns = 20, int rows = 3)
    {
        var screen  = new TerminalScreen(columns, rows);
        var display = new TerminalDisplay(capacity);
        display.Apply(screen.TakeFrame());
        return (screen, display);
    }

    private static void Feed(TerminalScreen screen, TerminalDisplay display, string output)
    {
        screen.Feed(output);
        display.Apply(screen.TakeFrame());
    }

    [TestMethod]
    public void TheScreenFollowsTheScrollback_OneListOfLines()
    {
        var (screen, display) = Showing(rows: 2);

        Feed(screen, display, "a\r\nb\r\nc");

        Assert.AreEqual(1, display.ScrollbackCount);
        Assert.AreEqual(3, display.LineCount);
        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, Enumerable.Range(0, 3).Select(i => display.LineAt(i).Words).ToArray());
        Assert.AreEqual(2, display.CursorLine);
    }

    [TestMethod]
    public void PastItsBound_TheOldestLinesGo_AndEveryLineKeepsItsNumber()
    {
        var (screen, display) = Showing(capacity: 3, rows: 1);
        var dropped = 0;
        display.Changed += (_, change) => dropped += change.Dropped;

        Feed(screen, display, "1\r\n2\r\n3\r\n4\r\n5\r\n6");

        Assert.AreEqual(3, display.ScrollbackCount);
        Assert.AreEqual(2, display.FirstLineNumber, "lines 0 and 1 went");
        Assert.AreEqual(2, dropped);
        Assert.AreEqual("3", display.LineNumbered(2)!.Words, "a line is found by its number however many went before it");
        Assert.IsNull(display.LineNumbered(1));
    }

    [TestMethod]
    public void ARowNoOneWrote_StaysTheSameLine()
    {
        var (screen, display) = Showing(rows: 3);
        Feed(screen, display, "keep\r\n");
        var kept = display.LineAt(0);

        Feed(screen, display, "more");

        Assert.AreSame(kept, display.LineAt(0), "what draws it shaped it once, and keeps that");
    }

    [TestMethod]
    public void AStretch_ReadsFromColumnToColumn_LineByLine()
    {
        var (screen, display) = Showing(rows: 3);
        Feed(screen, display, "hello world\r\nsecond line\r\nthird");

        var text = display.TextBetween(new TerminalPoint(0, 6), new TerminalPoint(1, 6));

        Assert.AreEqual("world\nsecond", text);
        Assert.AreEqual(text, display.TextBetween(new TerminalPoint(1, 6), new TerminalPoint(0, 6)), "either way round");
    }

    [TestMethod]
    public void TheScreensText_StopsAtItsLastWordsOrTheCursor()
    {
        var (screen, display) = Showing(rows: 5);
        Feed(screen, display, "C:\\work>dir\r\nfile.txt\r\n");

        Assert.AreEqual("C:\\work>dir\nfile.txt", display.ScreenText());
        Assert.AreEqual("C:\\work>dir\nfile.txt", display.Text());
    }

    [TestMethod]
    public void ANote_JoinsTheScrollback_InItsOwnPen()
    {
        var (_, display) = Showing();
        var red = new TerminalStyle(TerminalColor.Palette(1), TerminalColor.Default, TerminalAttributes.None);

        display.Note("[PTY] it failed", red);

        Assert.AreEqual("[PTY] it failed", display.LineAt(0).Words);
        Assert.AreEqual(red, display.LineAt(0).StyleAt(0));
    }

    [TestMethod]
    public void WhatJoinedTheScrollbackSinceANumber_IsReadBack()
    {
        var (screen, display) = Showing(rows: 1);
        Feed(screen, display, "before\r\n");
        var mark = display.ScrollbackEnd;

        Feed(screen, display, "one\r\ntwo\r\n");

        CollectionAssert.AreEqual(new[] { "one", "two" }, display.ScrollbackSince(mark).ToArray());
    }

    [TestMethod]
    public void ClearingTheScrollback_KeepsTheScreen_AndMovesTheNumbersOn()
    {
        var (screen, display) = Showing(rows: 1);
        Feed(screen, display, "a\r\nb\r\nprompt>");

        display.ClearScrollback();

        Assert.AreEqual(0, display.ScrollbackCount);
        Assert.AreEqual("prompt>", display.LineAt(0).Words);
        Assert.AreEqual(2, display.FirstLineNumber);
    }

    [TestMethod]
    public void AResize_TellsTheDisplayTheNewHeight()
    {
        var (screen, display) = Showing(rows: 3);
        var resized = false;
        display.Changed += (_, change) => resized |= change.Resized;

        screen.Resize(20, 6);
        display.Apply(screen.TakeFrame());

        Assert.IsTrue(resized);
        Assert.AreEqual(6, display.ScreenRows);
    }
}
