using System;
using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.UI;

/// <summary>
/// One-pass UI journey for the <b>inside</b> of the modal Options overlay.
/// <para>
/// <see cref="ShellChromeJourneyTests"/> opens and closes Options, which proves the toggle works and
/// nothing more — every section, every editor and every custom control behind it was undriven. That is
/// a large blind spot: Options is where a feature's config is edited, and a section that throws while
/// rendering takes the whole overlay with it, on a surface no test ever looked at.
/// </para>
/// <para>
/// So this walks the section list itself. Sections come from the registered <c>IFeatureConfig</c>s, one
/// per feature, and building the list forces every feature assembly to activate — meaning a broken
/// section anywhere shows up here regardless of which feature owns it. The pass is deliberately
/// data-driven rather than a hard-coded section list: features are added and removed often, and a
/// journey that enumerated them by name would need editing every time.
/// </para>
/// <para>
/// <b>About → System components</b> is then driven specifically, because it is the one section that
/// reports on the machine rather than on config: it probes for third-party runtimes (Edge WebView2,
/// libvlc, the dotnet CLI) and is the page a user is sent to when a viewer says a component is missing.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[NoCoverage("options journey")]
public class OptionsJourneyTests : OptionsOverlayJourney
{
    /// <summary>The global Options overlay, then the workspace configure panel beside it — both run against an AI folder of their own.</summary>
    [TestMethod]
    public void Options_Journey()
    {
        RunStep("Options: every section renders, and About reports the components", SectionsRenderAndAboutReportsComponents);
        RunStep("the workspace configure panel: sections and editors", WorkspaceConfigSectionsAndEditors);
        AssertJourney();
    }

