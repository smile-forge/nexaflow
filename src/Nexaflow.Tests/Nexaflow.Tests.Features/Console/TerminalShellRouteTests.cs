using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Console;
using Nexaflow.Features.Console.ViewModels;
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Common.Terminal;
using Nexaflow.Tests.Fixtures;
using Nexaflow.IO.Terminal;
using Nexaflow.IO.Terminal.Shells;
using NSubstitute;

namespace Nexaflow.Tests.Features.Console;

/// <summary>
/// The shell a terminal runs is the one that reaches its folder. On a location with a shell it is the location's own, handed
/// the folder as the file system names it and spoken to in its dialect: its host says where it is, whatever it prints, its
/// marks say when a prompt is back (OSC 133), and a <c>cd</c> to it names the location's path. Anywhere else it is the local shell, started where this
/// disk holds the folder — or in the profile when no disk does. A location that cannot be reached says so in the terminal. The pages over
/// those shells — the WSL shell and the Console — follow the folder their host names, never one printed, and keep what is typed at a
/// prompt as history while what a running program is given stays nowhere.
/// </summary>
[TestClass]
[CoversNode("wslshell-shell")]
public sealed class TerminalShellRouteTests
{
    private const string Esc = "\x1b";
    private const string St  = "\x1b\\";

    private readonly FakeTerminal _distro = new();
    private readonly FakeTerminal _local  = new();
    private readonly IShellServices _shell = Consoles.RunningShell();

    private static Task RunsAtOnce(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    private TerminalShellRoute RouteFor(string? folder)
    {
        var files = TerminalFiles.With(_distro);
        return folder is not null && folder.StartsWith(TerminalFiles.Distro, StringComparison.OrdinalIgnoreCase)
            ? TerminalShellRoute.ForLocationShell(files, folder)
            : TerminalShellRoute.ForThisComputer(files, folder, _local, new CmdShellDialect(files));
    }

    private async Task<TerminalSession> SessionOn(string? folder)
    {
        var session = new TerminalSession(RouteFor(folder), RunsAtOnce);
        await session.Start(null);
        return session;
    }

    private async Task<WslShellViewModel> DistroShellOn(string folder)
    {
        var page = Nexaflow.Tests.Features.Wsl.DistroShells.Open(RouteFor(folder), _shell, Substitute.For<IAIService>(), new Nexaflow.Features.Wsl.WslConfig());
        await page.ShellStarted;
        return page;
    }

    private async Task<ConsoleViewModel> ConsoleOn(string folder)
    {
        var route = RouteFor(folder);
        var page  = new ConsoleViewModel(new ConsoleConfig(), route, route.Files, _shell, Substitute.For<IAIService>(), null);
        await page.ShellStarted;
        return page;
    }

    private void DistroSays(string text) => _distro.Emit(Encoding.UTF8.GetBytes(text));

    [TestMethod]
    public async Task AFolderOnALocationWithAShell_StartsThatLocationsShellThere_InItsDialect()
    {
        var folder = $@"{TerminalFiles.Distro}\home\adam";

        using var session = await SessionOn(folder);

        Assert.AreEqual(folder, _distro.Launched!.WorkingDirectory, "the file system's path: the location names its own");
        Assert.IsNull(_local.Launched, "no local shell starts");
        Assert.IsInstanceOfType<PosixShellDialect>(session.Dialect);
    }

    [TestMethod]
    public async Task AFolderOnThisDisk_StartsTheLocalShellThere()
    {
        using var session = await SessionOn(@"C:\work");

        Assert.AreEqual(@"C:\work", _local.Launched!.WorkingDirectory);
        Assert.AreEqual(@"C:\work", session.CurrentFolder);
        Assert.IsNull(_distro.Launched);
    }

    [TestMethod]
    public async Task AMountedFolder_StartsTheLocalShellWhereTheDiskHoldsIt()
    {
        using var session = await SessionOn($@"{TerminalFiles.Docs}\notes");

        Assert.AreEqual($@"{TerminalFiles.DocsOnDisk}\notes", _local.Launched!.WorkingDirectory);
    }

    [TestMethod]
    public async Task AFolderNoShellReaches_StartsTheLocalShellInTheProfile()
    {
        using var session = await SessionOn($@"{TerminalFiles.Nas}\srv");

        Assert.AreEqual(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), _local.Launched!.WorkingDirectory);
        Assert.IsNull(_distro.Launched);
    }

