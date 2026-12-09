using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Common.Terminal;
using Nexaflow.IO.Terminal;
using NSubstitute;
using Nexaflow.IO.Terminal.Shells;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Console;

/// <summary>
/// A shell's life with no view (<see cref="TerminalSession"/>): started where it was asked to start with the environment's variables,
/// its bytes read with one decoder, what was typed before it was there kept, the size it is told kept in bounds; its output reaching the
/// display a frame at a time however many chunks came; its prompt known from its marks or from how its row reads; its folder taken from
/// its host whatever it prints; Enter at a prompt a command, Enter in a running program nothing kept.
/// </summary>
[TestClass]
[CoversNode("ioterm-session")]
public sealed class TerminalSessionTests
{
    private const string Esc = "\x1b";
    private const string St  = "\x1b\\";

    private readonly FakeTerminal _shell = new();
    private readonly List<Action> _queued = [];

    /// <summary>A UI thread that runs what it is handed at once.</summary>
    private static Task RunsAtOnce(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    /// <summary>A UI thread that holds what it is handed until <see cref="Pump"/>, as a busy one does while output pours.</summary>
    private Task Queues(Action action)
    {
        _queued.Add(action);
        return Task.CompletedTask;
    }

    private void Pump()
    {
        while (_queued.Count > 0)
        {
            var next = _queued[0];
            _queued.RemoveAt(0);
            next();
        }
    }

    private TerminalSession Cmd(string? folder = null, Func<Action, Task>? onUi = null)
        => new(_shell.AsCmd(folder ?? TestTemp.Root), onUi ?? RunsAtOnce, columns: 80, rows: 10);

    private void Says(string text) => _shell.Emit(Encoding.UTF8.GetBytes(text));

    [TestMethod]
    public async Task TheShellStartsWhereItWasAsked_WithTheVariablesLaidOver()
    {
        var folder = TestTemp.CreateSubdirectory("nexa-session-").FullName;
        using var session = Cmd(folder);

        await session.Start(new Dictionary<string, string> { ["NEXA_MODE"] = "build" });

        Assert.AreEqual(folder, _shell.Launched!.WorkingDirectory);
        Assert.AreEqual("build", _shell.Launched.Environment!["NEXA_MODE"]);
        Assert.AreEqual(folder, session.CurrentFolder);
        Assert.IsTrue(session.IsRunning);
    }

    [TestMethod]
    public async Task ACharacterSplitBetweenTwoReads_ArrivesWhole()
    {
        using var session = Cmd();
        await session.Start(null);

        _shell.Emit((byte)'c', (byte)'a', (byte)'f', 0xC3);
        _shell.Emit(0xA9);

        StringAssert.Contains(session.Display.ScreenText(), "café");
    }

    [TestMethod]
    public async Task ManyChunks_ReachTheDisplayAsOneFrame()
    {
        using var session = Cmd(onUi: Queues);
        await session.Start(null);
        Pump();
        int changes = 0;
        session.Display.Changed += (_, _) => changes++;

        for (int line = 0; line < 50; line++) Says($"line {line}\r\n");
        Assert.AreEqual(0, changes, "nothing reaches the display until the UI thread turns");
        Pump();

        Assert.AreEqual(1, changes, "fifty chunks, one frame");
        StringAssert.Contains(session.Display.Text(), "line 49");
    }

    [TestMethod]
    public async Task WhatWasTypedBeforeTheShellWasThere_ReachesItOnceItIs()
    {
        using var session = Cmd();
        session.Send("dir");
        Assert.AreEqual(string.Empty, _shell.Written);

        await session.Start(null);

        Assert.AreEqual("dir", _shell.Written);
    }

    [TestMethod]
    public async Task TheSizeTheShellIsTold_StaysInBounds_AndTheScreenTakesIt()
    {
        using var session = Cmd();
        await session.Start(null);

        session.Resize(132, 40);
        Assert.AreEqual((132, 40), _shell.Size);
        Assert.AreEqual(40, session.Display.ScreenRows);

        session.Resize(3, 1);
        Assert.AreEqual((TerminalSession.MinColumns, TerminalSession.MinRows), _shell.Size, "a collapsed pane still leaves the shell room");
    }

    [TestMethod]
    public async Task ASizeSettledBeforeTheShellStarted_IsTheOneItGets()
    {
        using var session = Cmd();
        session.Resize(100, 30);

        await session.Start(null);

        Assert.AreEqual((100, 30), _shell.Size);
    }

    [TestMethod]
    public async Task TheFolder_IsWhereTheHostSaysItIs_WhateverIsPrinted()
    {
        using var session = Cmd(@"C:\work");
        await session.Start(null);
        var moves = new List<string>();
        session.FolderMoved += moves.Add;
        _shell.WorkingDirectory = @"C:\work\src";

        Says($@"{Esc}]7;file://pc/C:/Windows{St}C:\Windows>");

        Assert.AreEqual(@"C:\work\src", session.CurrentFolder);
        CollectionAssert.AreEqual(new[] { @"C:\work\src" }, moves);
    }

    [TestMethod]
    [CoversNode("ioterm-transport")]
    public async Task AFolderTheHostNamesThatIsNoDrivePath_IsNotFollowed()
    {
        using var session = Cmd(@"C:\work");
        await session.Start(null);
        _shell.WorkingDirectory = "/home/adam";

        Says("x");

        Assert.AreEqual(@"C:\work", session.CurrentFolder, "cmd stands only in this computer's folders");
    }

    [TestMethod]
    public async Task ABarePromptBack_EndsTheCommand_AndTellsWhoListens()
    {
        using var session = Cmd(@"C:\work");
        await session.Start(null);
        var prompts = new List<bool>();
        session.PromptReturned += prompts.Add;

        session.SendCommand("dir");
        Assert.IsTrue(session.IsBusy);
        Says("file.txt\r\nC:\\work>");

        Assert.IsFalse(session.IsBusy);
        CollectionAssert.AreEqual(new[] { true }, prompts, "the shell's own prompt, showing its folder");
    }

    [TestMethod]
    public async Task AMarkingShell_SaysWhenItsPromptIsBack_AndWhenACommandRuns()
    {
        var files = TerminalFiles.With(_shell);
        using var session = new TerminalSession(TerminalShellRoute.ForLocationShell(files, $@"{TerminalFiles.Distro}\home\adam"), RunsAtOnce);
        await session.Start(null);

        Says($"{Esc}]133;C{St}");
        Assert.IsTrue(session.IsBusy);

        Says($"{Esc}]133;D;0{St}{Esc}]133;A{St}adam@probe:~$ {Esc}]133;B{St}");
        Assert.IsFalse(session.IsBusy);
        Assert.IsTrue(session.AtPrompt);
    }

    [TestMethod]
    public async Task EnterAtAPrompt_IsACommand_ReadFromWhereTypingStarted()
    {
        var files = TerminalFiles.With(_shell);
        using var session = new TerminalSession(TerminalShellRoute.ForLocationShell(files, $@"{TerminalFiles.Distro}\home\adam"), RunsAtOnce);
        await session.Start(null);
        var ran = new List<string>();
        session.CommandRan += ran.Add;
        Says($"{Esc}]133;A{St}adam@probe:~$ {Esc}]133;B{St}why is the disk full");

        session.Enter();
        Says("\r\n");

        Assert.AreEqual("\r", _shell.Written, "Enter and nothing else: the line is neither cleared nor judged");
        CollectionAssert.AreEqual(new[] { "why is the disk full" }, ran);
    }

    [TestMethod]
    public async Task EnterInARunningProgram_IsKeptNowhere()
    {
        var files = TerminalFiles.With(_shell);
        using var session = new TerminalSession(TerminalShellRoute.ForLocationShell(files, $@"{TerminalFiles.Distro}\home\adam"), RunsAtOnce);
        await session.Start(null);
        var ran = new List<string>();
        session.CommandRan += ran.Add;
        Says($"{Esc}]133;A{St}$ {Esc}]133;B{St}read -p pw{Esc}]133;C{St}\r\npw: hunter2");

        session.Enter();

        Assert.AreEqual(0, ran.Count, "a password is no command");
    }

    [TestMethod]
    public async Task ACommandSentToAHalfTypedPrompt_EmptiesTheLineFirst()
    {
        var files = TerminalFiles.With(_shell);
        using var session = new TerminalSession(TerminalShellRoute.ForLocationShell(files, $@"{TerminalFiles.Distro}\home\adam"), RunsAtOnce);
        await session.Start(null);
        Says($"{Esc}]133;A{St}$ {Esc}]133;B{St}rm -rf ");

        session.SendCommand("ls");

        Assert.AreEqual("\x05\x15ls\r", _shell.Written, "never 'rm -rf ls'");
    }

    [TestMethod]
    public async Task CtrlCInterrupts_AndCtrlBreakEndsTheForegroundProgram()
    {
        using var session = Cmd();
        await session.Start(null);
        session.SendCommand("ping localhost -n 30");

        session.Interrupt();
        Assert.IsFalse(session.IsBusy);
        session.TerminateForeground();

        Assert.AreEqual(1, _shell.Interrupts);
        Assert.AreEqual(1, _shell.ForegroundEnds);
    }

    [TestMethod]
    public async Task AShellThatFailsToStart_SaysSoOnTheDisplay()
    {
        var files = TerminalFiles.With(_shell);
        files.GetTerminalLauncherAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
             .Returns(ValueTask.FromException<ITerminalLauncher?>(
                 new LocationException(LocationError.Disconnected, TerminalFiles.Distro, "Probe is not running.")));
        using var session = new TerminalSession(TerminalShellRoute.ForLocationShell(files, $@"{TerminalFiles.Distro}\home"), RunsAtOnce);

        await session.Start(null);

        StringAssert.Contains(session.Display.Text(), "Probe is not running.");
        Assert.AreEqual(TerminalSession.FailureStyle, session.Display.LineAt(0).StyleAt(0));
    }

    [TestMethod]
    public async Task ColouredOutput_KeepsItsColours()
    {
        using var session = Cmd();
        await session.Start(null);

        Says($"{Esc}[32mPASSED{Esc}[0m");

        var line = session.Display.LineAt(session.Display.ScrollbackCount);
        Assert.AreEqual("PASSED", line.Words);
        Assert.AreEqual(Nexaflow.Terminal.TerminalColor.Palette(2), line.StyleAt(0).Foreground);
    }

    [TestMethod]
    public async Task ClosingTheSession_ClosesTheTransport()
    {
        var session = Cmd();
        await session.Start(null);

        session.Dispose();

        Assert.IsTrue(_shell.Disposed);
    }

    [TestMethod]
    public async Task APromptLongerThanTheScreen_IsStillAPrompt_AndWhatIsTypedAfterItIsTheCommand()
    {
        using var session = new TerminalSession(_shell.AsCmd(@"C:\work"), RunsAtOnce, columns: 20, rows: 5);
        await session.Start(null);
        var ran = new List<string>();
        session.CommandRan += ran.Add;
        session.SendCommand("cd deep");

        Says("\r\nC:\\a\\very\\long\\folder\\path>");
        Assert.IsFalse(session.IsBusy, "the prompt back, though it wraps past the width");

        Says("echo nexaflow");
        session.Enter();
        Says("\r\n");

        CollectionAssert.AreEqual(new[] { "cd deep", "echo nexaflow" }, ran, "the command, not the prompt's tail");
    }

    [TestMethod]
    public async Task EnterPressedBeforeTheShellEchoedTheLine_KeepsTheLineAsTheShellEchoesIt()
    {
        using var session = Cmd(@"C:\work");
        await session.Start(null);
        var ran = new List<string>();
        session.CommandRan += ran.Add;
        Says("C:\\work>");
        Says("e");

        session.Enter();
        Assert.AreEqual(0, ran.Count, "keys typed fast are not all on the screen yet: the line waits for its echo");
        Assert.IsTrue(session.IsBusy);

        Says("cho fast\r\nfast\r\n\r\nC:\\work>");

        CollectionAssert.AreEqual(new[] { "echo fast" }, ran);
        Assert.IsFalse(session.IsBusy);
    }
}
