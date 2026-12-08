using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Jobs;
using Nexaflow.Features.Wsl;
using Nexaflow.Features.Wsl.ChatHandlers;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Location.Wsl;
using Nexaflow.IO.Terminal;
using Nexaflow.IO.Terminal.Shells;
using Nexaflow.Tests.Features.Console;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Wsl;

/// <summary>
/// A long command is not lost when the person works elsewhere: while its shell is out of sight the shell chrome holds a remote for it,
/// and once it ends — after long enough to matter — the person is told how it ended, its exit code as the shell gave it. A command can
/// also run in the background with no terminal (Ctrl+Enter in the AI bar), its output kept for the page and its end told.
/// </summary>
[TestClass]
[CoversNode("wslshell-long-commands")]
public sealed class LongCommandTests
{
    private const string Esc  = "\x1b";
    private const string St   = "\x1b\\";
    private const string Home = $@"{TerminalFiles.Distro}\home\adam";

    private readonly FakeTerminal _distro = new();
    private readonly IShellServices _shell = Consoles.RunningShell();
    private readonly IVirtualFileSystem _files;
    private readonly IDisposable _remote = Substitute.For<IDisposable>();

    public LongCommandTests()
    {
        _files = TerminalFiles.With(_distro);
        _shell.RegisterMediatedTask(Arg.Any<MediatedTaskRegistration>()).Returns(_remote);
        _shell.CreateUiTimer(Arg.Any<TimeSpan>(), Arg.Any<Action>(), Arg.Any<UiTimerPriority>()).Returns(Substitute.For<IUiTimer>());
    }

    private async Task<(WslShellViewModel Page, Page Tab)> StartedOn(int notifyAfterSeconds = 0)
    {
        var page = new WslShellViewModel(TerminalShellRoute.ForLocationShell(_files, Home), _shell, Substitute.For<IAIService>(),
                                         new WslConfig { NotifyAfterSeconds = notifyAfterSeconds });
        var tab  = new Page { PageKind = WslShellTabRegistration.StaticPageKind, PageParams = new() { ["path"] = Home }, IsActive = true };
        page.Tab = tab;
        await page.ShellStarted;
        DistroSays($"{Esc}]133;A{St}$ {Esc}]133;B{St}");
        return (page, tab);
    }

    private void DistroSays(string text) => _distro.Emit(Encoding.UTF8.GetBytes(text));

    /// <summary>The shell runs a command and comes back to its prompt, saying it ended with <paramref name="exitCode"/>.</summary>
    private void RunsAndEnds(WslShellViewModel page, string command, int exitCode)
    {
        page.SendCommand(command);
        DistroSays($"{Esc}]133;C{St}\r\nworking\r\n{Esc}]133;D;{exitCode}{St}{Esc}]133;A{St}$ {Esc}]133;B{St}");
    }

    [TestMethod]
    [CoversNode("ioterm-session")]
    public async Task TheSession_SaysHowTheLastCommandEnded_AndForgetsItAsTheNextBegins()
    {
        var session = new TerminalSession(TerminalShellRoute.ForLocationShell(_files, Home), action => { action(); return Task.CompletedTask; });
        await session.Start(null);
        _distro.Emit(Encoding.UTF8.GetBytes($"{Esc}]133;A{St}$ {Esc}]133;B{St}"));

        session.SendCommand("false");
        _distro.Emit(Encoding.UTF8.GetBytes($"{Esc}]133;C{St}{Esc}]133;D;1{St}{Esc}]133;A{St}$ {Esc}]133;B{St}"));
        Assert.AreEqual(1, session.LastExitCode);

        session.SendCommand("sleep 9");
        Assert.IsNull(session.LastExitCode, "a command running has not ended");
        session.Dispose();
    }

    [TestMethod]
    public async Task ACommandThatEndsOutOfSight_IsTold_WithHowItEnded()
    {
        var (page, tab) = await StartedOn();
        tab.IsActive = false;

        RunsAndEnds(page, "make", exitCode: 2);

        _shell.Received().ShowNotification(Arg.Is<string>(said => said.Contains("make") && said.Contains("2")), tab);
        page.Dispose();
    }

