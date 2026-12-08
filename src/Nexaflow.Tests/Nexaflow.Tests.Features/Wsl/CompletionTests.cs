using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.Features.Wsl.ViewModels;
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
/// What could come next is suggested as the person types at a distro's prompt: once typing pauses, a list offers lines run before, the
/// folders of this PC open in other tabs, and what the distro's own completion says. Up and Down choose, Tab takes — the rest of the word
/// and a space, or the whole line from history — and Esc or Enter puts the list away; with no list, every key is the shell's.
/// </summary>
[TestClass]
[CoversNode("wslshell-completion")]
public sealed class CompletionTests
{
    private const string Esc  = "\x1b";
    private const string St   = "\x1b\\";
    private const string Home = $@"{TerminalFiles.Distro}\home\adam";

    private readonly FakeTerminal _distro = new();
    private readonly IShellServices _shell = Consoles.RunningShell();
    private readonly IVirtualFileSystem _files;
    private readonly List<Action> _pauses = [];

    /// <summary>A distro whose completion answers what a test says, kind and suggestion a line each, as the script prints them.</summary>
    private sealed class FakeCompletion(params string[] printed) : IProgramHost
    {
        public List<ProgramRun> Asked { get; } = [];
        public string Label => "Probe";
        public string? HostPathOf(string path) => path;
        public string PathOnLocation(string hostPath) => hostPath;

        public ValueTask<ProgramExit> RunProgramAsync(ProgramRun run, IProgress<string>? lines, CancellationToken ct)
        {
            if (run.Program == "wslpath") return ValueTask.FromResult(new ProgramExit(0, "/mnt/c/\n", string.Empty));
            Asked.Add(run);
            return ValueTask.FromResult(new ProgramExit(0, string.Join("\n", printed), string.Empty));
        }
    }

    public CompletionTests()
    {
        _files = TerminalFiles.With(_distro);
        _shell.CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Any<Action>(), Arg.Any<UiTimerPriority>())
              .Returns(call => { _pauses.Add(call.Arg<Action>()); return Substitute.For<IUiTimer>(); });
    }

    private async Task<WslShellViewModel> AtAPrompt(FakeCompletion completion)
    {
        _files.GetProgramHost(Arg.Any<string>()).Returns(completion);
        var page = DistroShells.Open(TerminalShellRoute.ForLocationShell(_files, Home), _shell);
        await page.ShellStarted;
        DistroSays($"{Esc}]133;A{St}adam@probe:~$ {Esc}]133;B{St}");
        return page;
    }

    private void DistroSays(string text) => _distro.Emit(Encoding.UTF8.GetBytes(text));

    /// <summary>The person types <paramref name="text"/>, the shell echoes it, and typing pauses.</summary>
    private void Types(string text)
    {
        DistroSays(text);
        _pauses.Last()();
    }

    [TestMethod]
    [CoversNode("ioterm-session")]
    public async Task TheSession_ReadsWhatIsTypedAtThePrompt_TrailingSpaceAndAll()
    {
        using var session = new TerminalSession(TerminalShellRoute.ForLocationShell(_files, Home), action => { action(); return Task.CompletedTask; });
        await session.Start(null);
        Assert.IsNull(session.TypedLine, "no prompt yet");

        _distro.Emit(Encoding.UTF8.GetBytes($"{Esc}]133;A{St}adam@probe:~$ {Esc}]133;B{St}git "));

        Assert.AreEqual(new TerminalTypedLine("git ", 4), session.TypedLine);
    }

    [TestMethod]
    public async Task OnceTypingPauses_TheListOffersHistory_ThenTheDistrosOwnCompletion()
    {
        var completion = new FakeCompletion("a\tcheckout", "a\tcherry-pick");
        using var page = await AtAPrompt(completion);
        page.CommandHistory.Add("git checkout main");

        Types("git che");

        Assert.IsTrue(page.CompletionVisible);
        CollectionAssert.AreEqual(new[] { "git checkout main", "checkout", "cherry-pick" }, page.Completions.Select(c => c.Text).ToArray());
        Assert.AreEqual(("bash", "git che"), (completion.Asked.Single().Program, completion.Asked.Single().Arguments[^1]),
                        "the distro is asked, up to the cursor, in the shell's folder");
        Assert.AreEqual(Home, completion.Asked.Single().WorkingDirectory);
    }

    [TestMethod]
    public async Task UpAndDownChoose_AndTabTakesTheRestOfTheWord_WithASpace()
    {
        using var page = await AtAPrompt(new FakeCompletion("a\tcheckout", "a\tcherry-pick"));
        Types("git che");
        var before = _distro.Written;

        page.Press("\x1b[B");
        Assert.AreEqual("cherry-pick", page.SelectedCompletion!.Text);
        page.Press("\x1b[A");
        page.Press("\t");

        Assert.AreEqual("ckout ", _distro.Written[before.Length..], "only what completes the word reaches the shell");
        Assert.IsFalse(page.CompletionVisible);
    }

    [TestMethod]
    public async Task AFolderTaken_EndsInItsSlash_SoTheNextNameFollows()
    {
        using var page = await AtAPrompt(new FakeCompletion("d\t/usr/"));
        Types("ls /us");
        var before = _distro.Written;

        page.Press("\t");

        Assert.AreEqual("r/", _distro.Written[before.Length..]);
    }

    [TestMethod]
    public async Task ALineFromHistory_ReplacesTheLine()
    {
        using var page = await AtAPrompt(new FakeCompletion());
        page.CommandHistory.Add("docker compose up -d");
        Types("docker c");
        var before = _distro.Written;

        page.Press("\t");

        Assert.AreEqual("\u0005\u0015docker compose up -d", _distro.Written[before.Length..]);
    }

    [TestMethod]
    public async Task AFolderOpenInAnotherTab_IsOfferedByThePathTheDistroReachesItAt()
    {
        _shell.GetOpenTabs().Returns([new Page { PageKind = "FileSystem", PageParams = new() { ["path"] = @"C:\work\my site" } }]);
        var completion = new FakeCompletion("w\t/mnt/c/work/my site/", "w\t/mnt/d/elsewhere/");
        using var page = await AtAPrompt(completion);

        Types("cd /mnt/c");

        CollectionAssert.Contains(completion.Asked.Single().Arguments.ToArray(), @"C:\work\my site", "the distro is asked where it reaches it");
        CollectionAssert.AreEqual(new[] { "'/mnt/c/work/my site/'" },
                                  page.Completions.Where(c => c.Kind == CompletionKind.WindowsFolder).Select(c => c.Text).ToArray(),
                                  "only one that continues the word, quoted as the shell reads it");
    }

    [TestMethod]
    public async Task EscAndEnter_PutTheListAway_AndWithNoListEveryKeyIsTheShells()
    {
        using var page = await AtAPrompt(new FakeCompletion("a\tcheckout"));
        Types("git che");

        page.Press("\x1b");
        Assert.IsFalse(page.CompletionVisible);
        var before = _distro.Written;
        page.Press("\t");
        Assert.AreEqual("\t", _distro.Written[before.Length..], "with no list, Tab is bash's own");

        Types("c");
        Assert.IsTrue(page.CompletionVisible);
        page.Enter();
        Assert.IsFalse(page.CompletionVisible);
    }

    [TestMethod]
    public async Task WithSuggestionsTurnedOff_NothingIsAsked()
    {
        var completion = new FakeCompletion("a\tcheckout");
        _files.GetProgramHost(Arg.Any<string>()).Returns(completion);
        using var page = DistroShells.Open(TerminalShellRoute.ForLocationShell(_files, Home), _shell, config: new WslConfig { SuggestAsYouType = false });
        await page.ShellStarted;
        DistroSays($"{Esc}]133;A{St}$ {Esc}]133;B{St}git che");

        Assert.AreEqual(0, _pauses.Count);
        Assert.AreEqual(0, completion.Asked.Count);
    }
}