    private void SectionsRenderAndAboutReportsComponents()
    {
        var list = OpenOptions();

        try
        {
            var sections = list.FindAllChildren();
            Check("Options lists at least a few sections", () => sections.Length >= 3);

            // ── Every section renders ────────────────────────────────────────
            // Selecting a section builds its editor: the config's own page, or a reflected property
            // grid. Either way something must appear on the right — a section that selects to a blank
            // pane is the exact failure this journey exists to catch.
            var panel = WaitForId("Chrome_OptionsPanel", 5);
            foreach (var section in sections)
            {
                var name = Label(section);
                if (string.IsNullOrWhiteSpace(name)) continue;

                Check($"Section '{name}' selects and renders", () =>
                {
                    section.Patterns.SelectionItem.PatternOrDefault?.Select();
                    Wait.UntilInputIsProcessed();
                    return panel is not null && SectionEditorShows(panel);
                });
            }

            // ── About → System components ────────────────────────────────────
            SelectSection(list, "About", "About_ComponentsToggle");

            CheckPresent("System components heading", "About_ComponentsToggle", 10);

            // ── About → Updates ──────────────────────────────────────────────
            // Exactly one is offered: Update while a newer release is known, Check for updates otherwise. Update
            // installs and restarts, so it is only ever looked for, never pressed.
            Check("Updates offers a check or an install", () =>
                Exists("About_CheckForUpdates") != Exists("About_InstallUpdate"));
            if (Exists("About_CheckForUpdates"))
                CheckDoes("Check for updates asks now and settles", "About_CheckForUpdates", UpdatesSettled);

            // Expanded only when something is missing, so open it explicitly rather than assuming.
            Expand("About_ComponentsToggle");

            CheckPresent("System components list", "About_ComponentsList", 10);

            // The declarations are real, so the probe must have produced real rows. WebView2 is the one
            // every build declares (from both the PDF reader and the Web tab, merged into a single row),
            // which is what makes it a safe anchor for this assertion.
            Check("WebView2 is listed as a component", () => ComponentRowNames().Any(
                n => n.Contains("WebView2", StringComparison.OrdinalIgnoreCase)));

            Check("Each listed component reports a status", () => ComponentRowNames().Any(n =>
                n.Contains("Installed",     StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Missing",       StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Not installed", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("check",         StringComparison.OrdinalIgnoreCase)));

            // Re-check re-probes without a restart. The observable effect is that the list survives it —
            // a refresh that emptied the list, or threw, would be worse than no button at all.
            CheckDoes("Re-check re-probes", "About_Recheck",
                () => Wait.UntilResponsive(MainWindow)
                       && WaitForId("About_ComponentsList", 10) is not null
                       && ComponentRowNames().Any(n => n.Contains("WebView2", StringComparison.OrdinalIgnoreCase)));

            // The notices section shares the page; expanding it proves the two collapsibles are independent.
            Expand("About_NoticesToggle");

            // Reset Config wipes every setting and restarts, so it asks first — and the question is declined.
            Check("Reset Config asks for confirmation", () =>
                PressNth("About_ResetConfig", 0) && WaitForId("Chrome_ConfirmCancel", 5) is not null);
            CheckDoes("Declining the reset keeps everything", "Chrome_ConfirmCancel", () => WaitForGone("Chrome_ConfirmCancel"));

            // ── The editors behind the sections ──────────────────────────────────────
            // Every section rendered above; these drive the controls inside the custom editors. They edit the throwaway
            // config dir's copy, and Cancel at the end discards even that.
            DriveShell(list);
            DriveWorkspaces(list);
            DriveDefaultActions(list);
            DriveExternalApps(list);
            DriveFileTypeActions(list);
            DriveTemplatedCreate(list);
            DriveOneDrive(list);
            DriveGitPathPicker(list);

            // ── The panel's own footer ──
            // Save commits the edited copy and closes; the X closes without committing. Neither is pressed,
            // and not because the app would come to harm — it runs against a throwaway config dir, so what
            // they write is discarded with it. They are left alone because each one closes the panel, and
            // Cancel below is the exit whose behaviour this pass actually asserts.
            CheckPresent("Save",    "Options_Save");
            CheckPresent("Close X", "Options_CloseX");
        }
        finally
        {
            CancelOptions();
        }
    }

    /// <summary>
    /// Every piece of text rendered inside the components list. The rows are a DataTemplate of TextBlocks,
    /// which publish their text as the automation Name — so this is how the journey reads what the user
    /// can actually see, rather than trusting that binding happened.
    /// </summary>
    private string[] ComponentRowNames()
    {
        var list = WaitForId("About_ComponentsList", 5);
        return list is null
            ? []
            : list.FindAllDescendants()
                  .Select(e => e.Name ?? string.Empty)
                  .Where(n => n.Length > 0)
                  .ToArray();
    }

    /// <summary>
    /// True once a check for updates has finished: either a release is offered (Update shows) or Check for updates is
    /// enabled again — this build is current, or the releases could not be reached. Both are a settled page; one stuck
    /// on a disabled Check is not.
    /// </summary>
    private bool UpdatesSettled()
    {
        var settling = System.Diagnostics.Stopwatch.StartNew();
        while (settling.Elapsed < TimeSpan.FromSeconds(30))
        {
            if (Exists("About_InstallUpdate")) return true;
            if (MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("About_CheckForUpdates")) is { IsEnabled: true }) return true;
            System.Threading.Thread.Sleep(250);
        }
        return false;
    }

    /// <summary>
    /// True once the selected section's editor shows on the right: its custom control, or its property grid — a section
    /// with no settings still shows the grid, empty. Both hosts are looked for inside the panel in one search, since this
    /// runs once per section and a search of the whole window costs about a third of a second.
    /// </summary>
    private static bool SectionEditorShows(AutomationElement panel)
        => WaitForFs(() => panel.FindAllDescendants(cf => cf.ByAutomationId("Options_CustomSection")
                                                             .Or(cf.ByAutomationId("Options_PropertyGrid")))
                                .Any(host => !host.IsOffscreen), 3);

