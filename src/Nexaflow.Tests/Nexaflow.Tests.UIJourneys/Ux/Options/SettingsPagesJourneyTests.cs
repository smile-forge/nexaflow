using System.Diagnostics;
using System.IO;
using System.Text.Json;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The settings pages every feature gets without drawing one of its own, and About. A setting of each kind — a choice, a list, a number,
/// a switch, a file — is changed, kept by Save as the file on disk says, and left alone by Cancel; two that rule each other out grey
/// each other. About says which version runs, checks for a newer one, and lists what the app leans on and whose work it carries. Last,
/// Reset Config: declined it keeps everything, and confirmed it wipes the run's folder and starts the app again as on a first run.
/// <para>
/// The reset is real, and safe only because the run keeps its configuration in a folder of its own, which the app it starts inherits.
/// No setting the app ships is a folder drawn this way, so that kind of row is not here.
/// </para>
/// </summary>
[TestClass]
[CoversNode("opt-property-grid")]
public class SettingsPagesJourneyTests : OptionsOverlayJourney
{
    [TestMethod]
    [JourneyCovers("node:opt-property-grid")]
    [JourneyCovers("node:opt-about")]
    public void Settings_are_changed_kept_and_left_alone_and_about_reports_and_resets()
    {
        RunStep("a setting of each kind, changed and saved", SettingsChangedAndSaved);
        RunStep("a setting changed and cancelled", ASettingCancelled);
        RunStep("two settings that rule each other out", SettingsThatRuleEachOtherOut);
        RunStep("About: the version, updates, components and notices", AboutReports);
        RunStep("Reset Config wipes the run's folder and starts afresh", EverythingReset);
        AssertJourney(appEnds: true);   // the reset ends the app the journey launched
    }

    // ── Settings ─────────────────────────────────────────────────────────────

    private void SettingsChangedAndSaved()
    {
        var list = OpenOptions();
        SelectSection(list, "Solver", "cfg_StartMode");
        Check("A list setting takes another of its values", () => ChooseSetting("cfg_StartMode", "Latex"));
        Check("and so does one whose values are plain words", () => ChooseSetting("cfg_DecimalPlaces", "2"));
        Check("A switch is turned off", () => SwitchBeside("Show Palette", false));

        SelectSection(list, "Generation history", "cfg_Pictures");
        Check("A number is typed", () => EnterSetting("cfg_Pictures", "50"));

        SelectSection(list, "Security", "cfg_AllowWindowAccess");
        Check("A setting of a few fixed choices takes another", () => ChooseSetting("cfg_AllowWindowAccess", "No"));

        SelectSection(list, "Git", "cfg_GitManagerPath");
        var tool = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Check("A file's path is typed", () => EnterSetting("cfg_GitManagerPath", tool));

        CheckDoes("Save keeps them and closes Options", "Options_Save", () => WaitForGone("Chrome_OptionsPanel", 5));
        Check("The choice is on disk by its value", () => Kept("solver", "StartMode", "Latex"));
        Check("so is the plain one", () => Kept("solver", "DecimalPlaces", "2"));
        Check("so is the switch", () => Kept("solver", "ShowPalette", "False"));
        Check("so is the number, as a number", () => Kept("generation-history", "Pictures", "50", JsonValueKind.Number));
        Check("so is the fixed choice", () => Kept("security", "AllowWindowAccess", "No"));
        Check("so is the path", () => Kept("git", "GitManagerPath", tool));
    }

    private void ASettingCancelled()
    {
        var list = OpenOptions();
        SelectSection(list, "Solver", "cfg_DecimalPlaces");
        Check("Opened again, the page shows what was saved", () =>
            WaitForId("cfg_DecimalPlaces", 3)?.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Any(text => text.Name == "2") == true);
        Check("Changed once more", () => ChooseSetting("cfg_DecimalPlaces", "4"));
        CancelOptions();
        Check("and cancelled, the saved one stands", () => Kept("solver", "DecimalPlaces", "2"));
    }

    /// <summary>Ollama's two ways of keeping a model loaded, on the workspace's own panel, whose rows are the same: setting either greys
    /// the other until it is unset.</summary>
    private void SettingsThatRuleEachOtherOut()
    {
        const string always = "cfg_KeepWhileRunning", minutes = "cfg_KeepAliveMinutes";
        Check("The workspace's panel opens", () => FromSelectorMenu("Configure workspace") && WaitForId("WorkspacePanel_Close", 10) is not null);
        if (WaitForId("WorkspacePanel_SectionList", 5) is not { } sections) return;
        SelectSection(sections, "Ollama", always);

        Check("Neither set, both can be", () => Offered(always) && Offered(minutes));
        Check("Keeping it while the server runs greys how many minutes", () => SetToggle(always, true) && WaitForFs(() => !Offered(minutes), 3));
        Check("and not keeping it offers them again", () => SetToggle(always, false) && WaitForFs(() => Offered(minutes), 3));
        Check("A number of minutes greys keeping it", () => EnterSetting(minutes, "5") && WaitForFs(() => !Offered(always), 3));

        Check("The panel closes without them", () =>
            PressNth("WorkspacePanel_CloseX", 0) && WaitFor(() => FindInAppWindows("Chrome_ConfirmAlternate"), 5) is not null
            && PressInDialog("Chrome_ConfirmAlternate") && WaitForGone("WorkspacePanel_Close"));
    }