    [TestMethod]
    public async Task ACommandThatEndsInView_OrSoonerThanItMatters_IsNotTold()
    {
        var (inView, _) = await StartedOn();
        RunsAndEnds(inView, "make", exitCode: 0);

        var (quick, quickTab) = await StartedOn(notifyAfterSeconds: 3600);
        quickTab.IsActive = false;
        RunsAndEnds(quick, "ls", exitCode: 0);

        _shell.DidNotReceiveWithAnyArgs().ShowNotification(default!, default(Page)!);
        inView.Dispose();
        quick.Dispose();
    }

    [TestMethod]
    [CoversNode("wslshell-remote")]
    public async Task WhileACommandRunsOutOfSight_TheChromeHoldsItsRemote_UntilTheShellIsBackInView()
    {
        var (page, tab) = await StartedOn();
        page.SendCommand("npm run build");
        Assert.IsTrue(page.IsCommandRunning);
        _shell.DidNotReceiveWithAnyArgs().RegisterMediatedTask(default!);

        tab.IsActive = false;
        _shell.Received(1).RegisterMediatedTask(Arg.Is<MediatedTaskRegistration>(r => r.Model as WslShellRemote == new WslShellRemote(page)));
        Assert.AreEqual("⏳", tab.Icon, "the tab says something runs in it");
        Assert.AreEqual("npm run build", page.RunningCommand);

        tab.IsActive = true;
        _remote.Received(1).Dispose();
        Assert.AreEqual(WslShellTabRegistration.TabIcon, tab.Icon);
        page.Dispose();
    }

    [TestMethod]
    [CoversNode("wslshell-remote")]
    public async Task TheRemote_GoesOnceTheCommandEnds_OrThePageCloses()
    {
        var (page, tab) = await StartedOn();
        page.SendCommand("sleep 60");
        tab.IsActive = false;

        page.InterruptCommandCommand.Execute(null);
        Assert.AreEqual(1, _distro.Interrupts, "the remote's stop interrupts the command");
        DistroSays($"{Esc}]133;D;130{St}{Esc}]133;A{St}$ {Esc}]133;B{St}");
        _remote.Received(1).Dispose();

        page.SendCommand("sleep 60");
        page.Dispose();
        _remote.Received(2).Dispose();
    }

    [TestMethod]
    public void TheTiming_SaysWhatRunsAndForHowLong()
    {
        var now    = new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
        var timing = new ShellCommandTiming(() => now);

        Assert.IsNull(timing.Ended(0), "nothing ran");
        timing.Began("make");
        now = now.AddMinutes(3);
        Assert.AreEqual(TimeSpan.FromMinutes(3), timing.Elapsed);

        var finished = timing.Ended(2)!;
        Assert.AreEqual(("make", TimeSpan.FromMinutes(3), (int?)2, true), (finished.Command, finished.Took, finished.ExitCode, finished.Failed));
        Assert.IsNull(timing.Running);
    }

    /// <summary>A distro running programs that are not there: it prints what it is told to, and ends as it is told to.</summary>
    private sealed class FakeHost(string[] prints, int exitCode, TaskCompletionSource? held = null) : IProgramHost
    {
        public ProgramRun? Ran { get; private set; }

        public string Label => "Probe";
        public string? HostPathOf(string path) => path;
        public string PathOnLocation(string hostPath) => hostPath;

        public async ValueTask<ProgramExit> RunProgramAsync(ProgramRun run, IProgress<string>? lines, CancellationToken ct)
        {
            Ran = run;
            foreach (var line in prints) lines?.Report(line);
            if (held is not null) await held.Task.WaitAsync(ct);
            return new ProgramExit(exitCode, string.Join("\n", prints), string.Empty);
        }
    }

