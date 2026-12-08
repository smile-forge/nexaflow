using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Nexaflow.Interaction;
using Nexaflow.Terminal;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Automation.Text;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Terminal;

using KeyModifiers = Avalonia.Input.KeyModifiers;

namespace Nexaflow.Tests.Visuals.Avalonia.Terminal;

/// <summary>
/// The terminal surface on Avalonia's headless platform: it tells the page how many cells fit, draws only the lines in view and shapes a
/// line once, follows the output down and stays put when scrolled back, sends what is typed as a terminal sends it, copies what is picked
/// out, pastes between a program's brackets, reads as a document to UI Automation, and draws the named colours in the theme's.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("visuals-avalonia-terminal")]
public sealed class NexaTerminalSurfaceTests
{
    /// <summary>Where the surface's input goes, kept to be read back.</summary>
    private sealed class Recording : ITerminalInput
    {
        public List<string> Typed { get; } = [];
        public List<string> Pressed { get; } = [];
        public int Enters { get; private set; }
        public int Breaks { get; private set; }
        public List<(int Columns, int Rows)> Sizes { get; } = [];

        public void Type(string text) => Typed.Add(text);
        public void Press(string sequence) => Pressed.Add(sequence);
        public void Enter() => Enters++;
        public void TerminateForeground() => Breaks++;
        public void Resize(int columns, int rows) => Sizes.Add((columns, rows));
    }

    /// <summary>A screen of <paramref name="rows"/> rows fed <paramref name="lines"/> numbered lines, and the display caught up with it.</summary>
    private static (TerminalScreen Screen, TerminalDisplay Display) Lines(int lines, int rows = 10)
    {
        var screen  = new TerminalScreen(60, rows);
        var display = new TerminalDisplay(1000);
        for (int at = 0; at < lines; at++) screen.Feed($"line {at}\r\n");
        display.Apply(screen.TakeFrame());
        return (screen, display);
    }

    private static NexaTerminalSurface Surface(TerminalDisplay display, Recording input)
        => new() { Display = display, Input = input, FontSize = 12, Padding = new Thickness(4) };

