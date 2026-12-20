using System.Text;
using System.Text.Json.Nodes;

using Avalonia.Controls;
using Nexaflow.Features.Wsl;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Common.Terminal;
using Nexaflow.IO.Terminal;
using Nexaflow.Tests.Features.Console;
using NSubstitute;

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

    private static WslShellViewModel ModelOf(OpenedPage page) => (WslShellViewModel)page.ViewModel;

    /// <summary>A shell over a distro that is not there, back at its prompt.</summary>
    private static async Task<(OpenedPage Page, FakeTerminal Distro)> OpenedAsync(DoubledShell? doubled = null, WslConfig? config = null, IProgramHost? programs = null,
                                                                                                 IShellEnvironment? environment = null)
    {
        var distro = new FakeTerminal { ShellEnvironment = environment };
        var page   = await OpenedPage.OpenAsync(PageSamples.DistroShell(distro, doubled, config, programs));
        await ModelOf(page).ShellStarted;
        distro.Emit(Encoding.UTF8.GetBytes(Prompt));
        page.Settle();
        return (page, distro);
    }

    private static void OpenTab(OpenedPage page, string id)
    {
        page.Named<TabItem>(id).IsSelected = true;
        page.Settle();
    }

    // ── What the panels list ──────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:WslShell/list_shell_variables")]
    [AgentCovers("action:Wsl/Wsl_EnvFilter")]
    [AgentCovers("action:Wsl/Wsl_EnvList")]
    [CoversNode("wslshell-ai-act-list-shell-variables")]
    public void ListShellVariables_ListsWhatTheFilterBoxAndTheListShow() => OnUi(async (page, _) =>
    {
        var model = ModelOf(page);
        model.EnvVars.Add(new EnvVar { Name = "PATH", Value = "/usr/bin" });
        model.EnvVars.Add(new EnvVar { Name = "GREETING", Value = "hello" });

        OpenTab(page, "Wsl_EnvironmentTab");
        page.TypeInto("Wsl_EnvFilter", "HELLO");
        Assert.AreEqual("GREETING", model.VisibleEnvVars.Single().Name, "the box narrows the list the person sees");

        var filtered = await page.AnsweredAsync("list_shell_variables", new JsonObject { ["filter"] = "HELLO" });
        StringAssert.Contains(filtered, "GREETING=hello");
        Assert.IsFalse(filtered.Contains("PATH="), "the tool narrows as the box does");

        StringAssert.Contains(await page.AnsweredAsync("list_shell_variables"), "PATH=/usr/bin");

        StringAssert.Contains((await page.CalledAsync("list_shell_variables", new JsonObject { ["environment"] = "never" })).AnswerToStep(0), "Unknown environment");

    });

    [TestMethod]
    [AgentCovers("tool:WslShell/list_command_history")]
    [AgentCovers("tool:WslShell/read_terminal_screen")]
    [AgentCovers("action:Wsl/Wsl_History")]
    [CoversNode("wslshell-ai-act-list-command-history")]
    [CoversNode("wslshell-ai-act-read-terminal-screen")]
    public void ListCommandHistory_AndReadTerminalScreen_GiveWhatThePanelAndTheTerminalShow() => OnUi(async (page, distro) =>
    {
        StringAssert.Contains(await page.AnsweredAsync("list_command_history"), "No command has been run");

        await RanAsync(page, distro, "uname", "Linux");
        await page.SettleUntilAsync(() => ModelOf(page).CommandHistory.Contains("uname"), "the command is not in the history");

        var listed = await page.AnsweredAsync("list_command_history");
        Assert.AreEqual(ModelOf(page).CommandHistory.Single(), listed.Split('\n').Last().Trim());

        var screen = await page.AnsweredAsync("read_terminal_screen");
        StringAssert.Contains(screen, "Linux");
        Assert.AreEqual(1, Typed(distro, "uname"), "reading the screen types nothing");
    });

    [TestMethod]
    [AgentCovers("tool:WslShell/run_command")]
    [AgentCovers("action:Wsl/Wsl_HistoryRunAgain")]

    [CoversNode("wslshell-shell")]
    public void RunCommand_RunsAHistoryEntryAgainAsTheMenuDoes_AndTheModelIsToldWhatRuns() => UiTurns.OnUi(async () =>
    {
        var (byHand, handDistro)   = await OpenedAsync();
        var (byAgent, agentDistro) = await OpenedAsync();
        using var h1 = byHand;
        using var a1 = byAgent;
        await RanAsync(byHand, handDistro, "uname", "Linux");
        await RanAsync(byAgent, agentDistro, "uname", "Linux");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).CommandHistory.Contains("uname"), "the history is empty");

        ModelOf(byHand).RerunCommand.Execute("uname");
        var again = byAgent.CalledAsync("run_command", new JsonObject { ["command"] = "uname" });
        await byAgent.SettleUntilAsync(() => Typed(agentDistro, "uname") == 2, "the command never reached the shell");
        agentDistro.Emit(Encoding.UTF8.GetBytes($"uname\r\n{Esc}]133;C{Terminator}Linux\r\n{Prompt}"));
        await again;

        Assert.AreEqual(Typed(handDistro, "uname"), Typed(agentDistro, "uname"));
        Assert.AreEqual(2, Typed(agentDistro, "uname"));

        ModelOf(byAgent).SendCommand("sleep 100");
        await byAgent.SettleUntilAsync(() => ModelOf(byAgent).IsCommandRunning, "the shell is not running the command");
        StringAssert.Contains(byAgent.Context, "`sleep 100` has been running for", "what the Running label tells the person");
    });

    // ── Variables, set as the editor sets them ────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:WslShell/set_shell_variable")]
    [AgentCovers("action:Wsl/Wsl_AddEnvVar")]
    [AgentCovers("action:Wsl/Wsl_EnvEditName")]
    [AgentCovers("action:Wsl/Wsl_EnvEditValue")]
    [AgentCovers("action:Wsl/Wsl_EnvEditScope")]
    [AgentCovers("action:Wsl/Wsl_EnvEditSave")]
    [CoversNode("wslshell-ai-act-set-shell-variable")]
    public void SetShellVariable_AsksFirst_ThenSetsWhatTheEditorSets() => UiTurns.OnUi(async () =>
    {
        var (byHand, handDistro)   = await OpenedAsync();
        var (byAgent, agentDistro) = await OpenedAsync();
        using var h1 = byHand;
        using var a1 = byAgent;

        OpenTab(byHand, "Wsl_EnvironmentTab");
        byHand.Press("Wsl_AddEnvVar");
        byHand.TypeInto("Wsl_EnvEditName", "GREETING");
        byHand.TypeInto("Wsl_EnvEditValue", "hello");
        byHand.Pick("Wsl_EnvEditScope", byHand.Named<ComboBox>("Wsl_EnvEditScope").Items.Cast<WslVariableScope>().Single(choice => choice.Scope == EnvScope.Live));
        byHand.Press("Wsl_EnvEditSave");
        await byHand.SettleUntilAsync(() => handDistro.Written.Contains("GREETING"), "the editor's save never reached the shell");

        var answer = await byAgent.AskedFirstAsync("set_shell_variable", new JsonObject { ["name"] = "GREETING", ["value"] = "hello", ["scope"] = "live" },
                                                   () => !agentDistro.Written.Contains("GREETING"));
        await byAgent.SettleUntilAsync(() => agentDistro.Written.Contains("GREETING"), "the tool's variable never reached the shell");

        StringAssert.Contains(answer, "Set GREETING");
        Assert.AreEqual(handDistro.Written, agentDistro.Written, "what the shell is sent");
        Assert.AreEqual(ModelOf(byHand).EnvEditVisible, ModelOf(byAgent).EnvEditVisible);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:WslShell/set_shell_variable")]
    [CoversNode("wslshell-ai-act-set-shell-variable")]
    public void SetShellVariable_RefusesAScopeItDoesNotKnow_AShellThatIsBusy_AndAStartupFileThatIsNotThere() => OnUi(async (page, distro) =>
    {
        StringAssert.Contains((await page.CalledAsync("set_shell_variable", new JsonObject { ["name"] = "A", ["value"] = "1", ["scope"] = "galaxy" })).AnswerToStep(0), "Unknown scope");
        StringAssert.Contains((await page.CalledAsync("set_shell_variable", new JsonObject { ["name"] = "A", ["value"] = "1", ["scope"] = "startup" })).AnswerToStep(0), "names no startup file");

        ModelOf(page).SendCommand("sleep 100");
        await page.SettleUntilAsync(() => ModelOf(page).IsBusy, "the shell is not busy with the command");
        var written = distro.Written;
        StringAssert.Contains((await page.CalledAsync("set_shell_variable", new JsonObject { ["name"] = "A", ["value"] = "1" })).AnswerToStep(0), "A command is running");
        Assert.AreEqual(written, distro.Written, "nothing is typed into a program that is running");
    });

    [TestMethod]
    [AgentCovers("tool:WslShell/interrupt_command")]
    [AgentCovers("action:Wsl/Wsl_RemoteStop")]
    [CoversNode("wslshell-ai-act-interrupt-command")]
    public void InterruptCommand_AsksFirst_ThenInterruptsAsTheRemotesStopDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, handDistro)   = await OpenedAsync();
        var (byAgent, agentDistro) = await OpenedAsync();
        using var h1 = byHand;
        using var a1 = byAgent;
        foreach (var page in new[] { byHand, byAgent })
        {
            ModelOf(page).SendCommand("sleep 100");
            await page.SettleUntilAsync(() => ModelOf(page).IsBusy, "the shell is not busy with the command");
        }

        ModelOf(byHand).InterruptCommandCommand.Execute(null);
        var answer = await byAgent.AskedFirstAsync("interrupt_command", null, () => agentDistro.Interrupts == 0);

        StringAssert.Contains(answer, "Ctrl+C");
        Assert.AreEqual(handDistro.Interrupts, agentDistro.Interrupts);
        Assert.AreEqual(1, agentDistro.Interrupts);

        await byAgent.CalledAsync("interrupt_command");
        await byAgent.SettleUntilAsync(() => !ModelOf(byAgent).IsBusy, "the interrupt did not clear the busy mark");
        agentDistro.Emit(Encoding.UTF8.GetBytes($"^C\r\n{Prompt}"));
        await byAgent.SettleUntilAsync(() => !ModelOf(byAgent).IsCommandRunning, "the prompt did not come back");
        var again = await byAgent.CalledAsync("interrupt_command");
        StringAssert.Contains(again.AnswerToStep(0), "Nothing is running");
    });

    // ── Commands run in the background ────────────────────────────────────────

    private static IProgramHost Programs(Func<CancellationToken, ValueTask<ProgramExit>>? run = null)
    {
        var host = Substitute.For<IProgramHost>();
        host.RunProgramAsync(Arg.Any<ProgramRun>(), Arg.Any<IProgress<string>?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                call.ArgAt<IProgress<string>?>(1)?.Report("built");
                return run is null ? ValueTask.FromResult(new ProgramExit(0, "built", "")) : run(call.ArgAt<CancellationToken>(2));
            });
        return host;
    }

    [TestMethod]
    [AgentCovers("tool:WslShell/run_in_background")]
    [AgentCovers("tool:WslShell/list_background_runs")]
    [AgentCovers("tool:WslShell/read_background_run")]
    [AgentCovers("action:Wsl/Wsl_HistoryRunInBackground")]


    [CoversNode("wslshell-ai-act-run-in-background")]
    [CoversNode("wslshell-ai-act-list-background-runs")]
    [CoversNode("wslshell-ai-act-read-background-run")]
    public void RunInBackground_AsksFirst_ThenStartsWhatTheHistoryMenuStarts_AndTheRunsAreListedAndRead() => UiTurns.OnUi(async () =>
    {
        var (byHand, _)  = await OpenedAsync(programs: Programs());
        var (byAgent, _) = await OpenedAsync(programs: Programs());
        using var _1 = byHand;
        using var _2 = byAgent;

        ModelOf(byHand).RerunInBackgroundCommand.Execute("make");
        var answer = await byAgent.AskedFirstAsync("run_in_background", new JsonObject { ["command"] = "make" }, () => ModelOf(byAgent).BackgroundRuns.Count == 0);

        StringAssert.Contains(answer, "Started `make`");
        Assert.AreEqual(ModelOf(byHand).BackgroundRuns.Single().Command, ModelOf(byAgent).BackgroundRuns.Single().Command);
        Assert.AreEqual(byHand.Context.Replace(ModelOf(byHand).DistroName, ""), byAgent.Context.Replace(ModelOf(byAgent).DistroName, ""));
        StringAssert.Contains(byAgent.Context, "1 command(s) were run in the background");

        var run = ModelOf(byAgent).BackgroundRuns.Single();
        await run.RunAsync(Substitute.For<Nexaflow.Features.Common.Jobs.IJobRun>(), CancellationToken.None);
        byAgent.Settle();

        var listed = await byAgent.AnsweredAsync("list_background_runs", null);
        StringAssert.Contains(listed, "1. [succeeded] `make`");
        StringAssert.Contains(listed, "built");
        var read = await byAgent.AnsweredAsync("read_background_run", new JsonObject { ["run"] = 1 });
        StringAssert.Contains(read, "built");
        Assert.IsNull(ModelOf(byAgent).ShownRun, "reading is not showing");
        StringAssert.Contains((await byAgent.CalledAsync("read_background_run", new JsonObject { ["run"] = 5 })).AnswerToStep(0), "There is no run 5");
    });

    [TestMethod]
    [AgentCovers("tool:WslShell/show_background_run")]
    [AgentCovers("tool:WslShell/stop_background_run")]
    [AgentCovers("tool:WslShell/clear_finished_runs")]
    [AgentCovers("action:Wsl/Wsl_Run")]
    [AgentCovers("action:Wsl/Wsl_RunClose")]
    [AgentCovers("action:Wsl/Wsl_RunStop")]
    [AgentCovers("action:Wsl/Wsl_ClearRuns")]
    [CoversNode("wslshell-ai-act-show-background-run")]
    [CoversNode("wslshell-ai-act-stop-background-run")]
    [CoversNode("wslshell-ai-act-clear-finished-runs")]
    public void ShowStopAndClearRuns_LeaveThePageAsTheRunsPanelDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, _)  = await OpenedAsync(programs: Programs(stop => new ValueTask<ProgramExit>(Task.Delay(Timeout.Infinite, stop).ContinueWith<ProgramExit>(_ => throw new OperationCanceledException()))));
        var (byAgent, _) = await OpenedAsync(programs: Programs(stop => new ValueTask<ProgramExit>(Task.Delay(Timeout.Infinite, stop).ContinueWith<ProgramExit>(_ => throw new OperationCanceledException()))));
        using var _1 = byHand;
        using var _2 = byAgent;
        foreach (var page in new[] { byHand, byAgent })
        {
            Assert.IsTrue(ModelOf(page).RunInBackground("serve"));
            page.Settle();
        }
        var handRun  = ModelOf(byHand).BackgroundRuns.Single();
        var agentRun = ModelOf(byAgent).BackgroundRuns.Single();
        var handJob  = handRun.RunAsync(Substitute.For<Nexaflow.Features.Common.Jobs.IJobRun>(), CancellationToken.None);
        var agentJob = agentRun.RunAsync(Substitute.For<Nexaflow.Features.Common.Jobs.IJobRun>(), CancellationToken.None);

        byHand.PressOnRow("Wsl_Run", row => row == handRun);
        await byAgent.CalledAsync("show_background_run", new JsonObject { ["run"] = 1 });
        Assert.AreEqual(ModelOf(byHand).RunOutputVisible, ModelOf(byAgent).RunOutputVisible);
        Assert.IsTrue(ModelOf(byAgent).RunOutputVisible);
        Assert.AreEqual(ModelOf(byHand).ShownRunTitle, ModelOf(byAgent).ShownRunTitle);

        byHand.Press("Wsl_RunStop");
        var asked = await byAgent.AskedFirstAsync("stop_background_run", new JsonObject { ["run"] = 1 }, () => agentRun.IsRunning);
        StringAssert.Contains(asked, "Stopped `serve`");
        await Task.WhenAll(handJob, agentJob);
        byHand.Settle();
        byAgent.Settle();
        Assert.AreEqual(handRun.State, agentRun.State);
        StringAssert.Contains((await byAgent.CalledAsync("stop_background_run", new JsonObject { ["run"] = 1 })).AnswerToStep(0), "is not running");

        byHand.Press("Wsl_RunClose");
        await byAgent.CalledAsync("show_background_run");
        Assert.AreEqual(ModelOf(byHand).RunOutputVisible, ModelOf(byAgent).RunOutputVisible);
        Assert.IsFalse(ModelOf(byAgent).RunOutputVisible);

        byHand.Press("Wsl_ClearRuns");
        await byAgent.CalledAsync("clear_finished_runs");
        Assert.AreEqual(ModelOf(byHand).BackgroundRuns.Count, ModelOf(byAgent).BackgroundRuns.Count);
        Assert.AreEqual(0, ModelOf(byAgent).BackgroundRuns.Count);
    });

    // ── Folders kept in sync ──────────────────────────────────────────────────

    private static string Rules(WslConfig config) => string.Join("|", config.SyncRules.Select(rule =>
        $"{rule.WindowsFolder};{rule.DistroFolder};{rule.Direction};{rule.Include};{rule.Exclude};{rule.MirrorDeletes};{rule.Paused}"));

    [TestMethod]
    [AgentCovers("tool:WslShell/save_folder_sync")]
    [AgentCovers("tool:WslShell/list_folder_syncs")]
    [AgentCovers("action:Wsl/Wsl_AddSync")]
    [AgentCovers("action:Wsl/Wsl_SyncEdit")]
    [AgentCovers("action:Wsl/Wsl_SyncSave")]
    [AgentCovers("action:Wsl/Wsl_SyncWindowsFolder")]
    [AgentCovers("action:Wsl/Wsl_SyncLinuxFolder")]
    [AgentCovers("action:Wsl/Wsl_SyncDirection")]
    [AgentCovers("action:Wsl/Wsl_SyncInclude")]
    [AgentCovers("action:Wsl/Wsl_SyncExclude")]
    [AgentCovers("action:Wsl/Wsl_SyncMirrorDeletes")]


    [CoversNode("wslshell-ai-act-save-folder-sync")]
    [CoversNode("wslshell-ai-act-list-folder-syncs")]
    public void SaveFolderSync_AsksFirst_ThenAddsAndChangesAsTheSyncEditorDoes() => UiTurns.OnUi(async () =>
    {
        var handConfig  = new WslConfig();
        var agentConfig = new WslConfig();
        var (byHand, _)  = await OpenedAsync(config: handConfig);
        var (byAgent, _) = await OpenedAsync(config: agentConfig);
        using var _1 = byHand;
        using var _2 = byAgent;
        var folder = TestTemp.CreateSubdirectory("agent-sync-").FullName;

        OpenTab(byHand, "Wsl_SyncTab");
        byHand.Press("Wsl_AddSync");
        byHand.TypeInto("Wsl_SyncWindowsFolder", folder);
        byHand.TypeInto("Wsl_SyncLinuxFolder", "/home/contoso/proj");
        byHand.Pick("Wsl_SyncDirection", byHand.Named<ComboBox>("Wsl_SyncDirection").Items.Cast<WslSyncDirection>().Single(choice => choice.Direction == SyncDirection.ToWindows));
        byHand.TypeInto("Wsl_SyncInclude", "*.cs");
        byHand.TypeInto("Wsl_SyncExclude", "bin;obj");
        byHand.Toggle("Wsl_SyncMirrorDeletes");
        byHand.Press("Wsl_SyncSave");

        var answer = await byAgent.AskedFirstAsync("save_folder_sync",
            new JsonObject { ["windows_folder"] = folder, ["linux_folder"] = "/home/contoso/proj", ["direction"] = "to_windows", ["include"] = "*.cs", ["exclude"] = "bin;obj", ["mirror_deletes"] = true },
            () => agentConfig.SyncRules.Count == 0);
        StringAssert.Contains(answer, "Added the sync");
        Assert.AreEqual(Rules(handConfig), Rules(agentConfig));
        Assert.AreEqual(1, agentConfig.SyncRules.Count);
        Assert.IsFalse(ModelOf(byAgent).SyncEditVisible, "the editor is not left up");

        var listed = await byAgent.AnsweredAsync("list_folder_syncs");
        StringAssert.Contains(listed, folder);
        StringAssert.Contains(listed, "include *.cs");
        StringAssert.Contains(listed, "mirrors deletes");
        Assert.AreEqual(ModelOf(byHand).SyncSummary, ModelOf(byAgent).SyncSummary);

        // One changed: what is not given stays.
        byHand.PressOnRow("Wsl_SyncEdit", row => row is FolderSync);
        byHand.TypeInto("Wsl_SyncExclude", "obj");
        byHand.Press("Wsl_SyncSave");
        var changed = await byAgent.CalledAsync("save_folder_sync", new JsonObject { ["sync"] = 1, ["exclude"] = "obj" });
        StringAssert.Contains(changed.AnswerToStep(0), "Saved the sync");
        Assert.AreEqual(Rules(handConfig), Rules(agentConfig));

        // A folder that is not one of this PC's is refused and leaves no editor behind.
        var refused = await byAgent.CalledAsync("save_folder_sync", new JsonObject { ["windows_folder"] = "projects", ["linux_folder"] = "/home/contoso/x" });
        StringAssert.Contains(refused.AnswerToStep(0), "was not saved");
        Assert.IsFalse(ModelOf(byAgent).SyncEditVisible);
        Assert.AreEqual(1, agentConfig.SyncRules.Count);
        StringAssert.Contains((await byAgent.CalledAsync("save_folder_sync", new JsonObject { ["linux_folder"] = "/home/contoso/x" })).AnswerToStep(0), "Give the 'windows_folder'");
    });

    [TestMethod]
    [AgentCovers("tool:WslShell/set_folder_sync_paused")]
    [AgentCovers("tool:WslShell/remove_folder_sync")]
    [AgentCovers("action:Wsl/Wsl_SyncPause")]
    [AgentCovers("action:Wsl/Wsl_SyncResume")]
    [AgentCovers("action:Wsl/Wsl_SyncRemove")]

    [CoversNode("wslshell-ai-act-set-folder-sync-paused")]
    [CoversNode("wslshell-ai-act-remove-folder-sync")]
    public void PauseResumeAndRemoveASync_AsksFirst_ThenDoesAsTheSyncsButtonsDo() => UiTurns.OnUi(async () =>
    {
        WslConfig Configured()
        {
            var config = new WslConfig();
            config.SyncRules.Add(new FolderSyncRule { WindowsFolder = TestTemp.CreateSubdirectory("agent-sync-").FullName, DistroFolder = PageSamples.DistroHome + @"\proj", Paused = true });
            return config;
        }
        var handConfig  = Configured();
        var agentConfig = Configured();
        agentConfig.SyncRules[0].WindowsFolder = handConfig.SyncRules[0].WindowsFolder;
        var (byHand, _)  = await OpenedAsync(config: handConfig);
        var (byAgent, _) = await OpenedAsync(config: agentConfig);
        using var _1 = byHand;
        using var _2 = byAgent;

        OpenTab(byHand, "Wsl_SyncTab");
        byHand.PressOnRow("Wsl_SyncResume", row => row is FolderSync);
        var resumed = await byAgent.AskedFirstAsync("set_folder_sync_paused", new JsonObject { ["sync"] = 1, ["paused"] = false }, () => agentConfig.SyncRules[0].Paused);
        StringAssert.Contains(resumed, "Resumed the sync");
        Assert.AreEqual(Rules(handConfig), Rules(agentConfig));

        byHand.PressOnRow("Wsl_SyncPause", row => row is FolderSync);
        await byAgent.CalledAsync("set_folder_sync_paused", new JsonObject { ["sync"] = 1, ["paused"] = true });
        Assert.AreEqual(Rules(handConfig), Rules(agentConfig));
        Assert.IsTrue(agentConfig.SyncRules[0].Paused);

        byHand.PressOnRow("Wsl_SyncRemove", row => row is FolderSync);
        var removed = await byAgent.AskedFirstAsync("remove_folder_sync", new JsonObject { ["sync"] = 1 }, () => agentConfig.SyncRules.Count == 1);
        StringAssert.Contains(removed, "Forgot the sync");
        Assert.AreEqual(Rules(handConfig), Rules(agentConfig));
        Assert.AreEqual(0, agentConfig.SyncRules.Count);
        StringAssert.Contains((await byAgent.CalledAsync("remove_folder_sync", new JsonObject { ["sync"] = 1 })).AnswerToStep(0), "No folder is kept in sync");
    });

    [TestMethod]
    [AgentCovers("tool:WslShell/list_shell_variables")]


    [CoversNode("wslshell-ai-act-list-shell-variables")]
    public void ListShellVariables_ReadsTheStartupEnvironmentWithoutMovingThePanel() => UiTurns.OnUi(async () =>
    {
        var environment = Substitute.For<IShellEnvironment>();
        environment.Views.Returns([ShellEnvironmentView.Live, ShellEnvironmentView.Startup]);
        environment.ReadAsync(ShellEnvironmentView.Live, Arg.Any<CancellationToken>())
                   .Returns(ValueTask.FromResult<IReadOnlyDictionary<string, string>?>(new Dictionary<string, string> { ["PATH"] = "/usr/bin" }));
        environment.ReadAsync(ShellEnvironmentView.Startup, Arg.Any<CancellationToken>())
                   .Returns(ValueTask.FromResult<IReadOnlyDictionary<string, string>?>(new Dictionary<string, string> { ["STARTUP_ONLY"] = "1" }));
        environment.FindStartupFileAsync(Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<string?>(null));
        var (page, _) = await OpenedAsync(environment: environment);
        using var opened = page;
        await page.SettleUntilAsync(() => ModelOf(page).VisibleEnvVars.Any(v => v.Name == "PATH"), "the live variables are not listed");

        var live = await page.AnsweredAsync("list_shell_variables");
        StringAssert.Contains(live, "PATH=/usr/bin");
        var startup = await page.AnsweredAsync("list_shell_variables", new JsonObject { ["environment"] = "startup" });
        StringAssert.Contains(startup, "STARTUP_ONLY=1");
        Assert.IsFalse(startup.Contains("PATH="));
        Assert.IsTrue(ModelOf(page).ListsLiveEnvironment, "reading the startup variables does not switch the panel");

        // The panel's own switch lists the same ones.
        OpenTab(page, "Wsl_EnvironmentTab");
        page.Choose("Wsl_EnvStartup");
        await page.SettleUntilAsync(() => ModelOf(page).VisibleEnvVars.Any(v => v.Name == "STARTUP_ONLY"), "the panel does not list the startup variables");
        Assert.AreEqual("STARTUP_ONLY", ModelOf(page).VisibleEnvVars.Single().Name);
    });
}
