using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Wsl.UI;

/// <summary>
/// The WSL shell, as a Windows person uses it: Shell Here on a folder of the distro opens the distro's own shell in its own tab, named
/// after the distro. A command typed there runs and is kept in History, and runs again — in the background too, its output in a card.
/// What is typed is completed from a list under the cursor. Files go into the distro from the file browser's "Copy to …", and come back
/// out through the Files panel's menu. A folder of this PC is kept in sync with one of the distro, paused, resumed and forgotten. The
/// Environment panel lists the distro's variables, live and for a new shell, and sets one. And a long command left running while the
/// person looks elsewhere is held in the chrome's remote, which stops it and brings the shell back.
/// <para>
/// Needs a WSL distro, which Windows Sandbox has none of: run it on a desktop that has one, with
/// <c>--filter "TestCategory=UI&amp;TestCategory=Wsl"</c>. Inconclusive where WSL has no distro. Everything it makes in the distro is under
/// a folder of its own in the distro user's home, removed at the end. Soft-asserted, so one gap does not hide the rest.
/// </para>
/// </summary>
[TestClass]
[TestCategory("UI")]
[TestCategory("Wsl")]
[CoversNode("wslshell")]
public class WslShellJourneyTests : UiJourneyTestBase
{
    private const string Marker = "nexaflow-journey";

    private string _distro = "";
    private string _home = "";
    private string _work = "";
    private string _windows = "";

    /// <summary>The distro's folder of this journey's own, in its user's home, as Linux names it. Not under /tmp: a distro that runs
    /// systemd gives its shells a /tmp of their own, which \\wsl.localhost does not show.</summary>
    private string LinuxWork => $"{_home}/{_work}";

    /// <summary>The same folder, as Windows reaches it.</summary>
    private string WindowsWork => $@"\\wsl.localhost\{_distro}{_home.Replace('/', '\\')}\{_work}";

    protected override TimeSpan JourneyBudget => TimeSpan.FromMinutes(6);