    [TestMethod]
    [CoversNode("wslshell-background-runs")]
    public async Task ARunInTheBackground_KeepsWhatItPrinted_AndTellsHowItEnded()
    {
        var host = new FakeHost(["compiling", "linking", "error: no main"], exitCode: 1);
        var tab  = new Page();
        var run  = new BackgroundRun(_shell, host, "make all", Home, "Probe", tab);
        var row  = Substitute.For<IJobRun>();

        await run.RunAsync(row, CancellationToken.None);

        Assert.AreEqual(("sh", "-c", "make all", Home), (host.Ran!.Program, host.Ran.Arguments[0], host.Ran.Arguments[1], host.Ran.WorkingDirectory));
        Assert.AreEqual(BackgroundRunState.Failed, run.State);
        Assert.AreEqual(1, run.ExitCode);
        Assert.AreEqual("error: no main", run.LastLine);
        Assert.AreEqual("compiling\nlinking\nerror: no main", run.ReadOutput());
        row.Received().Tell("linking");
        _shell.Received().ShowNotification(Arg.Is<string>(said => said.Contains("make all")), tab);
    }

    [TestMethod]
    [CoversNode("wslshell-background-runs")]
    public async Task ARunStoppedFromItsPage_EndsQuietly_KeepingWhatItPrinted()
    {
        var held = new TaskCompletionSource();
        var run  = new BackgroundRun(_shell, new FakeHost(["serving on :8080"], 0, held), "npm start", Home, "Probe", null);

        var running = run.RunAsync(Substitute.For<IJobRun>(), CancellationToken.None);
        Assert.IsTrue(run.IsRunning);
        run.Stop();
        await running;

        Assert.AreEqual(BackgroundRunState.Stopped, run.State);
        Assert.AreEqual("serving on :8080", run.ReadOutput());
        _shell.DidNotReceiveWithAnyArgs().ShowNotification(default!);
    }

    [TestMethod]
    [CoversNode("wslshell-background-runs")]
    public async Task CtrlEnterInTheBar_RunsTheLineInTheBackground_AndEmptiesTheBar()
    {
        _files.GetProgramHost(Home).Returns(new FakeHost([], 0));
        var (page, _) = await StartedOn();

        var result = new WslShellKeyHandler().HandleKey(ConsoleKey.Enter, KeyModifiers.Control, ">cargo build", 12, page);

        Assert.IsTrue(result.Handled);
        Assert.AreEqual(string.Empty, result.NewText);
        Assert.AreEqual("cargo build", page.BackgroundRuns.Single().Command);
        Assert.IsTrue(page.HasBackgroundRuns);
        _shell.Received().StartWorkspaceJob(page.BackgroundRuns.Single());
        Assert.AreEqual(string.Empty, _distro.Written, "the shell itself is left free");
        page.Dispose();
    }
}

/// <summary>A run in a real distro, where a fake cannot answer: what it prints is kept, and how it ended is what the distro said.</summary>
[TestClass]
[DoNotParallelize]
[TestCategory("Interactive")]
[TestCategory("Wsl")]
[CoversNode("wslshell-background-runs")]
public sealed class LiveBackgroundRunTests
{
    private sealed class NoSecrets : ISecretStore
    {
        public string? Read(string target) => null;
        public void Write(string target, string? userName, string secret) { }
        public bool Delete(string target) => false;
    }

    [TestMethod]
    public async Task ACommandRunInTheDistro_PrintsAndEndsAsTheDistroSays()
    {
        var provider = new WslLocationProvider();
        var distros  = await provider.DiscoverAsync(CancellationToken.None);
        if (distros.Count == 0) Assert.Inconclusive("WSL has no distro installed on this machine.");

        var registry = new LocationProviderRegistry();
        registry.Register(provider);
        await using var pool = new LocationSessionPool(registry, new StoredCredentialSource(new NoSecrets()));
        var set   = pool.Acquire([distros[0]]);
        var files = new LocationFileSystem(VirtualFileSystem.Instance);
        files.RegisterLocation(set.Mounts[0]);
        try
        {
            var folder = $@"{set.Mounts[0].Root}\tmp";
            var host   = files.GetProgramHost(folder) ?? throw new AssertFailedException("the distro runs no programs");
            var run    = new BackgroundRun(Consoles.RunningShell(), host, "echo first; echo \"in $(pwd)\"; exit 3", folder, "Probe", null);

            await run.RunAsync(Substitute.For<IJobRun>(), CancellationToken.None);

            Assert.AreEqual(BackgroundRunState.Failed, run.State);
            Assert.AreEqual(3, run.ExitCode);
            Assert.AreEqual("first\nin /tmp", run.ReadOutput());
        }
        finally
        {
            pool.Release(set);
        }
    }
}