    private static void PressKey(Control target, Key key, KeyModifiers modifiers = KeyModifiers.None, string? symbol = null)
        => target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, KeySymbol = symbol });

    private static void Text(Control target, string text)
        => target.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text });

    [TestMethod]
    [CoversNode("avterm-scrollback")]
    public void ThePageIsToldHowManyCellsFit_OnceTheyAreKnown() => AvaloniaSession.Run(() =>
    {
        var input   = new Recording();
        var surface = Surface(Lines(3).Display, input);

        Themed.Showing(surface, _ =>
        {
            var (columns, rows) = surface.Cells;
            Assert.IsTrue(columns > 20 && rows > 5, $"a 400×400 view holds a fair grid, not {columns}×{rows}");
            CollectionAssert.AreEqual(new[] { (columns, rows) }, input.Sizes, "told once, as soon as the first layout knows");
        });
    });

    [TestMethod]
    [CoversNode("avterm-drawing")]
    public void OnlyTheLinesInView_AreShaped_AndALineUnchangedIsNotShapedAgain() => AvaloniaSession.Run(() =>
    {
        var (screen, display) = Lines(500);
        var surface = Surface(display, new Recording());

        Themed.Showing(surface, window =>
        {
            window.CaptureRenderedFrame();
            int shaped = surface.ShapedLines;
            Assert.IsTrue(shaped > 0 && shaped <= surface.Cells.Rows + 1, $"{shaped} lines shaped for a view of {surface.Cells.Rows}");

            var top = display.LineAt(surface.FirstShownLine);
            screen.Feed("x");
            display.Apply(screen.TakeFrame());
            window.CaptureRenderedFrame();

            Assert.AreSame(top, display.LineAt(surface.FirstShownLine), "the top line was not written");
            Assert.IsTrue(surface.ShapedLines <= surface.Cells.Rows + 1, "and what left the view was let go");
        }, height: 300);
    });

    [TestMethod]
    [CoversNode("avterm-scrollback")]
    public void TheViewFollowsTheOutputDown_AndStaysPutWhenScrolledBack() => AvaloniaSession.Run(() =>
    {
        var (screen, display) = Lines(200);
        var surface = Surface(display, new Recording());

        Themed.Showing(surface, _ =>
        {
            Assert.IsTrue(surface.IsFollowing);
            Assert.AreEqual(display.LineCount - surface.Cells.Rows, surface.FirstShownLine, "at the bottom");

            surface.ScrollTo(10);
            var shown = display.LineAt(10);
            for (int at = 0; at < 30; at++) screen.Feed($"more {at}\r\n");
            display.Apply(screen.TakeFrame());

            Assert.IsFalse(surface.IsFollowing);
            Assert.AreSame(shown, display.LineAt(surface.FirstShownLine), "scrolled back, the view stays on what it shows");

            Text(surface, "x");
            Assert.IsTrue(surface.IsFollowing, "typing brings it back down");
        });
    });

    [TestMethod]
    [CoversNode("avterm-input")]
    public void WhatIsTyped_GoesToThePage_AsATerminalSendsIt() => AvaloniaSession.Run(() =>
    {
        var (screen, display) = Lines(1);
        var input   = new Recording();
        var surface = Surface(display, input);

        Themed.Showing(surface, _ =>
        {
            Text(surface, "dir");
            PressKey(surface, Key.Enter);
            PressKey(surface, Key.Up);
            PressKey(surface, Key.C, KeyModifiers.Control);
            PressKey(surface, Key.Cancel, KeyModifiers.Control);
            Text(surface, "\u0003");

            screen.Feed("\x1b[?1h");
            display.Apply(screen.TakeFrame());
            PressKey(surface, Key.Up);

            CollectionAssert.AreEqual(new[] { "dir" }, input.Typed, "a control character arrives as its key, never twice");
            Assert.AreEqual(1, input.Enters);
            CollectionAssert.AreEqual(new[] { "\x1b[A", "\x03", "\x1bOA" }, input.Pressed, "Ctrl+C with nothing picked out is the interrupt");
            Assert.AreEqual(1, input.Breaks, "Ctrl+Break ends what would not stop");
        });
    });

    [TestMethod]
    [CoversNode("avterm-selection")]
    public void WhatIsPickedOut_IsCopied_AndCtrlCCopiesRatherThanInterrupts() => AvaloniaSession.Run(() =>
    {
        var (_, display) = Lines(3);
        var input     = new Recording();
        var surface   = Surface(display, input);
        var clipboard = new MemoryClipboard();

        Themed.Showing(surface, window =>
        {
            ClipboardRouter.SetClipboard(window, clipboard);
            surface.SelectAll();
            StringAssert.StartsWith(surface.SelectedText, "line 0\nline 1\nline 2");

            PressKey(surface, Key.C, KeyModifiers.Control);

            Assert.AreEqual(0, input.Pressed.Count, "with something picked out, Ctrl+C copies");
            StringAssert.StartsWith(clipboard.Held!.Text(), "line 0\nline 1");
            Assert.IsFalse(surface.HasSelection, "and lets go of it");
        });
    });

    [TestMethod]
    [CoversNode("avterm-selection")]
    public void ADrag_PicksOutCharacters_FromWhereItBegan() => AvaloniaSession.Run(() =>
    {
        var (_, display) = Lines(3);
        var surface = Surface(display, new Recording());

        Themed.Showing(surface, window =>
        {
            surface.ScrollTo(0);
            var (width, height) = surface.CellSize;
            Point At(int column, int line) => new(4 + (column * width), 4 + (line * height) + (height / 2));

            window.MouseDown(At(0, 0), MouseButton.Left);
            window.MouseMove(At(4, 1));
            window.MouseUp(At(4, 1), MouseButton.Left);

            Assert.AreEqual("line 0\nline", surface.SelectedText);
        });
    });

    [TestMethod]
    [CoversNode("avterm-input")]
    public void APaste_IsTyped_BetweenTheProgramsBracketsWhenItAskedForThem() => AvaloniaSession.Run(() =>
    {
        var (screen, display) = Lines(1);
        var input   = new Recording();
        var surface = Surface(display, input);

        Themed.Showing(surface, _ =>
        {
            surface.PasteAsync(ComposedPayload.OfText("ls\nexit")).GetAwaiter().GetResult();
            screen.Feed("\x1b[?2004h");
            display.Apply(screen.TakeFrame());
            surface.PasteAsync(ComposedPayload.OfText("ls\nexit")).GetAwaiter().GetResult();

            CollectionAssert.AreEqual(new[] { "ls\rexit", "\x1b[200~ls\rexit\x1b[201~" }, input.Typed);
        });
    });

    [TestMethod]
    [CoversNode("avterm-automation")]
    public void ToUiAutomation_ItIsADocument_ReadALineAtATime() => AvaloniaSession.Run(() =>
    {
        var (_, display) = Lines(3);
        var surface = Surface(display, new Recording());

        Themed.Showing(surface, _ =>
        {
            var peer = ControlAutomationPeer.CreatePeerForElement(surface);
            Assert.AreEqual(AutomationControlType.Document, peer.GetAutomationControlType());

            var value = (IValueProvider)peer;
            StringAssert.StartsWith(value.Value, "line 0\nline 1\nline 2");
            Assert.IsTrue(value.IsReadOnly, "what goes to the shell is typed, never set");

            var text = (ITextPatternProvider)peer;
            var line = text.DocumentRange.Clone();
            line.MoveEndpointByRange(TextRangeEndpoint.End, line, TextRangeEndpoint.Start);
            line.ExpandToEnclosingUnit(TextRangeUnit.Line);
            Assert.AreEqual("line 0\n", line.GetText(-1));

            Assert.AreEqual(1, line.Move(TextRangeUnit.Line, 1));
            Assert.AreEqual("line 1\n", line.GetText(-1));
            Assert.IsNotNull(text.DocumentRange.FindText("line 2", backward: false, ignoreCase: false));
        });
    });

    [TestMethod]
    [CoversNode("avterm-drawing")]
    public void TheNamedColours_AreTheThemes() => AvaloniaSession.Run(() =>
    {
        var surface = Surface(new TerminalDisplay(), new Recording());
        var window  = Themed.Window(surface);
        window.Resources["Swatch.Red"] = new SolidColorBrush(Color.Parse("#C00000"));
        window.Resources["TextBrush"]  = new SolidColorBrush(Colors.White);
        window.Resources["BgBrush"]    = new SolidColorBrush(Colors.Black);
        window.Show();
        try
        {
            var inks = TerminalInks.Read(surface, window.ActualThemeVariant);
            var red  = new TerminalStyle(TerminalColor.Palette(1), TerminalColor.Default, TerminalAttributes.None);

            Assert.AreEqual(Color.Parse("#C00000"), ((ISolidColorBrush)inks.Foreground(red)).Color, "red is the theme's red");
            Assert.AreEqual(Colors.Black, ((ISolidColorBrush)inks.Foreground(red with { Attributes = TerminalAttributes.Inverse })).Color,
                            "inverted, the default background becomes the text: the page's colour");
            Assert.IsNull(inks.Background(TerminalStyle.Default), "the page's own background is not drawn over");
            var black = ((ISolidColorBrush)inks.Foreground(new TerminalStyle(TerminalColor.Palette(0), default, default))).Color;
            Assert.IsTrue(black.R < 40 && black.G < 40 && black.B < 40, $"black is the darker of the page and the text, not {black}");
        }
        finally { window.Close(); }
    });
}