    [TestMethod]
    [CoversNode("wslshell-ui")]
    [CoversNode("wslshell-transfer")]
    [CoversNode("wslshell-send-to")]
    [CoversNode("wslshell-sync")]
    [CoversNode("wslshell-long-commands")]
    [CoversNode("wslshell-remote")]
    [CoversNode("wslshell-background-runs")]
    [CoversNode("wslshell-completion")]
    public void Wsl_Journey()
    {
        _distro = FirstDistro() ?? throw new AssertInconclusiveException("WSL has no distro installed on this machine.");
        _home   = HomeOf(_distro) ?? throw new AssertInconclusiveException($"{_distro} names no home for its user.");
        _work    = $"{Marker}-{Guid.NewGuid():N}";
        _windows = Directory.CreateDirectory(Path.Combine(TestTemp.Root, $"{Marker}-windows-{Guid.NewGuid():N}")).FullName;
        File.WriteAllText(Path.Combine(_windows, "from-windows.txt"), "made on windows");
        Directory.CreateDirectory(WindowsWork);
        try
        {
            RunStep("Shell Here opens the distro's own shell, named after it", OpensTheShell);
            RunStep("a command runs, is kept in History, and runs again", TypedAndRunAgain);
            RunStep("what is typed is completed from a list under the cursor", Completes);
            RunStep("a command runs in the background, its output in a card", RunsInTheBackground);
            RunStep("files go into the distro from the file browser, and out from the Files panel", MovesFiles);
            RunStep("a folder of this PC is kept in sync with the distro", KeepsAFolderInSync);
            RunStep("the Environment panel lists the distro's variables and sets one", EnvironmentPanel);
            RunStep("a long command out of sight is held in the chrome's remote", RemoteForALongCommand);
        }
        finally
        {
            try { Directory.Delete(WindowsWork, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        AssertJourney();
    }

    private void OpensTheShell()
    {
        NavigateFileBrowserTo(WindowsWork);
        var action = WaitForId("ShellHereAction", 8);
        Assert.IsNotNull(action, "The 'Shell Here' folder action did not appear for the distro's folder.");
        action!.AsButton().Invoke();
        Assert.IsNotNull(WaitForId("WslShellView", 20), "The distro's shell did not open.");

        Check("The distro is named in the path bar", () => WaitForFs(() => WaitForId("Wsl_Distro", 1)?.Name.Length > 0, 5));
        Check("The folder is shown as Linux names it", () =>
            WaitForFs(() => WaitForId("Wsl_Path", 1)?.Name == LinuxWork, 15));
        CheckPresent("The terminal", "Wsl_Terminal");
        CheckPresent("The side panel's tabs", "Wsl_SidePanelTabs");
        CheckPresent("The path bar's Browse", "Wsl_OpenInBrowser");
        CheckInvoke("The Files tab", "Wsl_FilesTab");
        CheckPresent("The Files list", "Wsl_FilesList");
        CheckPresent("Copy files in from Windows", "Wsl_CopyFromWindows");
        CheckPresent("Paste files in", "Wsl_PasteFiles");
        Check("The shell's prompt is drawn", () => WaitForFs(() => TerminalText().Contains('$'), 20));
    }

    private void TypedAndRunAgain()
    {
        Check("The terminal takes what is typed", () => TypeInTerminal($"echo {Marker}", enter: true));
        Check("The shell echoed the command and printed its output", () => WaitForFs(() => Occurrences(TerminalText(), Marker) >= 2, 15));
        Check("The running mark goes once the prompt is back", () => WaitForGone("Wsl_Running", 10));
        CheckPresent("History", "Wsl_History");
        Check("History keeps the command", () => WaitForFs(() => CountOf("Wsl_HistoryEntry") >= 1, 5));
        CheckDoes("Pressing it runs it again", "Wsl_HistoryEntry", () => WaitForFs(() => Occurrences(TerminalText(), Marker) >= 4, 15));
        Check("Its menu runs it again", () => HistoryMenu("Wsl_HistoryRunAgain") && WaitForFs(() => Occurrences(TerminalText(), Marker) >= 6, 15));
    }

    private void Completes()
    {
        Check("Typing pauses on part of a word", () => TypeInTerminal("ech", enter: false));
        Check("The list of what comes next opens under the cursor", () => WaitForFs(() => FindInAppWindows("Wsl_Completions") is not null, 10));
        Check("Tab takes the first suggestion, and Enter runs the line", () =>
        {
            Keyboard.Type(VirtualKeyShort.TAB);
            Wait.UntilInputIsProcessed();
            Keyboard.Type(" completed-by-tab");
            Keyboard.Type(VirtualKeyShort.RETURN);
            return WaitForFs(() => Occurrences(TerminalText(), "completed-by-tab") >= 2, 15);
        });
        Check("The list is gone once the line runs", () => WaitForFs(() => FindInAppWindows("Wsl_Completions") is null, 5));
    }

    private void RunsInTheBackground()
    {
        Check("A history entry runs in the background", () => HistoryMenu("Wsl_HistoryRunInBackground"));
        Check("The run is listed", () => WaitForFs(() => CountOf("Wsl_Run") >= 1, 10));
        CheckPresent("The background runs", "Wsl_Runs");
        CheckDoes("Pressing it shows what it printed", "Wsl_Run", () => WaitForFs(() => Exists("Wsl_RunOutput"), 5));
        Check("It printed the marker", () => WaitForFs(() => WaitForId("Wsl_RunOutput", 1)?.Name.Contains(Marker) == true, 15));
        CheckInvoke("Its output is copied", "Wsl_RunCopy");
        CheckDoes("The card closes", "Wsl_RunClose", () => WaitForGone("Wsl_RunOutput"));

        Check("A long command starts in the background", () => TypeInTerminal("sleep 60", enter: true) && WaitForFs(() => CountOf("Wsl_HistoryEntry") >= 2, 10));
        SendCtrlC();
        Check("… from its history entry", () => HistoryMenu("Wsl_HistoryRunInBackground", entry: "sleep 60") && WaitForFs(() => CountOf("Wsl_Run") >= 2, 10));
        Check("Its card offers Stop while it runs", () => PressNth("Wsl_Run", 0) && WaitForFs(() => Exists("Wsl_RunStop"), 5));
        CheckDoes("Stop ends it", "Wsl_RunStop", () => WaitForGone("Wsl_RunStop", 10));
        CheckInvoke("The card closes", "Wsl_RunClose");
        CheckDoes("The finished runs are cleared", "Wsl_ClearRuns", () => WaitForGone("Wsl_Run", 5));
    }

    private void MovesFiles()
    {
        NavigateFileBrowserTo(_windows);
        Check("The file browser offers to copy into the distro's shell", () => WaitForFs(() => Exists("SendToShellAction"), 10));
        CheckInvoke("Copy to the distro", "SendToShellAction");
        Check("The folder arrives in the distro", () =>
            WaitForFs(() => File.Exists(Path.Combine(WindowsWork, Path.GetFileName(_windows), "from-windows.txt")), 20));

        Check("Back in the shell", () => SelectShellTab());
        CheckInvoke("The Files tab", "Wsl_FilesTab");
        Check("The copied folder is listed", () => WaitForFs(() => ListCount("Wsl_FilesList") >= 1, 10));
        Check("A row's menu opens it in Nexaflow", () => FilesMenuHas("Wsl_FileOpen"));
        Check("… copies it out to Windows", () => FilesMenuHas("Wsl_FileCopyToWindows"));
        Check("… and copies it, for Explorer to paste", () => FilesMenu("Wsl_FileCopy") && NoMenuOpen());
    }

    private void KeepsAFolderInSync()
    {
        var synced = Directory.CreateDirectory(Path.Combine(TestTemp.Root, $"{Marker}-sync-{Guid.NewGuid():N}")).FullName;
        File.WriteAllText(Path.Combine(synced, "kept.txt"), "kept in sync");
        var linux = $"{LinuxWork}/synced";

        CheckInvoke("The Sync tab", "Wsl_SyncTab");
        CheckDoes("Sync a folder opens its editor", "Wsl_AddSync", () => WaitForFs(() => Exists("Wsl_SyncSave"), 5));
        CheckPresent("Browse for this PC's folder", "Wsl_SyncBrowse");
        Check("This PC's folder", () => TypeInto("Wsl_SyncWindowsFolder", synced));
        Check("The distro's folder", () => TypeInto("Wsl_SyncLinuxFolder", linux));
        CheckPresent("Which way it copies", "Wsl_SyncDirection");
        CheckPresent("What it copies", "Wsl_SyncInclude");
        CheckPresent("What it leaves out", "Wsl_SyncExclude");
        CheckPresent("Whether it deletes too", "Wsl_SyncMirrorDeletes");
        CheckDoes("Save keeps it", "Wsl_SyncSave", () => WaitForGone("Wsl_SyncSave"));
        Check("It is listed", () => WaitForFs(() => Exists("Wsl_SyncList") && Exists("Wsl_SyncSummary"), 5));
        Check("The folder is copied into the distro", () =>
            WaitForFs(() => File.Exists($@"{WindowsWork}\synced\kept.txt"), 30));
        File.WriteAllText(Path.Combine(synced, "later.txt"), "after it started");
        Check("A file made afterwards follows", () => WaitForFs(() => File.Exists($@"{WindowsWork}\synced\later.txt"), 30));

        NavigateFileBrowserTo(_windows);
        Check("Out of sight, the chrome's remote says folders are kept in sync", () =>
            WaitForFs(() => FindInAppWindows("Wsl_RemoteSync") is not null, 10));
        Check("Back in the shell", () => SelectShellTab());
        CheckInvoke("The Sync tab", "Wsl_SyncTab");

        CheckDoes("Pause holds it", "Wsl_SyncPause", () => WaitForFs(() => Exists("Wsl_SyncResume"), 5));
        CheckDoes("Resume lets it run", "Wsl_SyncResume", () => WaitForFs(() => Exists("Wsl_SyncPause"), 5));
        CheckDoes("Edit opens it", "Wsl_SyncEdit", () => WaitForFs(() => Exists("Wsl_SyncCancel"), 5));
        CheckDoes("Cancel leaves it", "Wsl_SyncCancel", () => WaitForGone("Wsl_SyncCancel"));
        CheckDoes("Remove asks first", "Wsl_SyncRemove", () => WaitForFs(() => Exists("Chrome_ConfirmOk"), 5));
        CheckDoes("Once asked, it is forgotten", "Chrome_ConfirmOk", () => WaitForGone("Wsl_SyncSummary", 5));
    }

    private void EnvironmentPanel()
    {
        CheckInvoke("The Environment tab", "Wsl_EnvironmentTab");
        Check("Live and Startup are offered", () => WaitForFs(() => Exists("Wsl_EnvLive"), 20));
        Check("A new shell's variables", () => SelectRadio("Wsl_EnvStartup") && WaitForFs(() => ListCount("Wsl_EnvList") > 0, 20));
        Check("This shell's variables", () => SelectRadio("Wsl_EnvLive") && WaitForFs(() => ListCount("Wsl_EnvList") > 3, 20));
        var all = ListCount("Wsl_EnvList");
        Check("The filter narrows them", () =>
            TypeInto("Wsl_EnvFilter", "PATH") && WaitForFs(() => ListCount("Wsl_EnvList") is > 0 and var shown && shown < all, 5));

        Check("A variable's menu opens it for editing", () => VariableMenu("Wsl_EnvEdit") && WaitForFs(() => Exists("Wsl_EnvEditValue"), 3));
        CheckPresent("Its name", "Wsl_EnvEditName");
        CheckPresent("How far it reaches", "Wsl_EnvEditScope");
        CheckDoes("Cancel closes the editor", "Wsl_EnvEditCancel", () => WaitForGone("Wsl_EnvEditSave"));
        Check("A variable's menu copies it", () => VariableMenu("Wsl_EnvCopy") && NoMenuOpen());

        CheckDoes("＋ opens the editor for a new variable", "Wsl_AddEnvVar", () => WaitForFs(() => Exists("Wsl_EnvEditSave"), 3));
        Check("It takes a name", () => TypeInto("Wsl_EnvEditName", "NEXA_JOURNEY"));
        Check("… and a value", () => TypeInto("Wsl_EnvEditValue", "on"));
        CheckDoes("Save exports it in the running shell", "Wsl_EnvEditSave", () =>
            WaitForGone("Wsl_EnvEditSave") && WaitForName("export NEXA_JOURNEY='on'", 10) is not null);
        Check("The filter clears", () => TypeInto("Wsl_EnvFilter", ""));
    }

    private void RemoteForALongCommand()
    {
        Check("A long command runs in the shell", () => TypeInTerminal("sleep 120", enter: true) && WaitForFs(() => Exists("Wsl_Running"), 10));
        NavigateFileBrowserTo(_windows);
        Check("The chrome holds the shell's remote while it is out of sight", () => WaitForFs(() => FindInAppWindows("Wsl_Remote") is not null, 10));
        CheckPresent("The remote names the command", "Wsl_RemoteShow");
        CheckDoes("Its stop interrupts the command", "Wsl_RemoteStop", () => WaitForFs(() => FindInAppWindows("Wsl_RemoteStop") is null, 10));

        Check("Another long command, out of sight", () => SelectShellTab() && TypeInTerminal("sleep 120", enter: true));
        NavigateFileBrowserTo(_windows);
        CheckDoes("The remote brings the shell back", "Wsl_RemoteShow", () => WaitForFs(() => Exists("Wsl_Terminal") && !Exists("Wsl_Remote"), 10));
        SendCtrlC();
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    /// <summary>What the terminal shows, as UI Automation reads it.</summary>
    private string TerminalText()
        => WaitForId("Wsl_Terminal", 1)?.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault ?? string.Empty;

    /// <summary>Gives the terminal the keyboard and types <paramref name="line"/>, then Enter if asked, as a person does.</summary>
    private bool TypeInTerminal(string line, bool enter)
    {
        if (WaitForId("Wsl_Terminal", 10) is not { } terminal) return false;
        terminal.Click();
        Wait.UntilInputIsProcessed();
        if (!InFront()) return false;
        Keyboard.Type(line);
        if (enter) Keyboard.Type(VirtualKeyShort.RETURN);
        Wait.UntilInputIsProcessed();
        return true;
    }

    private void SendCtrlC()
    {
        if (WaitForId("Wsl_Terminal", 5) is not { } terminal) return;
        terminal.Click();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_C);
        Wait.UntilInputIsProcessed();
    }

    /// <summary>Brings the shell's tab back to the front, by its name.</summary>
    private bool SelectShellTab()
    {
        if (Exists("WslShellView")) return true;
        var tab = WaitForName(_distro, 5);
        if (tab is null) return false;
        tab.Click();
        return WaitForFs(() => Exists("WslShellView"), 10);
    }

    /// <summary>Right-clicks the History entry for <paramref name="entry"/> (the first, by default) and presses <paramref name="itemId"/>.</summary>
    private bool HistoryMenu(string itemId, string? entry = null)
    {
        var row = entry is null ? WaitForId("Wsl_HistoryEntry", 3) : WaitForName(entry, 3);
        if (row is null) return false;
        RightClickAt(CentreOf(row));
        return PickMenuItemById(itemId);
    }

    /// <summary>Right-clicks the first row of the Files panel and presses <paramref name="itemId"/>.</summary>
    private bool FilesMenu(string itemId)
    {
        var row = WaitForId("Wsl_FilesList", 3)?.FindFirstChild(cf => cf.ByControlType(ControlType.ListItem));
        if (row is null) return false;
        RightClickAt(CentreOf(row));
        return PickMenuItemById(itemId);
    }

    /// <summary>Whether the Files panel's row menu offers <paramref name="itemId"/>; the menu is put away again.</summary>
    private bool FilesMenuHas(string itemId)
    {
        var row = WaitForId("Wsl_FilesList", 3)?.FindFirstChild(cf => cf.ByControlType(ControlType.ListItem));
        if (row is null) return false;
        RightClickAt(CentreOf(row));
        var offered = WaitForFs(() => OpenMenuItems().Any(i => i.Properties.AutomationId.ValueOrDefault == itemId), 3);
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        return offered && NoMenuOpen();
    }

    /// <summary>Right-clicks the first listed variable and presses <paramref name="itemId"/> in its menu.</summary>
    private bool VariableMenu(string itemId)
    {
        var row = WaitForId("Wsl_EnvList", 3)?.FindFirstChild(cf => cf.ByControlType(ControlType.ListItem));
        if (row is null) return false;
        RightClickAt(CentreOf(row));
        return PickMenuItemById(itemId);
    }

    private static int Occurrences(string text, string word)
    {
        int count = 0;
        for (int at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + word.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    /// <summary>The first distro <c>wsl.exe</c> lists, or null when it lists none.</summary>
    private static string? FirstDistro()
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe"), "-l -q")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.Unicode,   // wsl.exe lists in UTF-16
        };
        try
        {
            using var process = Process.Start(start)!;
            var listed = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return listed.Split('\n').Select(line => line.Trim('\0', '\r', ' ')).FirstOrDefault(line => line.Length > 0);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;   // no WSL on this machine
        }
    }

    /// <summary>The home folder of <paramref name="distro"/>'s default user, as Linux names it; null when it says none.</summary>
    private static string? HomeOf(string distro)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            ArgumentList = { "-d", distro, "-e", "sh", "-c", "printf %s \"$HOME\"" },
        };
        using var process = Process.Start(start)!;
        var home = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        return home.StartsWith('/') ? home.TrimEnd('/') : null;
    }
}