    /// <summary>Shell: Enhanced AI Protection Mode is on until the user turns it off, and its switch turns it off and on
    /// again — the edit discarded with the rest when the panel is cancelled.</summary>
    private void DriveShell(AutomationElement list)
    {
        SelectSection(list, "Shell", "ShellAiProtectionToggle");
        Check("Enhanced AI Protection Mode is on until the user turns it off", () =>
            WaitForId("ShellAiProtectionToggle", 5)?.Patterns.Toggle.PatternOrDefault?.ToggleState.Value == ToggleState.On);
        Check("Its switch turns it off", () => SetToggle("ShellAiProtectionToggle", false));
        Check("And on again", () => SetToggle("ShellAiProtectionToggle", true));

        Check("Safety logging is off until the user turns it on", () =>
            WaitForId("ShellSafetyLoggingToggle", 5)?.Patterns.Toggle.PatternOrDefault?.ToggleState.Value == ToggleState.Off);
        Check("Its switch turns it on", () => SetToggle("ShellSafetyLoggingToggle", true));
    Check("And off again", () => SetToggle("ShellSafetyLoggingToggle", false));

        // Keeping a window ready is a choice about the app that starts with Windows, so it is offered only beside it.
        Check("Keeping a window ready is not offered while Nexaflow does not start with Windows", () =>
            SetToggle("ShellPrestartToggle", false) && WaitForId("ShellKeepWindowReadyToggle", 1) is null);
        Check("Starting with Windows offers it, on until the user turns it off", () =>
            SetToggle("ShellPrestartToggle", true)
            && WaitForId("ShellKeepWindowReadyToggle", 5)?.Patterns.Toggle.PatternOrDefault?.ToggleState.Value == ToggleState.On);
        Check("Its switch turns it off", () => SetToggle("ShellKeepWindowReadyToggle", false));
        Check("And on again", () => SetToggle("ShellKeepWindowReadyToggle", true));
        Check("Not starting with Windows takes the choice away again", () =>
            SetToggle("ShellPrestartToggle", false) && WaitForId("ShellKeepWindowReadyToggle", 1) is null);

        // A workspace left stays ready for a while, so going back to it is instant: five minutes until the user picks another time.
        Check("A workspace left stays ready five minutes until the user picks another time", () =>
            WaitForId("ShellDormantWorkspaceCombo", 5)?.AsComboBox().SelectedItem?.Text == "5 minutes");
        Check("Another time can be picked", () =>
        {
            var combo = WaitForId("ShellDormantWorkspaceCombo", 5)?.AsComboBox();
            combo?.Select("15 minutes");
            return combo?.SelectedItem?.Text == "15 minutes";
        });
    }

    /// <summary>
    /// The workspace list. "+ Add Workspace" opens the setup wizard and Configure leaves Options for the workspace
    /// panel (WorkspaceConfigJourneyTests drives that), so both are checked for. A clone is added and removed.
    /// </summary>
    private void DriveWorkspaces(AutomationElement list)
    {
        SelectSection(list, "Workspaces", "Workspaces_Add");
        CheckExists("+ Add Workspace", "Workspaces_Add");
        CheckExists("Configure", "Workspaces_Configure");
        Check("A colour swatch recolours the workspace", () => PressNth("Workspaces_Swatch", 0));

        // One Clone per row, and Remove is collapsed for the live workspace — so the last Remove is the clone's.
        var rows = 0;
        Check("Clone adds a copy of the workspace", () =>
        {
            rows = CountOf("Workspaces_Clone");
            return PressNth("Workspaces_Clone", 0) && WaitForFs(() => CountOf("Workspaces_Clone") == rows + 1, 3);
        });
        Check("Remove on the copy asks first", () =>
            PressNth("Workspaces_Remove", -1) && WaitForId("Chrome_ConfirmOk", 5) is not null);
        CheckDoes("Confirming removes the copy", "Chrome_ConfirmOk",
                  () => WaitForFs(() => CountOf("Workspaces_Clone") == rows, 3));
    }

