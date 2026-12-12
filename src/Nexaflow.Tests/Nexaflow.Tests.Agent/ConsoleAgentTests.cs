using System.Text;
using System.Text.Json.Nodes;

using Nexaflow.Features.Console.ViewModels;
using Nexaflow.Tests.Features.Console;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the Console, over a shell that is not there (<see cref="FakeTerminal"/>): a command it runs is what was typed
/// into that shell, and what it prints is what the test says it printed. No command is run on this computer.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("console-ai-act")]
public class ConsoleAgentTests
{
    private const string Prompt = @"C:\work>";

    private static void OnUi(Func<OpenedPage, FakeTerminal, Task> body)
    {
        var terminal = new FakeTerminal();
        AgentTest.OnUi(PageSamples.CommandPrompt(terminal), async page =>
        {
            await ((ConsoleViewModel)page.ViewModel).ShellStarted;
            terminal.Emit(Encoding.UTF8.GetBytes(Prompt));
            page.Settle();
            await body(page, terminal);
        });
    }

    private static int Typed(FakeTerminal terminal, string command) => terminal.Written.Split(command + "\r").Length - 1;

    /// <summary>The tool run, the shell answering <paramref name="printed"/> once it has been sent the command.</summary>
    private static async Task<PageAgentRun> RanAsync(OpenedPage page, FakeTerminal terminal, string command, string printed)
    {
        var running = page.CalledAsync("run_command", new JsonObject { ["command"] = command });
        await page.SettleUntilAsync(() => Typed(terminal, command) == 1, "the command never reached the shell");
        terminal.Emit(Encoding.UTF8.GetBytes($"{command}\r\n{printed}\r\n{Prompt}"));
        return await running;
    }

    [TestMethod]
    [AgentCovers("context:Console")]
    [CoversNode("console-ai-context")]
    public void TheModelIsToldWhereTheShellIsAndWhatItRuns() => OnUi(async (page, _) =>
    {
        var asked = await page.AskAsync("Where am I?", ModelPlays.Answering("In a folder."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(page.Context, "Terminal: '");
        StringAssert.Contains(page.Context, "agent-cmd-");
    });

    [TestMethod]
    [AgentCovers("tool:Console/run_command")]
    [CoversNode("console-ai-act-run-command")]
    public void RunCommand_AsksFirst_ThenAnswersWhatTheShellPrinted() => OnUi(async (page, terminal) =>
    {
        var declined = await page.CalledAsync("run_command", new JsonObject { ["command"] = "whoami" },
                                              approver: AgentTest.Declining());
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.AreEqual(0, Typed(terminal, "whoami"), "a declined command is never typed");

        var run = await RanAsync(page, terminal, "whoami", @"contoso\ada");

        run.AssertCalledOnce("run_command");
        StringAssert.Contains(run.AnswerToStep(0), @"contoso\ada");
    });

    [TestMethod]
    [AgentCovers("tool:Console/run_command")]
    [AgentCovers("context:Console")]
    [CoversNode("console-ai-act-run-command")]
    public void RunCommand_InAShellThatHasEnded_SaysItWasNotRun() => OnUi(async (page, terminal) =>
    {
        terminal.Exit(1);
        await page.SettleUntilAsync(() => page.Context.Contains("has ended"), "the model is not told the shell is gone");

        var run = await page.CalledAsync("run_command", new JsonObject { ["command"] = "whoami" });

        StringAssert.Contains(run.AnswerToStep(0), "was not run");
        Assert.AreEqual(0, Typed(terminal, "whoami"));
    });

    [TestMethod]
    [AgentCovers("action:Console/Console_HistoryEntry")]
    [CoversNode("console-history-panel")]
    public void AHistoryEntry_TypesWhatTheRunToolTypes() => OnUi(async (page, terminal) =>
    {
        await RanAsync(page, terminal, "whoami", @"contoso\ada");
        await page.SettleUntilAsync(() => ((ConsoleViewModel)page.ViewModel).CommandHistory.Contains("whoami"),
                                    "the command run for the model is not in the history");

        page.PressOnRow("Console_HistoryEntry", row => row is "whoami");

        Assert.AreEqual(2, Typed(terminal, "whoami"));
    });
}
