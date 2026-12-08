using System.Linq;
using Nexaflow.Terminal;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Terminal;

/// <summary>
/// What Select Graphic Rendition does to the cells written after it: the 16 named colours, the 256-colour palette and 24-bit colour,
/// in both spellings programs send, the attributes and their resets — and what an erase keeps. The words read back the same as before;
/// only the pens are new.
/// </summary>
[TestClass]
[CoversNode("terminal-colours")]
public sealed class TerminalColourTests
{
    private const string Esc = "\x1b";

    private static TerminalLine Written(string output)
    {
        var screen = new TerminalScreen(40, 5);
        screen.Feed(output);
        return screen.LineAt(0);
    }

    [TestMethod]
    public void ANamedColour_PensWhatFollows_UntilItIsReset()
    {
        var line = Written($"plain {Esc}[31mred{Esc}[0m back");

        Assert.AreEqual("plain red back", line.Words, "the words are what they always were");
        Assert.AreEqual(TerminalColor.Default, line.StyleAt(0).Foreground);
        Assert.AreEqual(TerminalColor.Palette(1), line.StyleAt(6).Foreground);
        Assert.AreEqual(TerminalStyle.Default, line.StyleAt(10), "SGR 0 goes back to the default pen");
        Assert.AreEqual(3, line.Runs.Count, "one run a pen");
    }

    [TestMethod]
    [DataRow("38;5;208", TerminalColorKind.Palette, DisplayName = "256 colours, semicolons")]
    [DataRow("38:5:208", TerminalColorKind.Palette, DisplayName = "256 colours, colons")]
    [DataRow("38;2;10;20;30", TerminalColorKind.Rgb, DisplayName = "24-bit, semicolons")]
    [DataRow("38:2::10:20:30", TerminalColorKind.Rgb, DisplayName = "24-bit, colons with the colour space left empty")]
    [DataRow("38:2:10:20:30", TerminalColorKind.Rgb, DisplayName = "24-bit, colons without the colour space")]
    public void AnExtendedColour_IsReadInEitherSpelling(string parameters, TerminalColorKind kind)
    {
        var color = Written($"{Esc}[{parameters}mx").StyleAt(0).Foreground;

        Assert.AreEqual(kind, color.Kind);
        if (kind == TerminalColorKind.Palette) Assert.AreEqual(208, color.Index);
        else Assert.AreEqual((10, 20, 30), (color.Red, color.Green, color.Blue));
    }

    [TestMethod]
    public void BrightAndBackgroundColours_HaveTheirOwnCodes()
    {
        var style = Written($"{Esc}[92;104mx").StyleAt(0);

        Assert.AreEqual(TerminalColor.Palette(10), style.Foreground, "90–97 are the bright eight");
        Assert.AreEqual(TerminalColor.Palette(12), style.Background, "100–107 their backgrounds");
    }

    [TestMethod]
    public void Attributes_AreSetAndClearedOneByOne()
    {
        var line = Written($"{Esc}[1;3;4mA{Esc}[22mB{Esc}[23;24mC{Esc}[7;9mD{Esc}[27;29mE");

        Assert.IsTrue(line.StyleAt(0).Has(TerminalAttributes.Bold | TerminalAttributes.Italic | TerminalAttributes.Underline));
        Assert.IsFalse(line.StyleAt(1).Has(TerminalAttributes.Bold), "22 ends bold");
        Assert.IsTrue(line.StyleAt(1).Has(TerminalAttributes.Italic | TerminalAttributes.Underline));
        Assert.AreEqual(TerminalAttributes.None, line.StyleAt(2).Attributes);
        Assert.IsTrue(line.StyleAt(3).Has(TerminalAttributes.Inverse | TerminalAttributes.Strikethrough));
        Assert.AreEqual(TerminalAttributes.None, line.StyleAt(4).Attributes);
    }

    [TestMethod]
    public void AnEmptyParameter_IsNought_AndAnUnknownOneIsPassedOver()
    {
        Assert.AreEqual(TerminalStyle.Default, Written($"{Esc}[31m{Esc}[mx").StyleAt(0), "ESC [ m resets");
        Assert.AreEqual(TerminalStyle.Default, Written($"{Esc}[31;mx").StyleAt(0), "an empty parameter is 0");
        Assert.AreEqual(TerminalColor.Palette(2), Written($"{Esc}[73;32mx").StyleAt(0).Foreground, "73 means nothing here; 32 still counts");
    }

