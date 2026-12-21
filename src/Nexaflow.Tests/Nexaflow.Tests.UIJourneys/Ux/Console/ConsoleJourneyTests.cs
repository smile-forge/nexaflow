using System;
using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The Console (PTY terminal) journey. The Console opens for a <i>location</i> — it has no default ribbon button, so the journey opens it
/// deterministically via the file browser's <b>"Cmd Here"</b> folder action on a temp folder. Its first steps are the launch-time
/// environment picker, which appears for a location with no remembered environment <i>and</i> more than one environment configured, so
/// the journey seeds two; the steps that follow dismiss the picker each time they open a console.
/// <para>
/// Then the console itself: its panels and the Configure link; a command typed into the live cmd.exe — echoed back, kept in History and
/// run again from there — read back through the terminal's own text as UI Automation reads it; the terminal's menu; the Environment
/// panel listing this computer's variables, filtering them, opening a variable to edit and setting a new one in the shell; and the
/// Configure link opening the console's environments, where the location the picker remembered is listed. Every command typed only
/// prints or sets a variable in this shell; nothing is written outside the journey's temp folders. Soft-asserted, so one gap does not
/// hide the rest.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("console")]
public class ConsoleJourneyTests : UiJourneyTestBase
{
    /// <summary>What the journey has the shell echo, to find in what the terminal shows.</summary>
    private const string Marker = "nexaflow-journey";

    /// <summary>The folder a pick was remembered for, so Configure can be seen to list it.</summary>
    private string? _remembered;

