using System.Diagnostics;
using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;

using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The program a person manages their repositories in, picked once in Options and opened from a repository: Browse opens the app's own file
/// picker on the program already set, offering programs and nothing else; the one picked there is the setting, and the Git bar of a
/// repository's folder then opens it, handed that folder.
///
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("git-ui")]
public class GitSettingsJourneyTests : OptionsOverlayJourney
{
    /// <summary>The programs in the journey's folder: Windows' own command prompt under names of its own, which stays open until it is closed.</summary>
    private const string First = "first-manager.exe", Picked = "picked-manager.exe";

    private string _repo = string.Empty, _tools = string.Empty;

    [TestMethod]
    [JourneyCovers("config:GitOptions.GitManagerPath")]
    [JourneyCovers("node:win-cux-file-picker")]
    public void The_program_picked_in_Options_is_the_one_the_Git_bar_opens_a_repository_in()
    {
        _repo = TestTemp.CreateSubdirectory("ux-git-").FullName;
        RequiredFixture.CopyInto("git-repo", _repo, "GitUiFixtureTests in Nexaflow.Tests.Features");

        _tools = TestTemp.CreateSubdirectory("ux-git-tools-").FullName;
        foreach (var program in new[] { First, Picked })
            File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.Combine(_tools, program));
        File.WriteAllText(Path.Combine(_tools, "notes.txt"), "not a program");

        try
        {
            RunStep("the program is picked in the app's own file picker", PickedInOptions);
            RunStep("the Git bar opens the repository in it", OpenedFromTheGitBar);
        }
        finally
        {
            foreach (var opened in Opened()) opened.Kill();
        }
        AssertJourney();
    }

    private void PickedInOptions()
    {
        SelectSection(OpenOptions(), "Git", "cfg_GitManagerPath");
        Check("A program is typed as the one to open", () => EnterSetting("cfg_GitManagerPath", Path.Combine(_tools, First)));

        Check("Browse opens the file picker on that program, chosen", () =>
            PressNth("Options_BrowseFile", 0) && WaitForFs(() => FindInAppWindows("FileBrowser_Ok") is { IsEnabled: true }, 10));
        Check("It offers the programs beside it, and nothing that is not one", () =>
            WaitFor(() => InPicker(Picked), 5) is not null && InPicker(First) is not null && InPicker("notes.txt") is null);
        Check("Another picked, and OK, is what the setting reads", () =>
        {
            if (InPicker(Picked) is not { } other) return false;
            other.Click();
            Wait.UntilInputIsProcessed();
            return PressInDialog("FileBrowser_Ok")
                && WaitForFs(() => WaitForId("cfg_GitManagerPath", 1)?.AsTextBox().Text == Path.Combine(_tools, Picked), 5);
        });
        Check("Save keeps it and closes Options", () =>
            PressNth("Options_Save", 0) && WaitForFs(() => WaitForId("Chrome_OptionsPanel", 1) is null, 5));
        if (WaitForId("Chrome_OptionsPanel", 1) is not null) CloseOptions();
    }

    private void OpenedFromTheGitBar()
    {
        NavigateFileBrowserTo(_repo);
        CheckDoes("The Git bar's button opens the program picked", "Git_ManagerButton", () => WaitForFs(() => Opened().Count == 1, 10), 15);
        Check("handed the repository's folder", () =>
            Opened() is [var manager] && CommandLineOf(manager).Contains(_repo, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The picker's row for a file of this name: the picker is a window of its own, with a file list as the page behind it has.</summary>
    private AutomationElement? InPicker(string file)
    {
        var picker = FindInAppWindows("FileBrowser_Ok");
        while (picker is not null && picker.ControlType != ControlType.Window) picker = picker.Parent;
        return picker?.FindFirstDescendant(cf => cf.ByAutomationId("FileListView"))?.FindFirstDescendant(cf => cf.ByName(file));
    }

    private static List<Process> Opened() => [.. Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Picked))];

    /// <summary>What a process was started with, which Windows tells through its management service.</summary>
    private static string CommandLineOf(Process process)
    {
        var asking = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { "-NoProfile", "-Command", $"(Get-CimInstance Win32_Process -Filter 'ProcessId={process.Id}').CommandLine" })
            asking.ArgumentList.Add(argument);
        using var asked = Process.Start(asking)!;
        return asked.StandardOutput.ReadToEnd();
    }
}
