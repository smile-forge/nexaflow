using Nexaflow.Interaction;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Console;

/// <summary>Up/Down command-history recall in the AI bar while a '>'-prefixed command targets the Console, over a shell that is not there.</summary>
[TestClass]
[CoversNode("console-bar-history-keys")]
public class TerminalKeyHistoryTests
{
    [TestMethod]
    public void HandleChatKey_NonConsoleText_NotHandled()
    {
        var vm = Consoles.Cmd();
        vm.SendCommand("dir");

        var r = vm.HandleChatKey(ConsoleKey.UpArrow, KeyModifiers.None, "hello", 5);

        Assert.IsFalse(r.Handled, "Up in a plain AI message should not be claimed by the terminal");
    }

    [TestMethod]
    public void HandleChatKey_Up_RecallsMostRecentCommand()
    {
        var vm = Consoles.Cmd();
        vm.SendCommand("first");
        vm.SendCommand("second");   // most recent

        var r = vm.HandleChatKey(ConsoleKey.UpArrow, KeyModifiers.None, ">", 1);

        Assert.IsTrue(r.Handled);
        Assert.AreEqual(">second", r.NewText);
    }

    [TestMethod]
    public void HandleChatKey_UpTwice_WalksToOlder()
    {
        var vm = Consoles.Cmd();
        vm.SendCommand("first");
        vm.SendCommand("second");

        vm.HandleChatKey(ConsoleKey.UpArrow, KeyModifiers.None, ">", 1);
        var r = vm.HandleChatKey(ConsoleKey.UpArrow, KeyModifiers.None, ">second", 7);

        Assert.AreEqual(">first", r.NewText);
    }

    [TestMethod]
    public void HandleChatKey_Down_ReturnsToEmptyPrompt()
    {
        var vm = Consoles.Cmd();
        vm.SendCommand("only");

        vm.HandleChatKey(ConsoleKey.UpArrow, KeyModifiers.None, ">", 1);            // ">only"
        var r = vm.HandleChatKey(ConsoleKey.DownArrow, KeyModifiers.None, ">only", 5);

        Assert.IsTrue(r.Handled);
        Assert.AreEqual(">", r.NewText);
    }

    [TestMethod]
    public void HandleChatKey_NewCommand_ResetsHistoryCursor()
    {
        var vm = Consoles.Cmd();
        vm.SendCommand("a");
        vm.SendCommand("b");
        vm.HandleChatKey(ConsoleKey.UpArrow, KeyModifiers.None, ">", 1);            // cursor at "b"
        vm.SendCommand("c");                                                         // resets; "c" most recent

        var r = vm.HandleChatKey(ConsoleKey.UpArrow, KeyModifiers.None, ">", 1);

        Assert.AreEqual(">c", r.NewText, "after sending a command, Up should recall it, not resume mid-history");
    }
}
