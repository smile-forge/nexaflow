using System.Text;
using System.Text.Json.Nodes;

using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.Tests.Features.Console;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on a WSL shell, over a distro that is not there (<see cref="FakeTerminal"/> behind <see cref="TerminalFiles"/>):
/// what it runs is what was typed into that shell. No WSL distribution is started or asked about.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("wslshell-shell")]
public class WslShellAgentTests
{
    private const string Esc = "\x1b";
    private const string Terminator = "\x1b\\";

    /// <summary>The shell back at its prompt, marked as its integration marks it.</summary>
    private static readonly string Prompt = $"{Esc}]133;D;0{Terminator}{Esc}]133;A{Terminator}$ {Esc}]133;B{Terminator}";

    private static void OnUi(Func<OpenedPage, FakeTerminal, Task> body)
    {
        var distro = new FakeTerminal();
        AgentTest.OnUi(PageSamples.DistroShell(distro), async page =>
        {
            await ((WslShellViewModel)page.ViewModel).ShellStarted;
            distro.Emit(Encoding.UTF8.GetBytes(Prompt));
            page.Settle();
            await body(page, distro);
        });
    }

    private static int Typed(FakeTerminal distro, string command) => distro.Written.Split(command + "\r").Length - 1;

    private static async Task<PageAgentRun> RanAsync(OpenedPage page, FakeTerminal distro, string command, string printed)
    {
        var running = page.CalledAsync("run_command", new JsonObject { ["command"] = command });
        await page.SettleUntilAsync(() => Typed(distro, command) == 1, "the command never reached the shell");
        distro.Emit(Encoding.UTF8.GetBytes($"{command}\r\n{Esc}]133;C{Terminator}{printed}\r\n{Prompt}"));
        return await running;
    }

    [TestMethod]
    [AgentCovers("context:WslShell")]
    [CoversNode("wslshell-shell")]
    public void TheModelIsToldWhereTheDistrosShellIs() => OnUi(async (page, _) =>
    {
        var asked = await page.AskAsync("Where am I?", ModelPlays.Answering("At home."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(page.Context, "Terminal: '");
        StringAssert.Contains(page.Context, "contoso");
    });

    [TestMethod]
    [AgentCovers("tool:WslShell/run_command")]
    [CoversNode("wslshell-shell")]
    public void RunCommand_AsksFirst_ThenAnswersWhatTheShellPrinted() => OnUi(async (page, distro) =>
    {
        var declined = await page.CalledAsync("run_command", new JsonObject { ["command"] = "uname" },
                                              approver: AgentTest.Declining());
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.AreEqual(0, Typed(distro, "uname"), "a declined command is never typed");

        var run = await RanAsync(page, distro, "uname", "Linux");

        run.AssertCalledOnce("run_command");
        StringAssert.Contains(run.AnswerToStep(0), "Linux");
    });

    [TestMethod]
    [AgentCovers("tool:WslShell/run_command")]
    [AgentCovers("context:WslShell")]
    [CoversNode("wslshell-shell")]
    public void RunCommand_InAShellThatHasEnded_SaysItWasNotRun() => OnUi(async (page, distro) =>
    {
        distro.Exit(1);
        await page.SettleUntilAsync(() => page.Context.Contains("has ended"), "the model is not told the shell is gone");

        var run = await page.CalledAsync("run_command", new JsonObject { ["command"] = "uname" });

        StringAssert.Contains(run.AnswerToStep(0), "was not run");
        Assert.AreEqual(0, Typed(distro, "uname"));
    });

    [TestMethod]
    [AgentCovers("action:Wsl/Wsl_HistoryEntry")]
    [CoversNode("wslshell-shell")]
    public void AHistoryEntry_TypesWhatTheRunToolTypes() => OnUi(async (page, distro) =>
    {
        await RanAsync(page, distro, "uname", "Linux");
        await page.SettleUntilAsync(() => ((WslShellViewModel)page.ViewModel).CommandHistory.Contains("uname"),
                                    "the command run for the model is not in the history");

        page.PressOnRow("Wsl_HistoryEntry", row => row is "uname");

        Assert.AreEqual(2, Typed(distro, "uname"));
    });
}
