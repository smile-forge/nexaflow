using System.Text;
using System.Text.Json.Nodes;

using Avalonia.Controls;
using Nexaflow.Features.Console;
using Nexaflow.Features.Console.ViewModels;
using Nexaflow.IO.Common.Terminal;
using Nexaflow.IO.Terminal;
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

    private static ConsoleViewModel ModelOf(OpenedPage page) => (ConsoleViewModel)page.ViewModel;

    /// <summary>A console over a shell that is not there, back at its prompt, in <paramref name="folder"/>.</summary>
    private static async Task<(OpenedPage Page, FakeTerminal Terminal)> OpenedAsync(string folder, ConsoleConfig? config = null)
    {
        var terminal = new FakeTerminal();
        var page     = await OpenedPage.OpenAsync(PageSamples.CommandPrompt(terminal, folder, config));
        await ModelOf(page).ShellStarted;
        terminal.Emit(Encoding.UTF8.GetBytes(Prompt));
        page.Settle();
        return (page, terminal);
    }

    /// <summary>The side panel on its Environment tab, as a person opens it to reach the variables.</summary>
    private static void OpenEnvironmentTab(OpenedPage page)
    {
        page.Named<TabItem>("Console_EnvironmentTab").IsSelected = true;
        page.Settle();
    }

    private static string Folder() => TestTemp.CreateSubdirectory("agent-cmd-").FullName;

    // ── What the panels list ──────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Console/list_shell_variables")]
    [AgentCovers("action:Console/Console_EnvFilter")]
    [AgentCovers("action:Console/Console_EnvList")]
    [CoversNode("console-ai-act-list-shell-variables")]
    public void ListShellVariables_ListsWhatTheFilterBoxAndTheListShow() => OnUi(async (page, _) =>
    {
        var model = ModelOf(page);
        model.EnvVars.Add(new EnvVar { Name = "PATH", Value = @"C:\bin" });
        model.EnvVars.Add(new EnvVar { Name = "GREETING", Value = "hello" });

        OpenEnvironmentTab(page);
        page.TypeInto("Console_EnvFilter", "HELLO");
        Assert.AreEqual("GREETING", model.VisibleEnvVars.Single().Name, "the box narrows the list the person sees");

        var filtered = await page.AnsweredAsync("list_shell_variables", new JsonObject { ["filter"] = "HELLO" });
        StringAssert.Contains(filtered, "GREETING=hello");
        Assert.IsFalse(filtered.Contains("PATH="), "the tool narrows as the box does");
        Assert.AreEqual("HELLO", model.EnvFilter, "reading is not filtering the person's list");

        var all = await page.AnsweredAsync("list_shell_variables");
        StringAssert.Contains(all, "PATH=" + @"C:\bin");
        StringAssert.Contains(all, "GREETING=hello");
    });

    [TestMethod]
    [AgentCovers("tool:Console/list_command_history")]
    [AgentCovers("action:Console/Console_History")]
    [CoversNode("console-ai-act-list-command-history")]
    public void ListCommandHistory_ListsWhatTheHistoryPanelShows() => OnUi(async (page, terminal) =>
    {
        StringAssert.Contains(await page.AnsweredAsync("list_command_history"), "No command has been run");

        await RanAsync(page, terminal, "whoami", @"contoso\ada");
        await page.SettleUntilAsync(() => ModelOf(page).CommandHistory.Contains("whoami"), "the command is not in the history");

        var listed = await page.AnsweredAsync("list_command_history");
        StringAssert.Contains(listed, "1 command(s), newest first");
        Assert.AreEqual(ModelOf(page).CommandHistory.Single(), listed.Split('\n').Last().Trim());
    });

    [TestMethod]
    [AgentCovers("tool:Console/read_terminal_screen")]
    [AgentCovers("action:Console/Console_Running")]
    [CoversNode("console-ai-act-read-terminal-screen")]
    public void ReadTerminalScreen_ReadsWhatTheTerminalShows_AndTheModelIsToldWhenACommandRuns() => OnUi(async (page, terminal) =>
    {
        terminal.Emit(Encoding.UTF8.GetBytes("\r\nBuild finished\r\n" + Prompt));
        page.Settle();

        var screen = await page.AnsweredAsync("read_terminal_screen");
        StringAssert.Contains(screen, "Build finished");
        Assert.AreEqual(0, Typed(terminal, "Build finished"), "reading the screen types nothing");

        ModelOf(page).SendCommand("ping -t host");
        await page.SettleUntilAsync(() => ModelOf(page).IsBusy, "the shell is not busy with the command");
        StringAssert.Contains(page.Context, "A command is running", "the model is told what the label 'Running' tells the person");
    });

    // ── Variables, set as the editor sets them ────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Console/set_shell_variable")]
    [AgentCovers("action:Console/Console_AddEnvVar")]
    [AgentCovers("action:Console/Console_EnvEditName")]
    [AgentCovers("action:Console/Console_EnvEditValue")]
    [AgentCovers("action:Console/Console_EnvEditScope")]
    [AgentCovers("action:Console/Console_EnvEditSave")]
    [CoversNode("console-ai-act-set-shell-variable")]
    public void SetShellVariable_AsksFirst_ThenSetsWhatTheEditorSets() => UiTurns.OnUi(async () =>
    {
        var folder = Folder();
        var (byHand, handShell)   = await OpenedAsync(folder);
        var (byAgent, agentShell) = await OpenedAsync(folder);
        using var _ = byHand;
        using var __ = byAgent;

        OpenEnvironmentTab(byHand);
        byHand.Press("Console_AddEnvVar");
        byHand.TypeInto("Console_EnvEditName", "GREETING");
        byHand.TypeInto("Console_EnvEditValue", "hello");
        byHand.Pick("Console_EnvEditScope", byHand.Named<ComboBox>("Console_EnvEditScope").Items.Cast<EnvScopeChoice>().Single(choice => choice.Scope == EnvScope.Session));
        byHand.Press("Console_EnvEditSave");
        await byHand.SettleUntilAsync(() => handShell.Written.Contains("GREETING"), "the editor's save never reached the shell");

        var answer = await byAgent.AskedFirstAsync("set_shell_variable", new JsonObject { ["name"] = "GREETING", ["value"] = "hello", ["scope"] = "session" },
                                                   () => !agentShell.Written.Contains("GREETING"));
        await byAgent.SettleUntilAsync(() => agentShell.Written.Contains("GREETING"), "the tool's variable never reached the shell");

        StringAssert.Contains(answer, "Set GREETING");
        Assert.AreEqual(handShell.Written, agentShell.Written, "what the shell is sent");
        CollectionAssert.AreEqual(ModelOf(byHand).EnvVars.Select(v => $"{v.Name}={v.Value}").ToList(),
                                  ModelOf(byAgent).EnvVars.Select(v => $"{v.Name}={v.Value}").ToList());
        Assert.AreEqual(ModelOf(byHand).EnvEditVisible, ModelOf(byAgent).EnvEditVisible);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Console/set_shell_variable")]
    [CoversNode("console-ai-act-set-shell-variable")]
    public void SetShellVariable_RefusesAScopeItDoesNotKnow_AndAShellThatIsBusy() => OnUi(async (page, terminal) =>
    {
        var unknown = await page.CalledAsync("set_shell_variable", new JsonObject { ["name"] = "A", ["value"] = "1", ["scope"] = "galaxy" });
        StringAssert.Contains(unknown.AnswerToStep(0), "Unknown scope");

        ModelOf(page).SendCommand("ping -t host");
        await page.SettleUntilAsync(() => ModelOf(page).IsBusy, "the shell is not busy with the command");
        var written = terminal.Written;
        var busy = await page.CalledAsync("set_shell_variable", new JsonObject { ["name"] = "A", ["value"] = "1" });
        StringAssert.Contains(busy.AnswerToStep(0), "A command is running");
        Assert.AreEqual(written, terminal.Written, "nothing is typed into a program that is running");
    });

    // ── The launch picker ─────────────────────────────────────────────────────

    private static ConsoleConfig WithBuild()
    {
        var config = new ConsoleConfig();
        config.Environments.Add(new TerminalEnvironment { Name = "Build", TabTitle = "Build", InitialCommand = "make all", EnvOverrides = new() { ["CONFIG"] = "release" } });
        return config;
    }

    [TestMethod]
    [AgentCovers("tool:Console/pick_environment")]
    [AgentCovers("action:Console/Console_EnvPickOption")]
    [AgentCovers("action:Console/Console_EnvPickerAlwaysUse")]
    [CoversNode("console-ai-act-pick-environment")]
    public void PickEnvironment_AsksFirst_ThenAppliesWhatTheOptionApplies() => UiTurns.OnUi(async () =>
    {
        var folder = Folder();
        var handConfig  = WithBuild();
        var agentConfig = WithBuild();
        var (byHand, handShell)   = await OpenedAsync(folder, handConfig);
        var (byAgent, agentShell) = await OpenedAsync(folder, agentConfig);
        using var _ = byHand;
        using var __ = byAgent;
        ModelOf(byHand).ShowEnvironmentPicker(handConfig.Environments, folder);
        ModelOf(byAgent).ShowEnvironmentPicker(agentConfig.Environments, folder);
        byHand.Settle();
        StringAssert.Contains(byAgent.Context, "pick_environment", "the model is told the question is up");
        StringAssert.Contains(byAgent.Context, "Build");

        byHand.Toggle("Console_EnvPickerAlwaysUse");
        byHand.PressOnRow("Console_EnvPickOption", row => row is TerminalEnvironment { Name: "Build" });

        var answer = await byAgent.AskedFirstAsync("pick_environment", new JsonObject { ["name"] = "build", ["always_use_here"] = true },
                                                   () => ModelOf(byAgent).EnvPickerVisible && !agentShell.Written.Contains("CONFIG"));
        await byAgent.SettleUntilAsync(() => agentShell.Written.Contains("CONFIG"), "the environment's variables never reached the shell");

        StringAssert.Contains(answer, "Build");
        Assert.IsFalse(ModelOf(byHand).EnvPickerVisible);
        Assert.AreEqual(ModelOf(byHand).EnvPickerVisible, ModelOf(byAgent).EnvPickerVisible);
        Assert.AreEqual(handShell.Written, agentShell.Written, "what the shell is sent");
        Assert.AreEqual(handConfig.FolderBindings.Single().EnvName, agentConfig.FolderBindings.Single().EnvName, "the folder remembers it");
        Assert.AreEqual(handConfig.FolderBindings.Single().FolderPath, agentConfig.FolderBindings.Single().FolderPath);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Console/pick_environment")]
    [CoversNode("console-ai-act-pick-environment")]
    public void PickEnvironment_NamesTheOptions_WhenTheNameIsNotOne_AndSaysWhenNothingIsAsked() => UiTurns.OnUi(async () =>
    {
        var config = WithBuild();
        var (page, terminal) = await OpenedAsync(Folder(), config);
        using var _ = page;

        var none = await page.CalledAsync("pick_environment", new JsonObject { ["name"] = "Build" });
        StringAssert.Contains(none.AnswerToStep(0), "No environment is being asked for");

        ModelOf(page).ShowEnvironmentPicker(config.Environments, Folder());
        var unknown = await page.CalledAsync("pick_environment", new JsonObject { ["name"] = "Ship" });
        StringAssert.Contains(unknown.AnswerToStep(0), "Choose one of: Command Prompt, Build");
        Assert.IsTrue(ModelOf(page).EnvPickerVisible, "the question stays up");
        Assert.AreEqual(0, config.FolderBindings.Count);
    });

    // ── The environments the Configure panel edits ────────────────────────────

    private static string Summary(ConsoleConfig config) => string.Join("|", config.Environments.Select(env =>
        $"{env.Name};{env.TabTitle};{env.InitialCommand};{string.Join(",", env.EnvOverrides.Select(pair => pair.Key + "=" + pair.Value))}"))
        + "#" + string.Join("|", config.FolderBindings.OrderBy(binding => binding.FolderPath, StringComparer.Ordinal).Select(binding => $"{binding.FolderPath}>{binding.EnvName}"));

    [TestMethod]
    [AgentCovers("tool:Console/list_console_environments")]
    [AgentCovers("action:Console/ConsoleEnv_List")]
    [CoversNode("console-ai-act-list-console-environments")]
    public void ListConsoleEnvironments_ListsWhatThePanelsListHolds() => UiTurns.OnUi(async () =>
    {
        var config = WithBuild();
        config.BindFolder(@"C:\work", "Build", StringComparison.OrdinalIgnoreCase);
        var (page, _) = await OpenedAsync(Folder(), config);
        using var _ = page;

        var listed = await page.AnsweredAsync("list_console_environments");

        foreach (var row in new ConsoleEnvironmentsEditorViewModel(config).Environments)
            StringAssert.Contains(listed, row.Name);
        StringAssert.Contains(listed, "`make all`");
        StringAssert.Contains(listed, "CONFIG=release");
        StringAssert.Contains(listed, @"C:\work opens in Build");
    });

    [TestMethod]
    [AgentCovers("tool:Console/save_console_environment")]
    [AgentCovers("action:Console/ConsoleEnv_Add")]
    [AgentCovers("action:Console/ConsoleEnv_Name")]
    [AgentCovers("action:Console/ConsoleEnv_TabTitle")]
    [AgentCovers("action:Console/ConsoleEnv_InitialCommand")]
    [AgentCovers("action:Console/ConsoleEnv_Variables")]
    [CoversNode("console-ai-act-save-console-environment")]
    public void SaveConsoleEnvironment_AsksFirst_ThenSavesWhatThePanelsEditorSaves() => UiTurns.OnUi(async () =>
    {
        var handConfig  = new ConsoleConfig();
        var agentConfig = new ConsoleConfig();
        var (byAgent, _) = await OpenedAsync(Folder(), agentConfig);
        using var page = byAgent;

        var editor = new ConsoleEnvironmentsEditorViewModel(handConfig);
        editor.AddCommand.Execute(null);
        var row = editor.Selected!;
        row.Name           = "Build";
        row.TabTitle       = "Build tab";
        row.InitialCommand = "make all";
        row.OverridesText  = "CONFIG=release";
        editor.Apply();

        var answer = await page.AskedFirstAsync("save_console_environment",
            new JsonObject { ["name"] = "Build", ["tab_title"] = "Build tab", ["initial_command"] = "make all", ["variables"] = "CONFIG=release" },
            () => agentConfig.Environments.Count == 1);
        StringAssert.Contains(answer, "Added the Build environment");
        Assert.AreEqual(Summary(handConfig), Summary(agentConfig));

        // Renamed, with what was not given left as it was; a name already taken is refused.
        editor = new ConsoleEnvironmentsEditorViewModel(handConfig);
        editor.Environments.Single(each => each.Name == "Build").Name = "Release";
        editor.Apply();
        var renamed = (await page.CalledAsync("save_console_environment", new JsonObject { ["name"] = "Build", ["new_name"] = "Release" })).AnswerToStep(0);
        StringAssert.Contains(renamed, "Saved the Release environment");
        Assert.AreEqual(Summary(handConfig), Summary(agentConfig));

        var taken = await page.CalledAsync("save_console_environment", new JsonObject { ["name"] = "Release", ["new_name"] = agentConfig.Environments[0].Name });
        StringAssert.Contains(taken.AnswerToStep(0), "no two may share one");
        Assert.AreEqual(Summary(handConfig), Summary(agentConfig), "a refused edit saves nothing");
    });

    [TestMethod]
    [AgentCovers("tool:Console/remove_console_environment")]
    [AgentCovers("action:Console/ConsoleEnv_Remove")]
    [CoversNode("console-ai-act-remove-console-environment")]
    public void RemoveConsoleEnvironment_AsksFirst_ThenRemovesAsThePanelDoes_AndKeepsTheLastOne() => UiTurns.OnUi(async () =>
    {
        var handConfig  = WithBuild();
        var agentConfig = WithBuild();
        handConfig.BindFolder(@"C:\work", "Build", StringComparison.OrdinalIgnoreCase);
        agentConfig.BindFolder(@"C:\work", "Build", StringComparison.OrdinalIgnoreCase);
        var (page, _) = await OpenedAsync(Folder(), agentConfig);
        using var _ = page;

        var editor = new ConsoleEnvironmentsEditorViewModel(handConfig);
        editor.Selected = editor.Environments.Single(each => each.Name == "Build");
        editor.RemoveCommand.Execute(null);
        editor.Apply();

        var answer = await page.AskedFirstAsync("remove_console_environment", new JsonObject { ["name"] = "Build" }, () => agentConfig.Environments.Count == 2);
        StringAssert.Contains(answer, "Removed the Build environment");
        Assert.AreEqual(Summary(handConfig), Summary(agentConfig));
        Assert.AreEqual(0, agentConfig.FolderBindings.Count, "the folders that remembered it let it go");

        var last = await page.CalledAsync("remove_console_environment", new JsonObject { ["name"] = agentConfig.Environments[0].Name });
        StringAssert.Contains(last.AnswerToStep(0), "last environment cannot be removed");
        var unknown = await page.CalledAsync("remove_console_environment", new JsonObject { ["name"] = "Nowhere" });
        StringAssert.Contains(unknown.AnswerToStep(0), "No environment is named");
        Assert.AreEqual(1, agentConfig.Environments.Count);
    });

    [TestMethod]
    [AgentCovers("tool:Console/set_console_folder_environment")]
    [AgentCovers("action:Console/ConsoleEnv_RemoveBinding")]
    [AgentCovers("action:Console/ConsoleEnv_BindingEnv")]
    [CoversNode("console-ai-act-set-console-folder-environment")]
    public void SetConsoleFolderEnvironment_AsksFirst_ThenChangesAndForgetsAsThePanelDoes() => UiTurns.OnUi(async () =>
    {
        var handConfig  = WithBuild();
        var agentConfig = WithBuild();
        foreach (var config in new[] { handConfig, agentConfig })
        {
            config.BindFolder(@"C:\work", "Build", StringComparison.OrdinalIgnoreCase);
            config.BindFolder(@"C:\play", "Build", StringComparison.OrdinalIgnoreCase);
        }
        var (page, _) = await OpenedAsync(Folder(), agentConfig);
        using var _ = page;

        var editor = new ConsoleEnvironmentsEditorViewModel(handConfig);
        editor.Locations.Single(each => each.FolderPath == @"C:\work").EnvName = handConfig.Environments[0].Name;
        editor.Apply();
        var changed = await page.AskedFirstAsync("set_console_folder_environment",
            new JsonObject { ["folder"] = @"C:\work", ["environment"] = agentConfig.Environments[0].Name },
            () => agentConfig.FindBoundEnvName(@"C:\work", StringComparison.OrdinalIgnoreCase) == "Build");
        StringAssert.Contains(changed, "now opens its consoles in");
        Assert.AreEqual(Summary(handConfig), Summary(agentConfig));

        editor = new ConsoleEnvironmentsEditorViewModel(handConfig);
        editor.RemoveLocationCommand.Execute(editor.Locations.Single(each => each.FolderPath == @"C:\play"));
        editor.Apply();
        var forgotten = (await page.CalledAsync("set_console_folder_environment", new JsonObject { ["folder"] = @"C:\play" })).AnswerToStep(0);
        StringAssert.Contains(forgotten, "no longer remembers");
        Assert.AreEqual(Summary(handConfig), Summary(agentConfig));

        var nothing = await page.CalledAsync("set_console_folder_environment", new JsonObject { ["folder"] = @"C:\play" });
        StringAssert.Contains(nothing.AnswerToStep(0), "No environment is remembered");
        var unknown = await page.CalledAsync("set_console_folder_environment", new JsonObject { ["folder"] = @"C:\play", ["environment"] = "Nowhere" });
        StringAssert.Contains(unknown.AnswerToStep(0), "No environment is named");
    });
}