    /// <summary>
    /// Two environments under the default workspace. Written as an older version than any the app ships, so
    /// the config manager migrates it forward on load rather than this test having to know the build's version.
    /// </summary>
    protected override void SeedConfig(string configDir)
    {
        var dir = Path.Combine(configDir, "Contexts", "Default", "console");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "config_0.0.0.1.json"), """
            {
              "Environments": [
                { "Name": "Command Prompt", "TabTitle": "Console" },
                { "Name": "Journey shell",  "TabTitle": "Journey" }
              ]
            }
            """);
    }

    /// <summary>The launch-time environment picker, cancelled and then answered, then the console's own chrome and shell.</summary>
    [TestMethod]
    [CoversNode("console-ui")]
    [CoversNode("console-configure-button")]
    [CoversNode("pty-terminal")]
    [JourneyCovers("node:console-cmd-here")]
    [JourneyCovers("node:console-environments-group")]
    [JourneyCovers("config:ConsoleConfig.FolderBindings")]
    [JourneyCovers("config:ConsoleConfig.Environments")]
    public void Console_Journey()
    {
        RunStep("the environment picker: Cancel falls back to the first environment", PickerCancels);
        RunStep("the environment picker: a pick is remembered for its location", PickerRemembers);
        RunStep("the remembered location opens in its environment, without asking", RememberedOpens);
        RunStep("the console's side panel and Configure button", ConsoleControls);
        RunStep("the shell runs what is typed, and History runs it again", TypedAndRunAgain);
        RunStep("the terminal's menu picks out, copies and clears", TerminalMenu);
        RunStep("the Environment panel lists, filters, opens and sets variables", EnvironmentPanel);
        RunStep("Configure opens the console's environments, with the remembered location, and an edit there is applied", ConfigureEnvironments);
        RunStep("the environment's tab title edited there is the console's", TheEditedTitleIsTheConsoles);
        AssertJourney();
    }

    /// <summary>
    /// Cancel is pressed on one new location; the console falls back to the first environment. The centre pane is a live cmd.exe surface.
    /// </summary>
    private void PickerCancels()
    {
        Assert.IsNotNull(WaitForId("DirectoryTree", 15), "Default FileSystem tab did not load.");

        Check("Cmd Here on a new location asks which environment", () =>
            CmdHere(NewFolder()) && WaitForFs(() => CountOf("Console_EnvPickOption") == 2, 15));
        CheckDoes("Cancel dismisses the picker", "Console_EnvPickerCancel", () => WaitForGone("Console_EnvPickerCancel"));
    }

    /// <summary>An environment is picked with "always use it here" ticked on another location, proven by the binding landing in the config on disk.</summary>
    private void PickerRemembers()
    {
        var remembered = NewFolder();
        Check("Cmd Here on another location asks again", () =>
            CmdHere(remembered) && WaitForFs(() => CountOf("Console_EnvPickOption") == 2, 15));
        Check("'Always use this environment here' ticks", () => SetToggle("Console_EnvPickerAlwaysUse", true));
        Check("Picking the second environment dismisses the picker", () =>
            PressNth("Console_EnvPickOption", 1) && WaitForGone("Console_EnvPickerCancel"));
        Check("The choice is remembered for that location", () =>
            WaitForFs(() => ConsoleConfigText().Contains(Path.GetFileName(remembered)), 5));
        _remembered = remembered;
    }

    /// <summary>Cmd Here on the location a pick was remembered for: no picker, and the console titled as its environment says.</summary>
    private void RememberedOpens()
    {
        if (_remembered is not { } folder)
        {
            Check("A location was remembered to go back to", () => false);
            return;
        }

        Check("Cmd Here on the remembered location opens the console", () => CmdHere(folder));
        Check("without asking which environment", () => WaitFor(() => WaitForId("Console_EnvPickerCancel", 1), 3) is null);
        Check("in the environment remembered there, titled as it says", () =>
            WaitForFs(() => MainWindow.FindAllDescendants(cf => cf.ByAutomationId("TabItem_Console"))
                                      .Any(tab => tab.FindFirstDescendant(cf => cf.ByName("Journey")) is not null), 5));
    }

    private static string NewFolder() =>
        Directory.CreateDirectory(
            Path.Combine(TestTemp.Root, "nexaflow-consolejourney-" + Guid.NewGuid().ToString("N"))).FullName;

    /// <summary>The file browser, into <paramref name="folder"/>, and its "Cmd Here" folder action. True once the console is open.</summary>
    private bool CmdHere(string folder)
    {
        NavigateFileBrowserTo(folder);
        var action = WaitForId("CmdHereAction", 8);
        if (action is null) return false;
        action.AsButton().Invoke();
        return WaitForId("ConsoleView", 15) is not null;
    }

    /// <summary>The console config as the app last saved it, or empty before it has saved one.</summary>
    private string ConsoleConfigText()
    {
        var dir = Path.Combine(ConfigDir, "Contexts", "Default", "console");
        if (!Directory.Exists(dir)) return string.Empty;
        try
        {
            return Directory.GetFiles(dir, "config_*.json")
                            .Select(File.ReadAllText)
                            .FirstOrDefault(t => t.Contains("FolderBindings")) ?? string.Empty;
        }
        catch (IOException) { return string.Empty; }   // mid-write — the caller retries
    }

    private void ConsoleControls()
    {
        var view = OpenConsole();
        Assert.IsNotNull(view, "ConsoleView did not open (the file browser's 'Cmd Here' folder action).");

        // Side-panel sub-tabs — pure panel switches, safe to invoke and reliably present.
        CheckPresent("Side panel tabs", "Console_SidePanelTabs");
        CheckInvoke("Environment sub-tab", "Console_EnvironmentTab");
        CheckInvoke("Files sub-tab", "Console_FilesTab");
        CheckPresent("The Files list", "Console_FilesList");

        // The folder the shell is in, across the top.
        Check("The path bar names the console's folder", () =>
            WaitForFs(() => WaitForId("Console_Path", 1)?.Name.Contains("nexaflow-consolejourney-", StringComparison.Ordinal) == true, 5));

        // Configure deep-link — present here; ConfigureEnvironments presses it.
        CheckPresent("Configure button", "Console_Configure");
    }

    /// <summary>
    /// A command typed into the terminal, as a person types it: the shell echoes it and prints its output, both read back through the
    /// terminal's own text; the running mark goes once the prompt is back; History keeps the command, and pressing it runs it again.
    /// </summary>
    private void TypedAndRunAgain()
    {
        Assert.IsNotNull(OpenConsole(), "ConsoleView did not open.");
        var terminal = WaitForId("Console_Terminal", 10);
        Assert.IsNotNull(terminal, "The terminal surface is not there.");

        Check("The shell's prompt is drawn", () => WaitForFs(() => TerminalText().Contains('>'), 20));
        Check("The terminal takes what is typed", () => TypeInTerminal(terminal, $"echo {Marker}"));
        Check("The shell echoed the command and printed its output", () =>
            WaitForFs(() => Occurrences(TerminalText(), Marker) >= 2, 15));
        Check("The running mark goes once the prompt is back", () => WaitForGone("Console_Running", 10));

        CheckPresent("History", "Console_History");
        Check("History keeps the command", () => WaitForFs(() => CountOf("Console_HistoryEntry") >= 1, 5));
        CheckDoes("Pressing it runs it again", "Console_HistoryEntry", () =>
            WaitForFs(() => Occurrences(TerminalText(), Marker) >= 4, 15));
    }

    /// <summary>The terminal's menu, on a console of its own (each step starts from the file browser): Select all and Copy, Paste
    /// offered, Clear scrollback — each closing the menu.</summary>
    private void TerminalMenu()
    {
        Assert.IsNotNull(OpenConsole(), "ConsoleView did not open.");
        var terminal = WaitForId("Console_Terminal", 10);
        Assert.IsNotNull(terminal, "The terminal surface is not there.");

        RightClickAt(CentreOf(terminal));
        Check("The menu offers Paste", () => WaitForFs(() => OpenMenuItems().Any(i => i.Properties.AutomationId.ValueOrDefault == "Terminal_Paste"), 3));
        Check("Select all picks everything out", () => PickMenuItemById("Terminal_SelectAll") && NoMenuOpen());

        RightClickAt(CentreOf(terminal));
        Check("Copy copies it", () => PickMenuItemById("Terminal_Copy") && NoMenuOpen());

        RightClickAt(CentreOf(terminal));
        Check("Clear scrollback keeps the screen", () =>
            PickMenuItemById("Terminal_ClearScrollback") && NoMenuOpen() && TerminalText().Contains('>'));
    }

    /// <summary>
    /// The Environment panel: this computer's variables listed and filtered; one opened from its menu for editing and cancelled; its
    /// Copy; and a new one added and set in the running shell, the set command landing in History.
    /// </summary>
    private void EnvironmentPanel()
    {
        Assert.IsNotNull(OpenConsole(), "ConsoleView did not open.");
        CheckInvoke("Environment sub-tab", "Console_EnvironmentTab");
        Check("This computer's variables are listed", () => WaitForFs(() => ListCount("Console_EnvList") > 3, 10));
        var all = ListCount("Console_EnvList");
        Check("The filter narrows them", () =>
            TypeInto("Console_EnvFilter", "PATH") && WaitForFs(() => ListCount("Console_EnvList") is > 0 and var shown && shown < all, 5));

        Check("A variable's menu opens it for editing", () => VariableMenu("Console_EnvEdit") && WaitForFs(() => Exists("Console_EnvEditValue"), 3));
        CheckPresent("Its name", "Console_EnvEditName");
        CheckPresent("Where it is written", "Console_EnvEditScope");
        CheckDoes("Cancel closes the editor", "Console_EnvEditCancel", () => WaitForGone("Console_EnvEditSave"));
        Check("A variable's menu copies it", () => VariableMenu("Console_EnvCopy") && NoMenuOpen());

        CheckDoes("＋ opens the editor for a new variable", "Console_AddEnvVar", () => WaitForFs(() => Exists("Console_EnvEditSave"), 3));
        Check("It takes a name", () => TypeInto("Console_EnvEditName", "NEXA_JOURNEY"));
        Check("… and a value", () => TypeInto("Console_EnvEditValue", "on"));
        CheckDoes("Save sets it in the running shell", "Console_EnvEditSave", () =>
            WaitForGone("Console_EnvEditSave") && WaitForName("set \"NEXA_JOURNEY=on\"", 10) is not null);
        Check("The filter clears", () => TypeInto("Console_EnvFilter", ""));
    }

    /// <summary>Right-clicks the first listed variable and presses <paramref name="itemId"/> in its menu.</summary>
    private bool VariableMenu(string itemId)
    {
        var row = WaitForId("Console_EnvList", 3)?.FindFirstChild(cf => cf.ByControlType(ControlType.ListItem));
        if (row is null) return false;
        RightClickAt(CentreOf(row));
        return PickMenuItemById(itemId);
    }

    /// <summary>The Configure link opens the console's environments in the workspace panel, the remembered location listed under them.</summary>
    private void ConfigureEnvironments()
    {
        Assert.IsNotNull(OpenConsole(), "ConsoleView did not open.");
        CheckDoes("Configure opens the console's environments", "Console_Configure", () => WaitForFs(() => Exists("ConsoleEnv_Name"), 10));
        CheckExists("The environment's tab title", "ConsoleEnv_TabTitle");
        CheckExists("Its start-up command", "ConsoleEnv_InitialCommand");
        CheckExists("Its variables", "ConsoleEnv_Variables");
        Check("The remembered locations open", () => SetToggle("ConsoleEnv_LocationsToggle", true));
        Check("The location the picker remembered is listed with its environment", () =>
            _remembered is null || WaitForFs(() => Exists("ConsoleEnv_BindingEnv") && Exists("ConsoleEnv_RemoveBinding"), 5));
        // The second environment's tab title, renamed and applied to the running workspace.
        Check("The second environment is picked in the list", () =>
            EnvironmentNamed("Journey shell") is { } row && row.Patterns.SelectionItem.PatternOrDefault is { } item && Selects(item)
            && WaitForFs(() => WaitForId("ConsoleEnv_TabTitle", 1)?.AsTextBox().Text == "Journey", 3));
        Check("Its tab title is renamed", () =>
            WaitForId("ConsoleEnv_TabTitle", 3)?.AsTextBox() is { } title && Renamed(title, "Journey edited"));
        CheckInvoke("Apply keeps it", "WorkspacePanel_Apply");
        // Closing takes the edit up — in the window held, or in one that replaces it when the workspace restarts for it.
        Check("Close closes the panel", () =>
        {
            if (!PressNth("WorkspacePanel_Close", 0)) return false;
            try { FollowReplacedShellWindow(); }
            catch (TimeoutException) { }
            return WaitForGone("WorkspacePanel_CloseX");
        });
    }

    /// <summary>The location the picker remembered opens in its environment, now titled as the edit says.</summary>
    private void TheEditedTitleIsTheConsoles()
    {
        if (_remembered is not { } folder)
        {
            Check("A location was remembered to go back to", () => false);
            return;
        }

        Check("Cmd Here on the remembered location opens the console", () => CmdHere(folder));
        Check("titled as the edited environment now says", () =>
            WaitForFs(() => MainWindow.FindAllDescendants(cf => cf.ByAutomationId("TabItem_Console"))
                                      .Any(tab => tab.FindFirstDescendant(cf => cf.ByName("Journey edited")) is not null), 5));
    }

    /// <summary>The environments list's row named <paramref name="name"/>.</summary>
    private AutomationElement? EnvironmentNamed(string name) =>
        WaitForId("ConsoleEnv_List", 3)?.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
            .FirstOrDefault(row => row.Name == name || row.FindFirstDescendant(cf => cf.ByName(name)) is not null);

    private static bool Selects(FlaUI.Core.Patterns.ISelectionItemPattern item)
    {
        item.Select();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary><paramref name="text"/> typed into <paramref name="box"/> over what it held, as a person types it, and the box left — where
    /// the editor takes what was typed.</summary>
    private static bool Renamed(TextBox box, string text)
    {
        box.Focus();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type(text);
        Keyboard.Type(VirtualKeyShort.TAB);
        Wait.UntilInputIsProcessed();
        return box.Text == text;
    }

    /// <summary>
    /// Opens a Console tab through the file browser's "Cmd Here" folder action on a fresh temp folder — the Console's real
    /// entry point; with no file row selected it applies to the current folder and surfaces in the ActionStrip with
    /// AutomationId == its type name. The picker that a new location raises is cancelled, which opens the first environment.
    /// Returns the ConsoleView root, or null if it never opened.
    /// </summary>
    private AutomationElement? OpenConsole()
    {
        if (!CmdHere(NewFolder())) return null;
        if (WaitForId("Console_EnvPickerCancel", 3) is { } cancel) cancel.AsButton().Invoke();
        return WaitForId("ConsoleView", 15);
    }

    /// <summary>What the terminal shows, as UI Automation reads it — the surface's text.</summary>
    private string TerminalText()
        => WaitForId("Console_Terminal", 1)?.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault ?? string.Empty;

    /// <summary>Gives the terminal the keyboard and types <paramref name="line"/> into it, then Enter, as a person does.</summary>
    private bool TypeInTerminal(AutomationElement terminal, string line)
    {
        terminal.Click();
        Wait.UntilInputIsProcessed();
        if (!InFront()) return false;
        Keyboard.Type(line);
        Keyboard.Type(VirtualKeyShort.RETURN);
        Wait.UntilInputIsProcessed();
        return true;
    }

    private static int Occurrences(string text, string word)
    {
        int count = 0;
        for (int at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + word.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}