/// <summary>The distro's own completion, asked of a real distro, where a fake cannot answer — and how long it takes to answer.</summary>
[TestClass]
[DoNotParallelize]
[TestCategory("Interactive")]
[TestCategory("Wsl")]
[CoversNode("wslshell-completion")]
public sealed class LiveCompletionTests
{
    private sealed class NoSecrets : ISecretStore
    {
        public string? Read(string target) => null;
        public void Write(string target, string? userName, string secret) { }
        public bool Delete(string target) => false;
    }

    [TestMethod]
    public async Task TheDistro_CompletesPrograms_Paths_AndTheArgumentsItsCompletionKnows()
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
            var folder      = $@"{set.Mounts[0].Root}\tmp";
            var host        = files.GetProgramHost(folder) ?? throw new AssertFailedException("the distro runs no programs");
            var completions = new ShellCompletions();

            async Task<IReadOnlyList<string>> Offered(string typed)
                => (await completions.ForAsync(new TerminalTypedLine(typed, typed.Length), host, folder, [], [], CancellationToken.None))!
                       .Select(c => c.Text).ToList();

            CollectionAssert.Contains((System.Collections.ICollection)await Offered("ech"), "echo", "a builtin");
            CollectionAssert.Contains((System.Collections.ICollection)await Offered("ls /us"), "/usr/", "a folder, by its path");

            var windows = TestTemp.CreateSubdirectory("nexa-wsl-open-").FullName;
            var reached = (await completions.ForAsync(new TerminalTypedLine("cd ", 3), host, folder, [], [windows], CancellationToken.None))!
                          .Single(c => c.Kind == CompletionKind.WindowsFolder).Text;
            StringAssert.StartsWith(reached.Trim('\''), "/mnt/", "a folder of this PC, where the distro mounts its drives");
            StringAssert.EndsWith(reached.Trim('\''), System.IO.Path.GetFileName(windows) + "/");

            var clock = Stopwatch.StartNew();
            var options = await Offered("ls --col");
            clock.Stop();
            CollectionAssert.Contains((System.Collections.ICollection)options, "--color", "an option ls's completion knows");
            System.Console.WriteLine($"the distro answered in {clock.ElapsedMilliseconds} ms");
            Assert.IsTrue(clock.Elapsed < TimeSpan.FromSeconds(3), $"suggestions must come while typing pauses; took {clock.ElapsedMilliseconds} ms");
        }
        finally
        {
            pool.Release(set);
        }
    }
}
