using Avalonia.Input;
using Nexaflow.Terminal;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Terminal;

namespace Nexaflow.Tests.Visuals.Avalonia.Terminal;

/// <summary>What a terminal sends for a key that is no character, and for a paste — as xterm does, in the form the program asked for.</summary>
[TestClass]
[CoversNode("avterm-input")]
public sealed class TerminalKeySequencesTests
{
    private static string? Sent(Key key, KeyModifiers modifiers = KeyModifiers.None, TerminalModes modes = TerminalModes.None, string? symbol = null)
        => TerminalKeySequences.Encode(key, modifiers, modes, symbol);

    [TestMethod]
    public void TheArrows_AreSentPlain_OrInTheApplicationFormAProgramAsksFor()
    {
        Assert.AreEqual("\x1b[A", Sent(Key.Up));
        Assert.AreEqual("\x1bOA", Sent(Key.Up, modes: TerminalModes.ApplicationCursorKeys), "vi, less and readline ask for ESC O");
        Assert.AreEqual("\x1b[H", Sent(Key.Home));
        Assert.AreEqual("\x1bOF", Sent(Key.End, modes: TerminalModes.ApplicationCursorKeys));
    }

    [TestMethod]
    public void AModifierHeld_IsSentWithTheKey()
    {
        Assert.AreEqual("\x1b[1;5C", Sent(Key.Right, KeyModifiers.Control), "Ctrl+Right moves a word in a shell");
        Assert.AreEqual("\x1b[1;2A", Sent(Key.Up, KeyModifiers.Shift, TerminalModes.ApplicationCursorKeys), "a modified key is never the application form");
        Assert.AreEqual("\x1b[3;5~", Sent(Key.Delete, KeyModifiers.Control));
    }

    [TestMethod]
    public void CtrlWithALetter_IsItsControlCode_ButCtrlAltIsAltGrTyping()
    {
        Assert.AreEqual("\x03", Sent(Key.C, KeyModifiers.Control), "Ctrl+C is the interrupt");
        Assert.AreEqual("\x04", Sent(Key.D, KeyModifiers.Control));
        Assert.IsNull(Sent(Key.Q, KeyModifiers.Control | KeyModifiers.Alt), "AltGr+Q types @ on a German layout: it arrives as text");
    }

    [TestMethod]
    public void AltWithACharacter_IsEscapeBeforeIt()
        => Assert.AreEqual("\x1b" + "b", Sent(Key.B, KeyModifiers.Alt, symbol: "b"), "Meta+b moves back a word in readline");

    [TestMethod]
    public void EditingAndFunctionKeys_AreSentAsXtermSendsThem()
    {
        Assert.AreEqual("\x7f", Sent(Key.Back));
        Assert.AreEqual("\b", Sent(Key.Back, KeyModifiers.Control));
        Assert.AreEqual("\t", Sent(Key.Tab));
        Assert.AreEqual("\x1b[Z", Sent(Key.Tab, KeyModifiers.Shift));
        Assert.AreEqual("\x1bOP", Sent(Key.F1));
        Assert.AreEqual("\x1b[15~", Sent(Key.F5));
        Assert.AreEqual("\x1b[24~", Sent(Key.F12));
        Assert.AreEqual("\x1b[5~", Sent(Key.PageUp));
    }

    [TestMethod]
    public void APrintableKey_IsNotAKeyHere()
        => Assert.IsNull(Sent(Key.A), "it arrives as text, through the layout and the IME");

    [TestMethod]
    public void APaste_PressesEnterAtItsLineEnds_AndGoesBetweenBracketsWhenAsked()
    {
        Assert.AreEqual("a\rb\r", TerminalKeySequences.Paste("a\r\nb\n", TerminalModes.None));
        Assert.AreEqual("\x1b[200~ls\rrm x\x1b[201~", TerminalKeySequences.Paste("ls\nrm x", TerminalModes.BracketedPaste));
        Assert.AreEqual("\x1b[200~evil\x1b[201~", TerminalKeySequences.Paste("evil\x1b[201~", TerminalModes.BracketedPaste),
                        "a paste cannot end its own brackets early");
    }
}