    [TestMethod]
    public void ThisComputersShell_NeverStartsInADistrosFolder()
    {
        var route = TerminalShellRoute.ForThisComputer(TerminalFiles.With(_distro), $@"{TerminalFiles.Distro}\home", _local, new CmdShellDialect());

        Assert.AreEqual(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), route.StartFolder, "cmd cannot stand in a distro");
        Assert.AreSame(_local, route.Launcher);
    }

    [TestMethod]
    public async Task ALocationThatCannotBeReached_SaysSoInTheTerminal()
    {
        var files = TerminalFiles.With(_distro);
        files.GetTerminalLauncherAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
             .Returns(ValueTask.FromException<ITerminalLauncher?>(
                 new LocationException(LocationError.Disconnected, TerminalFiles.Distro, "Probe is not running.")));
        using var session = new TerminalSession(TerminalShellRoute.ForLocationShell(files, $@"{TerminalFiles.Distro}\home"), RunsAtOnce);

        await session.Start(null);

        StringAssert.Contains(session.Display.Text(), "Probe is not running.", "the failure is shown where the shell would be");
        Assert.IsNull(_local.Launched, "no other shell stands in for the location's");
    }

    [TestMethod]
    public async Task TheShellFollowsTheFolderTheLocationsHostNames_AndKnowsWhenItsPromptIsBack()
    {
        using var session = await SessionOn($@"{TerminalFiles.Distro}\home\adam");
        _distro.WorkingDirectory = "/srv/a b/x:y";

        DistroSays($"{Esc}]133;D;0{St}{Esc}]133;A{St}adam@probe:/srv$ {Esc}]133;B{St}");

        Assert.AreEqual($@"{TerminalFiles.Distro}\srv\a b\x%3Ay", session.CurrentFolder);
        Assert.IsFalse(session.IsBusy, "the prompt is back");
    }

    [TestMethod]
    public async Task ACommandRunsOnceItsOutputStarts()
    {
        using var session = await SessionOn($@"{TerminalFiles.Distro}\home\adam");

        DistroSays($"{Esc}]133;C{St}");

        Assert.IsTrue(session.IsBusy);
    }

    [TestMethod]
    public async Task AFolderALocationsShellPrints_IsNotItsFolder()
    {
        var start = $@"{TerminalFiles.Distro}\home\adam";
        using var page = await DistroShellOn(start);
        page.Tab = new Page();

        DistroSays($"{Esc}]7;file://probe/{St}{Esc}]133;A{St}root@probe:/# {Esc}]133;B{St}");

        Assert.AreEqual(start, page.CurrentPath);
        CollectionAssert.AreEqual(new[] { start }, page.GetContextGrant().Folders.ToArray());
        Assert.AreEqual(start, page.Tab.PageParams!["path"], "nor the folder the tab reopens at");
    }

    [TestMethod]
    [DataRow(@"C:\Windows>", DisplayName = "a prompt")]
    [DataRow(@"PS C:\Windows>", DisplayName = "PowerShell's prompt")]
    [DataRow("\x1b]7;file://pc/C:/Windows\x1b\\", DisplayName = "a folder report")]
    public async Task AFolderCmdPrints_IsNotItsFolder(string printed)
    {
        using var page = await ConsoleOn(@"C:\work");
        page.Tab = new Page();

        _local.Emit(Encoding.UTF8.GetBytes(printed));

        Assert.AreEqual(@"C:\work", page.CurrentPath);
        CollectionAssert.AreEqual(new[] { @"C:\work" }, page.GetContextGrant().Folders.ToArray(), "nor what the assistant may reach");
        if (page.Tab.PageParams is { } reopens)
            Assert.AreEqual(@"C:\work", reopens["path"], "nor the folder the tab reopens at");
    }

    [TestMethod]
    public async Task AFakeMark_DoesNotStopCmdBeingFollowed()
    {
        using var session = await SessionOn(@"C:\work");
        _local.WorkingDirectory = @"C:\work\src";

        _local.Emit(Encoding.UTF8.GetBytes($"{Esc}]133;B{St}anything at all"));

        Assert.AreEqual(@"C:\work\src", session.CurrentFolder);
    }

    [TestMethod]
    public async Task ReopeningOnAnotherFolder_ChangesToItInTheLocationsOwnWords()
    {
        using var page = await DistroShellOn($@"{TerminalFiles.Distro}\home\adam");

        page.Reinitialize(new() { ["path"] = $@"{TerminalFiles.Distro}\srv\it's here" });

        StringAssert.Contains(_distro.Written, @"cd -- '/srv/it'\''s here'" + "\r");
    }

    [TestMethod]
    public async Task ReopeningOnAFolderTheShellCannotReach_SendsNothing_AndSaysSo()
    {
        using var page = await DistroShellOn($@"{TerminalFiles.Distro}\home\adam");

        page.Reinitialize(new() { ["path"] = @"C:\work" });

        Assert.AreEqual(string.Empty, _distro.Written);
        Assert.AreEqual(1, page.Display.ScrollbackCount, "the page says it cannot go there");
    }

    [TestMethod]
    public async Task WhateverIsTypedAtThePrompt_IsTheShells_ReadForHistoryFromWhereTypingStarted()
    {
        using var page = await DistroShellOn($@"{TerminalFiles.Distro}\home\adam");
        DistroSays($"{Esc}]133;A{St}adam@probe:~$ {Esc}]133;B{St}why is the disk full");

        page.Enter();
        DistroSays("\r\n");

        _shell.DidNotReceiveWithAnyArgs().SubmitAiQuery(default!);
        Assert.AreEqual("\r", _distro.Written, "Enter and nothing else: the line is neither cleared nor judged");
        Assert.AreEqual("why is the disk full", page.CommandHistory[0]);
    }

    [TestMethod]
    public async Task WhatIsTypedIntoARunningProgram_ReachesNeitherTheAssistantNorHistory()
    {
        using var page = await DistroShellOn($@"{TerminalFiles.Distro}\home\adam");
        DistroSays($"{Esc}]133;A{St}$ {Esc}]133;B{St}read -p pw{Esc}]133;C{St}\r\npw: hunter2");

        page.Enter();

        _shell.DidNotReceiveWithAnyArgs().SubmitAiQuery(default!);
        Assert.AreEqual(0, page.CommandHistory.Count, "a password is no command");
    }

    [TestMethod]
    public async Task ACommandFromTheBar_EmptiesTheLineTheLocationsWayFirst()
    {
        using var page = await DistroShellOn($@"{TerminalFiles.Distro}\home\adam");
        DistroSays($"{Esc}]133;A{St}$ {Esc}]133;B{St}rm -rf ");

        page.SendCommand("ls");

        Assert.AreEqual("\x05\x15ls\r", _distro.Written, "never 'rm -rf ls'");
    }
}