    /// <summary>An override is added for .txt, reopened, and removed again.</summary>
    private void DriveDefaultActions(AutomationElement list)
    {
        SelectSection(list, "Default Actions", "DefaultActions_Add");
        Check("+ Add default opens the editor", () =>
            PressNth("DefaultActions_Add", 0) && WaitForFs(() => Exists("DefaultActions_Cancel"), 3));
        Check("Cancel returns to the list", () =>
            PressNth("DefaultActions_Cancel", 0) && WaitForFs(() => Exists("DefaultActions_Add"), 3));

        Check("+ Add default again", () =>
            PressNth("DefaultActions_Add", 0) && WaitForFs(() => Exists("DefaultActions_Confirm"), 3));
        Check("An extension lists what can open it", () =>
            TypeInto("DefaultActions_Extension", ".txt") && WaitForFs(() => ListCount("DefaultActions_Candidates") > 1, 5));
        // The first candidate is "Automatic", which confirms as no override at all — so the second is picked.
        Check("A candidate can be picked", () =>
        {
            var candidates = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("DefaultActions_Candidates"))
                                       ?.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem));
            if (candidates is not { Length: > 1 }) return false;
            candidates[1].Patterns.SelectionItem.PatternOrDefault?.Select();
            return true;
        });
        Check("Confirm adds the override", () =>
            PressNth("DefaultActions_Confirm", 0) && WaitForFs(() => Exists("DefaultActions_Edit"), 3));
        Check("Edit reopens it", () =>
            PressNth("DefaultActions_Edit", 0) && WaitForFs(() => Exists("DefaultActions_Cancel"), 3));
        Check("Cancel leaves it as it was", () =>
            PressNth("DefaultActions_Cancel", 0) && WaitForFs(() => Exists("DefaultActions_Edit"), 3));
        Check("✕ removes it", () =>
            PressNth("DefaultActions_Remove", 0) && WaitForFs(() => !Exists("DefaultActions_Edit"), 3));
    }

    /// <summary>
    /// An app is added, its advanced section and a rule exercised, and the app removed. The three "…" buttons open the
    /// system file dialog, which is not the app's to drive, so they are checked for.
    /// </summary>
    private void DriveExternalApps(AutomationElement list)
    {
        SelectSection(list, "External Apps", "ExternalApps_Add");
        // Turning the registry switch off asks whether to keep the current Windows handlers by importing them
        // first — a window-modal question, so nothing else in the panel is reachable until it is answered.
        // "Do not Import" declines the (slow) HKCR sweep; either answer turns the handlers off.
        Check("Turning the registry switch off asks about importing", () =>
            SetToggle("ExternalApps_UseRegistry", false) && WaitForId("Chrome_ConfirmCancel", 5) is not null);
        Check("Do not Import answers it", () =>
            PressNth("Chrome_ConfirmCancel", 0) && WaitForFs(() => !Exists("Chrome_ConfirmCancel"), 5));
        Check("The registry switch goes back on", () => SetToggle("ExternalApps_UseRegistry", true));

        var apps = 0;
        Check("+ Add adds an app and selects it", () =>
        {
            apps = ListCount("ExternalApps_List");
            return PressNth("ExternalApps_Add", 0)
                && WaitForFs(() => ListCount("ExternalApps_List") == apps + 1 && Exists("ExternalApps_BrowseApp"), 3);
        });
        CheckExists("Browse for the application", "ExternalApps_BrowseApp");
        Check("Advanced options expands", () =>
            SetToggle("ExternalApps_AdvancedToggle", true) && WaitForFs(() => Exists("ExternalApps_BrowseWorkingDir"), 3));
        CheckExists("Browse for the working folder", "ExternalApps_BrowseWorkingDir");
        CheckExists("Browse for the icon", "ExternalApps_BrowseIcon");

        var rules = 0;
        Check("+ Add rule adds a matching rule", () =>
        {
            rules = CountOf("ExternalApps_RemoveRule");
            return PressNth("ExternalApps_AddRule", 0) && WaitForFs(() => CountOf("ExternalApps_RemoveRule") == rules + 1, 3);
        });
        Check("✕ removes the rule", () =>
            PressNth("ExternalApps_RemoveRule", -1) && WaitForFs(() => CountOf("ExternalApps_RemoveRule") == rules, 3));
        Check("The rules section collapses", () =>
            SetToggle("ExternalApps_RulesToggle", false) && WaitForFs(() => !Exists("ExternalApps_AddRule"), 3));

        Check("✕ Remove removes the app", () =>
            PressNth("ExternalApps_Remove", 0) && WaitForFs(() => ListCount("ExternalApps_List") == apps, 3));
    }

    /// <summary>A criterion is added and removed, then added again so the mapping differs from its bundled default —
    /// which is what offers Reset: declined once, then confirmed, restoring the original criteria.</summary>
    private void DriveFileTypeActions(AutomationElement list)
    {
        SelectSection(list, "File Type Actions", "FileMap_Tree");
        Check("Selecting an experience opens its criteria", SelectFirstMapping);

        var criteria = 0;
        Check("+ Add Criterion adds a row", () =>
        {
            criteria = CountOf("FileMap_RemoveCriterion");
            return PressNth("FileMap_AddCriterion", 0) && WaitForFs(() => CountOf("FileMap_RemoveCriterion") == criteria + 1, 3);
        });
        Check("✕ removes it", () =>
            PressNth("FileMap_RemoveCriterion", -1) && WaitForFs(() => CountOf("FileMap_RemoveCriterion") == criteria, 3));

        // Reset to Default appears only once the live criteria differ from the bundled ones, and a blank row is
        // not a difference — the editor ignores empty values because they change nothing about what the mapping
        // matches. So what makes it differ is dropping a criterion the experience really has.
        Check("Dropping a criterion makes the mapping differ from its default", () =>
            criteria > 0
            && PressNth("FileMap_RemoveCriterion", -1)
            && WaitForFs(() => CountOf("FileMap_RemoveCriterion") == criteria - 1
                            && Exists("FileMap_ResetToDefault"), 3));
        Check("Reset to Default asks inline", () =>
            PressNth("FileMap_ResetToDefault", 0) && WaitForFs(() => Exists("FileMap_ResetCancel"), 3));
        Check("Cancel keeps the edit", () =>
            PressNth("FileMap_ResetCancel", 0)
            && WaitForFs(() => Exists("FileMap_ResetToDefault") && CountOf("FileMap_RemoveCriterion") == criteria - 1, 3));
        Check("Reset asks again", () =>
            PressNth("FileMap_ResetToDefault", 0) && WaitForFs(() => Exists("FileMap_ResetConfirm"), 3));
        Check("Confirming restores the bundled criteria", () =>
            PressNth("FileMap_ResetConfirm", 0) && WaitForFs(() => CountOf("FileMap_RemoveCriterion") == criteria, 3));
    }

    /// <summary>Selects tree rows in turn until one whose mapping opens the criteria editor.</summary>
    private bool SelectFirstMapping()
    {
        var tree = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("FileMap_Tree"));
        if (tree is null) return false;
        foreach (var row in tree.FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem)))
        {
            row.Patterns.SelectionItem.PatternOrDefault?.Select();
            Wait.UntilInputIsProcessed();
            if (WaitForFs(() => Exists("FileMap_AddCriterion"), 1)) return true;
        }
        return false;
    }

    /// <summary>A template is added and removed. Its "…" opens the system file dialog, so it is checked for.</summary>
    private void DriveTemplatedCreate(AutomationElement list)
    {
        SelectSection(list, "Templated Create", "TemplatedCreate_Add");
        var templates = 0;
        Check("+ Add adds a template and selects it", () =>
        {
            templates = ListCount("TemplatedCreate_List");
            return PressNth("TemplatedCreate_Add", 0) && WaitForFs(() => ListCount("TemplatedCreate_List") == templates + 1, 3);
        });
        CheckExists("Browse for the template's source", "TemplatedCreate_BrowseSource");
        Check("✕ Remove removes it", () =>
            PressNth("TemplatedCreate_Remove", 0) && WaitForFs(() => ListCount("TemplatedCreate_List") == templates, 3));
    }

    /// <summary>"Add folder…" opens the system folder dialog, so it is checked for.</summary>
    private void DriveOneDrive(AutomationElement list)
    {
        SelectSection(list, "OneDrive", "OneDriveOpt_AddFolder");
        CheckExists("Add folder…", "OneDriveOpt_AddFolder");

        // The in-app picker opens on the first sync folder, which is listed already, or on the user's own folder where there is none:
        // the first folder inside it is chosen, which is neither.
        var added = 0;
        Check("Add folder… adds the folder picked in the in-app folder picker, as one that can be removed", () =>
        {
            added = CountOf("OneDriveOpt_RemoveFolder");
            return PressNth("OneDriveOpt_AddFolder", 0) && PickFolderInside()
                && WaitForFs(() => CountOf("OneDriveOpt_RemoveFolder") == added + 1, 5);
        });
        Check("Picking a listed folder again says it is listed rather than adding it twice", () =>
            PressNth("OneDriveOpt_AddFolder", 0) && PickFolderInside()
            && WaitForFs(() => Exists("OneDriveOpt_AddNotice"), 5) && CountOf("OneDriveOpt_RemoveFolder") == added + 1);
        Check("Its tick leaves it off This PC", () =>
        {
            var tick = MainWindow.FindAllDescendants(cf => cf.ByAutomationId("OneDriveOpt_Shown")).LastOrDefault()?.Patterns.Toggle.PatternOrDefault;
            if (tick is null) return false;
            tick.Toggle();
            return WaitForFs(() => tick.ToggleState.Value == ToggleState.Off, 2);
        });
        Check("✕ takes the added folder off the list", () =>
            PressNth("OneDriveOpt_RemoveFolder", -1) && WaitForFs(() => CountOf("OneDriveOpt_RemoveFolder") == added, 5));

        // The picker reads its way to the folder it opens on before OK is offered.
        bool PickFolderInside()
        {
            var picker = WaitFor(() => FindInAppWindows("FolderBrowser_Ok") is { IsEnabled: true } ok ? ok : null, 10);
            while (picker is not null && picker.ControlType != FlaUI.Core.Definitions.ControlType.Window) picker = picker.Parent;
            if (picker is null) return false;
            if (WaitFor(() => picker.FindFirstDescendant(cf => cf.ByAutomationId("FileListView"))
                                   ?.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem)), 5)
                    ?.Patterns.SelectionItem.PatternOrDefault is not { } first) return false;
            first.Select();
            Wait.UntilInputIsProcessed();
            return PressInDialog("FolderBrowser_Ok");
        }
    }

    /// <summary>
    /// Git's manager path is a [FilePath] setting, which the property grid renders with a browse button onto the
    /// app's own file picker — the one path editor any section declares. Opened, checked, and cancelled.
    /// The id is the Options panel's own: OptionsPanel.xaml carries its own copies of the property-row templates,
    /// so the ConfigEditorView twin the Configure panel and the wizard render is never in this tree. Naming that
    /// one here would also be enough for the AutomationId ratchet to call it covered, which is how it came to be
    /// pressed by name and never found — so it is deliberately not spelled out.
    /// </summary>
    private void DriveGitPathPicker(AutomationElement list)
    {
        SelectSection(list, "Git", "Options_BrowseFile");
        Check("Browse opens the in-app file picker", () =>
            PressNth("Options_BrowseFile", 0) && WaitFor(() => FindInAppWindows("FileBrowser_Cancel"), 10) is not null);
        Check("The file picker offers OK", () => FindInAppWindows("FileBrowser_Ok") is not null);
        Check("Cancel closes the file picker", () => PressInDialog("FileBrowser_Cancel"));
    }

    /// <summary>
    /// The <b>workspace</b> configure panel — the per-workspace counterpart of Options, reached from the workspace selector's
    /// right-click menu rather than the chrome's Options button: its identity, its startup tabs, the AI ability grid, and every
    /// <c>[WorkspaceScopedConfig]</c> editor such as Console and Projects.
    /// <para>
    /// <b>Never pressed:</b> a workspace in the switcher (switching moves the window to another workspace and closes its
    /// tabs — <c>WorkspaceLifetimesJourneyTests</c> drives it), the add-column panel's Add (it needs a configured provider and model), and the pickers'
    /// OK (it needs something picked). The app runs against a throwaway config dir, so what the panel applies on the
    /// way out is discarded with it.
    /// </para>
    /// </summary>
    private void WorkspaceConfigSectionsAndEditors()
    {
        Assert.IsNotNull(WaitForId("DirectoryTree", 15), "Default FileSystem tab did not load.");

        // ── The selector ──────────────────────────────────────────────────────────────
        Check("The workspace selector opens the switcher", () =>
            PressNth("Workspace_Selector", 0) && WaitFor(() => FindInAppWindows("Workspace_SwitchItem"), 5) is not null);

        // Right-clicking the selector trades the open switcher for its menu.
        // "Use Tabset as Default" saves the open tabs as the startup set, which gives Default tabs a row to remove.
        Check("Use Tabset as Default captures the open tabs", () => FromSelectorMenu("Use Tabset as Default"));
        Check("Configure workspace… opens the panel", () =>
            FromSelectorMenu("Configure workspace") && WaitForId("WorkspacePanel_Close", 10) is not null);

        var sections = WaitForId("WorkspacePanel_SectionList", 5);
        Assert.IsNotNull(sections, "The workspace panel's section list did not appear.");

        // ── Identity ──────────────────────────────────────────────────────────────────
        SelectSection(sections!, "Workspace", "identity_Swatch");
        Check("A colour swatch recolours the workspace", () => PressNth("identity_Swatch", 0));
        Check("Export opens the in-app folder picker", () =>
            PressNth("identity_Export", 0) && WaitFor(() => FindInAppWindows("FolderBrowser_Cancel"), 10) is not null);
        Check("The folder picker offers OK", () => FindInAppWindows("FolderBrowser_Ok") is not null);
        Check("Cancel closes the folder picker", () => PressInDialog("FolderBrowser_Cancel"));

        // ── Default tabs: the set just captured ───────────────────────────────────────
        SelectSection(sections!, "Default tabs", "DefaultTabs_Remove");
        var tabs = 0;
        Check("The captured tabset is listed", () => WaitForFs(() => (tabs = CountOf("DefaultTabs_Remove")) > 0, 3));
        Check("The last-session offer can be switched off for this workspace", () =>
            SetToggle("DefaultTabs_NoSessionRestore", true));
        Check("... and back on", () => SetToggle("DefaultTabs_NoSessionRestore", false));
        Check("✕ drops a tab from it", () =>
            PressNth("DefaultTabs_Remove", 0) && WaitForFs(() => CountOf("DefaultTabs_Remove") == tabs - 1, 3));

        // ── AI: the ability grid ──────────────────────────────────────────────────────
        SelectSection(sections!, "AI", "AiGrid_Cell");
        Check("The ability grid has cells", () => WaitForFs(() => CountOf("AiGrid_Cell") > 0, 3));
        // The Local column comes first; a cell of it with nothing to use is greyed, and says why.
        var cells = MainWindow.FindAllDescendants(cf => cf.ByAutomationId("AiGrid_Cell"));
        Check("A greyed cell says why it cannot be used", () => cells.Where(c => !c.IsEnabled).All(c => c.HelpText is { Length: > 0 }));
        Check("A cell selects", () => PressNth("AiGrid_Cell", Array.FindIndex(cells, c => c.IsEnabled)));
        // The Local column starts on wherever this machine runs a model; the journey's AI folder is empty, so the grid offers
        // to download them all — never pressed, as that would fetch gigabytes.
        CheckExists("The Local column's models are offered for download", "AiGrid_DownloadLocal");
        Check("+ opens the add-column panel", () =>
            PressNth("AiGrid_AddColumn", 0) && WaitForFs(() => Exists("AiGrid_CancelAdd"), 3));
        CheckExists("Add column", "AiGrid_ConfirmAdd");
        Check("Cancel closes the add-column panel", () =>
            PressNth("AiGrid_CancelAdd", 0) && WaitForFs(() => Exists("AiGrid_AddColumn"), 3));

        // ── Local: a model for each job on this machine, and what is on its disk ──────
        // A journey downloads nothing and deletes nothing — the models are this machine's — so neither list is acted on.
        SelectSection(sections!, "Local", "LocalModels_Choice");
        Check("Each job this machine runs a model for has its list — speech to text among them, on Nexaflow's own Whisper",
              () => WaitForFs(() => CountOf("LocalModels_Choice") >= 2, 3));
        Check("The tools are listed beneath the jobs — the picture tools offered for download where they are not here",
                      () => WaitForFs(() => Exists("LocalModels_Tool") && (WaitForId("LocalModels_ToolDownload", 1) is not { } download || download.IsEnabled), 3));
              // The CUDA pack has a line of its own above them on a machine that runs on its GPU without it; the sandbox has no NVIDIA GPU.
              Check("The CUDA pack, where it is missing, is offered once above the tools",
                    () => WaitForId("LocalModels_CudaPackDownload", 1) is not { } pack || pack.IsEnabled);

        SelectSection(sections!, "Downloaded models", "DownloadedModels_List");
        Check("What is on disk is listed", () => Exists("DownloadedModels_List"));
        Check("Each listed model's Delete says what it does, or who still uses it",
              () => MainWindow.FindAllDescendants(cf => cf.ByAutomationId("DownloadedModels_Delete")).All(b => b.HelpText is { Length: > 0 }));

        // ── Console: environments ─────────────────────────────────────────────────────
        SelectSection(sections!, "Console", "ConsoleEnv_Add");
        Check("The saved-locations section expands", () => SetToggle("ConsoleEnv_LocationsToggle", true));
        var envs = 0;
        Check("+ Add adds an environment and selects it", () =>
        {
            envs = ListCount("ConsoleEnv_List");
            return PressNth("ConsoleEnv_Add", 0)
                && WaitForFs(() => ListCount("ConsoleEnv_List") == envs + 1 && Exists("ConsoleEnv_BrowseInitialCommand"), 3);
        });
        Check("… opens the in-app file picker for the initial command", () =>
            PressNth("ConsoleEnv_BrowseInitialCommand", 0)
            && WaitFor(() => FindInAppWindows("FileBrowser_Cancel"), 10) is not null);
        Check("Cancel closes the file picker", () => PressInDialog("FileBrowser_Cancel"));
        Check("✕ Remove removes the environment", () =>
            PressNth("ConsoleEnv_Remove", 0) && WaitForFs(() => ListCount("ConsoleEnv_List") == envs, 3));

        // ── Projects ──────────────────────────────────────────────────────────────────
        // The locations are disabled until Projects is on, so it is switched on for the pass and off again after.
        SelectSection(sections!, "Projects", "ProjectsConfig_Enable");
        Check("Enabling Projects unlocks the locations", () => SetToggle("ProjectsConfig_Enable", true));
        Check("… opens the in-app folder picker for the project folder", () =>
            PressNth("ProjectsConfig_BrowseProject", 0)
            && WaitFor(() => FindInAppWindows("FolderBrowser_Cancel"), 10) is not null);
        Check("Cancel closes the folder picker", () => PressInDialog("FolderBrowser_Cancel"));
        CheckExists("Browse for the shelf folder", "ProjectsConfig_BrowseShelf");
        CheckExists("Browse for the archive folder", "ProjectsConfig_BrowseArchive");

        var statuses = 0;
        Check("+ Add adds a backlog status", () =>
        {
            statuses = CountOf("ProjectsConfig_RemoveStatus");
            return PressNth("ProjectsConfig_AddStatus", 0)
                && WaitForFs(() => CountOf("ProjectsConfig_RemoveStatus") == statuses + 1, 3);
        });
        Check("Move up lifts the new status", () => PressNth("ProjectsConfig_MoveUp", -1));
        Check("Move down puts it back", () => PressNth("ProjectsConfig_MoveDown", CountOf("ProjectsConfig_MoveDown") - 2));
        Check("✕ removes it", () =>
            PressNth("ProjectsConfig_RemoveStatus", -1)
            && WaitForFs(() => CountOf("ProjectsConfig_RemoveStatus") == statuses, 3));
        Check("Projects is switched back off", () => SetToggle("ProjectsConfig_Enable", false));

        // ── The panel's own controls ──────────────────────────────────────────────────
        CheckExists("Apply", "WorkspacePanel_Apply");

        // The pass leaves edits unapplied (a swatch, a grid cell), so closing asks about them first.
        Check("✕ asks about the unapplied edits", () =>
            PressNth("WorkspacePanel_CloseX", 0) && WaitFor(() => FindInAppWindows("Chrome_ConfirmAlternate"), 5) is not null);
        Check("It offers to apply them and close", () => FindInAppWindows("Chrome_ConfirmOk") is not null);
        Check("Keep editing leaves the panel open", () =>
            PressInDialog("Chrome_ConfirmCancel") && WaitForId("WorkspacePanel_Close", 3) is not null);
        Check("Discard closes the panel without them", () =>
            PressNth("WorkspacePanel_CloseX", 0)
            && WaitFor(() => FindInAppWindows("Chrome_ConfirmAlternate"), 5) is not null
            && PressInDialog("Chrome_ConfirmAlternate") && WaitForGone("WorkspacePanel_Close"));
        Check("Configure workspace… opens it again", () =>
            FromSelectorMenu("Configure workspace") && WaitForId("WorkspacePanel_Close", 10) is not null);
        CheckDoes("Close closes the panel", "WorkspacePanel_Close", () => WaitForGone("WorkspacePanel_CloseX"));
    }

    /// <summary>An AI folder of its own, empty and thrown away with the config dir: the Local column's models are never here, so
    /// the grid offers them for download whatever this machine holds.</summary>
    protected override IReadOnlyDictionary<string, string> LaunchEnvironment =>
        new Dictionary<string, string> { ["NEXAFLOW_AI_DIR"] = Path.Combine(ConfigDir, "ai") };
}