    [TestMethod]
    public void AnEraseKeepsThePensBackground_AndAPaintedBarKeepsItsWidth()
    {
        var line = Written($"{Esc}[44m{Esc}[K{Esc}[0mok");

        Assert.AreEqual("ok", line.Words);
        Assert.AreEqual(40, line.Text.Length, "the blue bar the erase painted runs the width of the screen");
        Assert.AreEqual(TerminalColor.Palette(4), line.StyleAt(30).Background);
    }

    [TestMethod]
    public void APrivateSequenceEndingInM_IsNoColour()
        => Assert.AreEqual(TerminalStyle.Default, Written($"{Esc}[>4;1mx").StyleAt(0), "xterm's modifyOtherKeys is no pen");

    [TestMethod]
    public void TheCursorKeysAndPasteModes_AreKept()
    {
        var screen = new TerminalScreen(20, 3);
        screen.Feed($"{Esc}[?1h{Esc}[?2004h");
        Assert.AreEqual(TerminalModes.ApplicationCursorKeys | TerminalModes.BracketedPaste, screen.TakeFrame().Modes);

        screen.Feed($"{Esc}[?1l");
        Assert.AreEqual(TerminalModes.BracketedPaste, screen.Modes);
    }

    [TestMethod]
    public void TheCursorShownOrHidden_IsKept()
    {
        var screen = new TerminalScreen(20, 3);
        screen.Feed($"{Esc}[?25l");
        Assert.IsFalse(screen.TakeFrame().CursorVisible);
        screen.Feed($"{Esc}[?25h");
        Assert.IsTrue(screen.CursorVisible);
    }

    [TestMethod]
    public void ACursorSaved_RestoresItsPenToo()
    {
        var line = Written($"{Esc}[31m{Esc}7{Esc}[0m{Esc}8x");

        Assert.AreEqual(TerminalColor.Palette(1), line.StyleAt(0).Foreground, "DECSC keeps the pen, DECRC gives it back");
    }

    [TestMethod]
    public void AFrame_CarriesOnlyTheRowsWrittenSinceTheLast()
    {
        var screen = new TerminalScreen(20, 5);
        Assert.AreEqual(5, screen.TakeFrame().Changed.Count, "the first frame reads every row");

        screen.Feed($"{Esc}[3;1Hthird");
        var frame = screen.TakeFrame();

        CollectionAssert.AreEqual(new[] { 2 }, frame.Changed.Select(change => change.Row).ToArray());
        Assert.AreEqual("third", frame.Changed[0].Line.Words);
        Assert.AreEqual(0, screen.TakeFrame().Changed.Count, "nothing written, nothing to read");
    }

    [TestMethod]
    public void ALineThatScrollsOff_LeavesInTheFrame_ColoursAndAll()
    {
        var screen = new TerminalScreen(20, 2);
        screen.TakeFrame();
        screen.Feed($"{Esc}[32mone{Esc}[0m\r\ntwo\r\nthree");

        var frame = screen.TakeFrame();

        Assert.AreEqual("one", frame.Scrolled.Single().Words);
        Assert.AreEqual(TerminalColor.Palette(2), frame.Scrolled.Single().StyleAt(0).Foreground);
        Assert.AreEqual(2, frame.Changed.Count, "scrolling moved both rows");
    }

    [TestMethod]
    public void ALineThatRunsPastTheWidth_IsReadWhole_AndOnlyThat()
    {
        var screen = new TerminalScreen(10, 5);
        screen.Feed("exactly10!\r\nC:\\long\\folder>echo hi");

        Assert.AreEqual("hi", screen.CursorRowText.Split('>')[^1].Split(' ')[^1], "the cursor's row is the wrapped tail");
        Assert.AreEqual("C:\\long\\folder>echo hi", screen.CursorLineText,
                        "the rows it ran on from are part of the line; a full row ended by a line feed is not");
    }
}
