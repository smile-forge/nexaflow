using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.IO.Terminal;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Console;

/// <summary>
/// A command run for the assistant, over a shell that is not there: one that comes back to its prompt is finished with all it printed;
/// one whose output goes quiet without a prompt is judged; one still finishing is handed off and watched until its prompt is back; and
/// the person typing ends a watch.
/// </summary>
[TestClass]
[CoversNode("ioterm-command-runs")]
public sealed class TerminalCommandRunnerTests
{
    private readonly FakeTerminal _shell = new();

    private static Task RunsAtOnce(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    private async Task<TerminalSession> AtAPrompt()
    {
        var session = new TerminalSession(_shell.AsCmd(@"C:\work"), RunsAtOnce);
        await session.Start(null);
        Says("C:\\work>");
        return session;
    }

    private void Says(string text) => _shell.Emit(Encoding.UTF8.GetBytes(text));

    private static TerminalCommandRunner Runner(TerminalSession session, TerminalRunState judged = TerminalRunState.StillRunning)
        => new(session, (_, _, _) => Task.FromResult(judged), () => TimeSpan.FromSeconds(1), () => TimeSpan.FromSeconds(2));

    /// <summary>Waits until the shell has been sent <paramref name="command"/>, so what it then prints answers it.</summary>
    private async Task Sent(string command)
    {
        for (int tries = 0; tries < 200 && !_shell.Written.Contains(command, StringComparison.Ordinal); tries++) await Task.Delay(10);
    }

    [TestMethod]
    public async Task ACommandBackAtItsPrompt_IsFinished_WithAllItPrinted()
    {
        using var session = await AtAPrompt();
        var runner = Runner(session);

        var running = runner.RunAsync("dir", CancellationToken.None);
        await Sent("dir\r");
        Says("dir\r\nfile.txt\r\nC:\\work>");
        var outcome = await running;

        Assert.AreEqual(TerminalRunState.Finished, outcome.State);
        StringAssert.Contains(outcome.Output, "file.txt");
        Assert.IsFalse(outcome.Output.EndsWith("C:\\work>", StringComparison.Ordinal), "the fresh prompt is not the command's output");
    }

    [TestMethod]
    public async Task OutputThatGoesQuietWithoutAPrompt_IsJudged()
    {
        using var session = await AtAPrompt();
        var runner = Runner(session, TerminalRunState.LongRunning);

        var running = runner.RunAsync("serve", CancellationToken.None);
        await Sent("serve\r");
        Says("serve\r\nlistening on 8080\r\n");
        var outcome = await running;

        Assert.AreEqual(TerminalRunState.LongRunning, outcome.State);
        StringAssert.Contains(outcome.Output, "listening on 8080");
        Assert.IsFalse(outcome.IsHandedOff, "a server is reported, not watched");
    }

    [TestMethod]
    public async Task ACommandStillFinishing_IsHandedOff_AndWatchedUntilItsPromptIsBack()
    {
        using var session = await AtAPrompt();
        var runner = Runner(session);

        var outcome = await runner.RunAsync("timeout 30", CancellationToken.None);
        Assert.IsTrue(outcome.IsHandedOff, $"a command that goes quiet without its prompt is left to run, not {outcome.State}");
        Assert.AreEqual("timeout 30", runner.Watching);

        var watching = runner.WatchToEndAsync(outcome, CancellationToken.None);
        Says("\r\nwaited\r\nC:\\work>");
        var ended = await watching.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.AreEqual(TerminalRunState.Finished, ended.State);
        StringAssert.Contains(ended.Output, "waited");
        Assert.IsNull(runner.Watching, "nothing is watched once it ended");
    }

    [TestMethod]
    public async Task ThePersonTyping_EndsTheWatch()
    {
        using var session = await AtAPrompt();
        var runner = Runner(session);
        var outcome = await runner.RunAsync("timeout 30", CancellationToken.None);
        var watching = runner.WatchToEndAsync(outcome, CancellationToken.None);

        runner.StopWatch();

        await Assert.ThrowsExactlyAsync<TaskCanceledException>(() => watching.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.IsNull(runner.Watching);
    }
}