    private bool Offered(string id) => WaitForId(id, 2)?.IsEnabled == true;

    /// <summary>Whether the config named keeps <paramref name="value"/> for this setting on disk, waiting for it to be written.</summary>
    private bool Kept(string config, string setting, string value, JsonValueKind? kind = null) => WaitForFs(() =>
    {
        try
        {
            var folder = Path.Combine(ConfigDir, config);
            if (!Directory.Exists(folder) || Directory.EnumerateFiles(folder, "config_*.json").FirstOrDefault() is not { } file) return false;
            using var saved = JsonDocument.Parse(File.ReadAllText(file));
            return saved.RootElement.TryGetProperty(setting, out var kept)
                && string.Equals(kept.ToString(), value, StringComparison.OrdinalIgnoreCase) && (kind is null || kept.ValueKind == kind);
        }
        catch (IOException) { return false; }     // mid-write: read again
        catch (JsonException) { return false; }
    }, 5);

    // ── About ────────────────────────────────────────────────────────────────

    private void AboutReports()
    {
        var list = OpenOptions();
        SelectSection(list, "About", "About_ComponentsToggle");
        var version = FileVersionInfo.GetVersionInfo(BuiltOutput.App).FileVersion ?? "";
        Check("It says the version that runs", () => PageTexts().Any(text =>
            text.StartsWith("Version ", StringComparison.Ordinal) && text["Version ".Length..] is { Length: > 2 } said && version.StartsWith(said, StringComparison.Ordinal)));
        CheckDoes("Checking for updates comes to an answer", "About_CheckForUpdates", () => WaitForFs(() => PageTexts().Any(text =>
            text is "You have the latest version." or "Couldn't check for updates." || text.EndsWith(" is available.", StringComparison.Ordinal)), 30));

        Expand("About_ComponentsToggle");
        Check("The components it leans on are listed, each with how it stands", () => WaitForFs(() => ComponentStatus("Microsoft Edge WebView2 Runtime") is { Length: > 0 }
            || WaitForId("About_ComponentsList", 1)?.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Any(text => text.Name?.Contains("WebView2") == true) == true, 10));
        CheckDoes("Re-check looks again", "About_Recheck", () => WaitForFs(() =>
            WaitForId("About_ComponentsList", 1)?.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Any(text => text.Name?.Contains("nstalled") == true) == true, 10));

        Expand("About_NoticesToggle");
        Check("The notices of whose work it carries can be read", () => WaitForFs(() =>
            WaitForId("Options_CustomSection", 1)?.FindAllDescendants().Where(element => element.Patterns.Text.IsSupported)
                .Any(element => element.Patterns.Text.Pattern.DocumentRange.GetText(-1).Contains("License", StringComparison.OrdinalIgnoreCase)) == true, 5));
        CancelOptions();
    }

    private List<string> PageTexts() =>
        WaitForId("Options_CustomSection", 2)?.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(text => text.Name ?? "").ToList() ?? [];

    // ── Reset ────────────────────────────────────────────────────────────────

    private void EverythingReset()
    {
        var list = OpenOptions();
        SelectSection(list, "About", "About_ResetConfig");
        Check("Reset Config asks first", () => PressNth("About_ResetConfig", 0) && WaitForId("Chrome_ConfirmCancel", 5) is not null);
        CheckDoes("Declined, everything is kept", "Chrome_ConfirmCancel", () => WaitForGone("Chrome_ConfirmCancel") && Kept("solver", "StartMode", "Latex"));

        var running = RunningApps().Select(app => app.Id).ToHashSet();
        Process? restarted = null;
        try
        {
            Check("Confirmed, the app closes", () =>
            {
                if (!PressNth("About_ResetConfig", 0) || WaitForId("Chrome_ConfirmOk", 5) is not { } ok) return false;
                try { ok.AsButton().Invoke(); }
                catch (System.Runtime.InteropServices.COMException) { }   // the window can go before it answers
                return WaitForFs(() => App.HasExited, 20);
            });
            Check("and starts again", () => WaitForFs(() => (restarted = RunningApps().FirstOrDefault(app => !running.Contains(app.Id))) is not null, 20));
            if (restarted is null) return;

            // By its id: an Application let go of lets go of the process it was given, and the one held here is what ends the app below.
            using var again = Application.Attach(restarted.Id);
            Check("as on a first run, with the setup", () =>
                WaitForFs(() => again.GetAllTopLevelWindows(Automation).Any(window => window.Title == "Nexaflow Setup"), 30));
            Check("What was set is gone", () => !Directory.Exists(Path.Combine(ConfigDir, "solver")));
        }
        finally
        {
            // The app this reset started, which nothing else would end.
            if (restarted is { HasExited: false }) { restarted.Kill(entireProcessTree: true); restarted.WaitForExit(5000); }
        }
    }

    /// <summary>The processes running the build under test — never an installed Nexaflow, which runs from elsewhere.</summary>
    private static List<Process> RunningApps() =>
        Process.GetProcessesByName(Path.GetFileNameWithoutExtension(BuiltOutput.App)).Where(process =>
        {
            try { return string.Equals(process.MainModule?.FileName, Path.GetFullPath(BuiltOutput.App), StringComparison.OrdinalIgnoreCase); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
        }).ToList();
}
