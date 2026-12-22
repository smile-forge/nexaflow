using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The shell's own areas do what they are for, end to end, each step checked by what it left on screen or on disk.
/// <list type="bullet">
/// <item>Tabs and panes: pages opened from the AI bar's slash, a tab brought to the front by a click and closed by its ✕; from a tab's
/// menu, a pane split off and closed again with every tab kept, the others closed, and a page opened in a window of its own.</item>
/// <item>Breadcrumbs, prompts and messages, in a folder of the journey's own: a crumb steps up within the tab, and its menu copies the
/// path, pasted into the AI bar and cleared from it; the bar's dot says how the assistant stands, and what a symbol typed hands the line
/// to; a rename asked for in the shell's prompt renames the file, and one Windows refuses is told as an error toast; a copy pasted beside
/// itself is announced, counted on the Messages badge, listed in the inbox and dismissed from it; a delete asked about is confirmed and
/// the file is gone; '>' with a path takes the file pane there; and the ▾ after a crumb lists the folders beside it, one picked gone to.</item>
/// <item>The window's own chrome: Documents from the ribbon and Downloads from the slash open the file pane there; pages opened past
/// the strip's width are listed behind •••, where one picked comes to the front; a deep folder's crumbs are shortened to fit, the folder
/// itself named whole; and the caption's buttons minimise, maximise and restore the window.</item>
/// <item>The help pane: opened beside the page, searched there and across every help page, listed whole; a locate: link lassoes the
/// control it names and a click takes the lasso down; F1 points it back at the page in use, and closes it.</item>
/// <item>Options and the ribbon: a path that is not there makes Options refuse to save until it is one that is; a ribbon button's icon
/// is changed from the picker its menu opens, searched for and kept with the workspace's ribbon. The inbox names the workspace a message
/// was raised in.</item>
/// <item>A workspace added from Options appears in the list, and is removed again so the launch is left as it was found.</item>
/// <item>The theme changed in Options draws the window light, and changed back, dark again.</item>
/// <item>The language changed in Options restarts the window in it, and changed back, in English again.</item>
/// </list>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("core-ux")]
public class ShellJourneyTests : OptionsOverlayJourney
{
    [TestMethod]
    [JourneyCovers("node:aibar-slash-palette")]
    [JourneyCovers("node:chrome-tab-activate")]
    [JourneyCovers("node:chrome-tab-close")]
    [JourneyCovers("node:chrome-tab-context-menu")]
    [JourneyCovers("node:dual-pane")]
    [JourneyCovers("node:win-cux-open-in-new-window")]
    [JourneyCovers("node:chrome-breadcrumb-navigate")]
    [JourneyCovers("node:chrome-breadcrumb-copy-path")]
    [JourneyCovers("node:aibar-clear")]
    [JourneyCovers("node:aibar-send")]
    [JourneyCovers("node:chrome-prompt-input")]
    [JourneyCovers("node:chrome-prompt-confirm")]
    [JourneyCovers("node:chrome-show-error")]
    [JourneyCovers("node:chrome-toast")]
    [JourneyCovers("node:chrome-show-notification")]
    [JourneyCovers("node:chrome-messages-button")]
    [JourneyCovers("node:chrome-notifications-panel")]
    [JourneyCovers("node:add-workspace")]
    [JourneyCovers("node:opt-section-workspaces")]
    [JourneyCovers("node:winfs-named-folders")]
    [JourneyCovers("node:chrome-tab-overflow")]
    [JourneyCovers("node:chrome-breadcrumb-display")]
    [JourneyCovers("node:chrome-titlebar")]
    [JourneyCovers("node:chrome-topbar")]
    [JourneyCovers("node:opt-save-validate")]
    [JourneyCovers("node:ribbon-icon-picker")]
    [JourneyCovers("node:messages-workspace-tag")]
    [JourneyCovers("node:languages-switch")]
    [JourneyCovers("node:chrome-breadcrumb-dropdown")]
    [JourneyCovers("node:aibar-status-dot")]
    [JourneyCovers("node:opt-section-shell")]
    [CoversNode("help-ui")]
    [JourneyCovers("node:help-locate")]
    public void The_shell_opens_arranges_and_closes_pages_answers_its_prompts_tells_its_messages_and_adds_a_workspace()
    {
        RunStep("tabs and panes", TabsAndPanes);
        RunStep("breadcrumbs, prompts and messages", BreadcrumbsPromptsAndMessages);
        RunStep("the window's own chrome: named folders, a crowded strip, a deep crumb trail and the caption", WindowChrome);
        RunStep("the help pane opens beside the page, searches, points at a control and closes", HelpPane);
        RunStep("Options refuses a path that is not there, and a ribbon button takes an icon from the picker", OptionsAndTheRibbon);
        RunStep("a workspace added and removed", AWorkspaceAddedAndRemoved);
        RunStep("the theme changed, and changed back", TheThemeChanged);
        RunStep("the language changed restarts the window in it, and changed back", TheLanguageChanged);
        AssertJourney();
    }

    // ── Tabs and panes ────────────────────────────────────────────────────────

    private void TabsAndPanes()
    {
        var before = Tabs().Count;
        Check("'/Processes' in the AI bar opens the Processes page in front", () =>
            AskTheAiBar("/Processes") && WaitForFs(() => FrontTabId() == "TabItem_Processes", 10));
        Check("'/Solver' opens the Solver beside it", () =>
            AskTheAiBar("/Solver") && WaitForFs(() => FrontTabId() == "TabItem_Solver", 10) && Tabs().Count == before + 2);

        Check("Clicking a tab brings it to the front", () =>
            Tab("TabItem_FileSystem") is { } files && Click(files) && WaitForFs(() => FrontTabId() == "TabItem_FileSystem", 5));
        Check("A tab's ✕ closes it, and only it", () =>
            WaitForId("CloseTab_Solver", 5) is { } close && Invoke(close)
            && WaitForFs(() => Tab("TabItem_Solver") is null && Tabs().Count == before + 1, 5));

        Check("'Split right' from a tab's menu moves it into a pane of its own, on the right", () =>
            FromTabMenu("TabItem_Processes", "Split right")
            && WaitForFs(() => CountOf("TabStrip") == 2, 5)
            && Tab("TabItem_Processes") is { } moved && Tab("TabItem_FileSystem") is { } stayed
            && moved.BoundingRectangle.Left > stayed.BoundingRectangle.Left);
        Check("'Close pane' folds it back, every tab kept", () =>
            FromTabMenu("TabItem_Processes", "Close pane")
            && WaitForFs(() => CountOf("TabStrip") == 1 && Tabs().Count == before + 1, 5));

        Check("'Open in New Window' opens the page in a window of its own", () =>
            FromTabMenu("TabItem_Processes", "Open in New Window")
            && WaitForFs(() => OtherWindowHolding("TabItem_Processes") is not null, 10));
        Check("Closing that window leaves this one", () =>
            OtherWindowHolding("TabItem_Processes") is { } other && other.FindFirstDescendant(cf => cf.ByAutomationId("Chrome_Close")) is { } close
            && Invoke(close) && WaitForFs(() => OtherWindowHolding("TabItem_Processes") is null && !App.HasExited, 10));

        Check("'/Processes' again, then 'Close except this' on the file pane leaves it alone", () =>
            AskTheAiBar("/Processes") && WaitForFs(() => Tab("TabItem_Processes") is not null, 10)
            && FromTabMenu("TabItem_FileSystem", "Close except this")
            && WaitForFs(() => Tabs().Count == 1 && FrontTabId() == "TabItem_FileSystem", 5));
    }

    // ── Breadcrumbs, prompts and messages ────────────────────────────────────

    private void BreadcrumbsPromptsAndMessages()
    {
        var folder = TestTemp.CreateSubdirectory("ux-shell-").FullName;
        var name = Path.GetFileName(folder);
        var sub = Directory.CreateDirectory(Path.Combine(folder, "sub")).FullName;
        File.WriteAllText(Path.Combine(folder, "note.txt"), "a note");

        // Breadcrumbs.
        NavigateFileBrowserTo(sub);
        // A crumb is drawn shortened to fit the bar, so the folder's crumb is found by where it stands: the one before 'sub'.
        Check("The folder's crumb steps up to it, in the same tab", () =>
        WaitForFs(() => LastCrumb() == "sub", 5) && ParentCrumb() is { } up && Click(up)
        && WaitForFs(() => Names(LastCrumb(), name) && FrontTabId() == "TabItem_FileSystem", 5)
            && FindInFileList("sub", 5) is not null);
        Check("The crumb's menu copies the folder's path: pasted into the AI bar, it reads the path", () =>
        LastCrumbButton() is { } crumb && RightClick(crumb) && PickMenuItemById("Breadcrumb_CopyPath")
            && WaitForId("AiInputBox", 5) is { } box && Click(box)
            && Pasted() && WaitForFs(() => box.AsTextBox().Text == folder, 5));
        CheckDoes("The AI bar's ⊗ empties it", "AiBar_Clear", () =>
            WaitForFs(() => WaitForId("AiInputBox", 1)?.AsTextBox().Text.Length == 0, 3));

        // The dot says what will answer: the assistant as it stands, or what a symbol typed first hands the line to.
        var idle = DotSays();
        Check("The AI bar's dot says how the assistant stands", () => idle.Length > 0 && !idle.StartsWith("Handler", StringComparison.Ordinal));
        Check("'>' typed, it says '>' is what will answer", () =>
            WaitForId("AiInputBox", 3) is { } box && SetText(box, ">C:") && WaitForFs(() => DotSays() == "Handler: >", 5));
        CheckDoes("and emptied, how the assistant stands again", "AiBar_Clear", () => WaitForFs(() => DotSays() == idle, 5));

        // The shell's prompt, asked by Rename.
        var note = Path.Combine(folder, "note.txt");
        var renamed = Path.Combine(folder, "renamed.txt");
        Check("Rename asks for the new name in the shell's prompt, and the file is renamed", () =>
            Pick("note.txt") && WaitForId("RenameFile", 5) is { } rename && Invoke(rename)
            && WaitForId("ShellPromptBox", 5) is { } prompt && SetText(prompt, "renamed.txt")
            && WaitForId("ShellPromptOk", 3) is { } ok && Invoke(ok)
            && WaitForFs(() => File.Exists(renamed) && !File.Exists(note), 10));

        // An error, told as a toast and kept in the inbox.
        Check("A name Windows refuses is told as an error toast, and the file is left as it was", () =>
            Pick("renamed.txt") && WaitForId("RenameFile", 5) is { } rename && Invoke(rename)
            && WaitForId("ShellPromptBox", 5) is { } prompt && SetText(prompt, "a<b")
            && WaitForId("ShellPromptOk", 3) is { } ok && Invoke(ok)
            && WaitForFs(() => ToastSays("Could not rename"), 5) && File.Exists(renamed));
        CheckDoes("The toast's ✕ puts it away", "Toast_Dismiss", () => WaitForGone("Toast_Dismiss", 3));

        // A notification, counted on the badge and listed in the inbox.
        Check("A copy pasted beside itself is made, and announced", () =>
            Pick("renamed.txt") && Chord(VirtualKeyShort.KEY_C) && Chord(VirtualKeyShort.KEY_V)
            && WaitForFs(() => Directory.GetFiles(folder).Length == 2, 15)
            && WaitForFs(() => ToastSays("done"), 10));
        Check("The Messages badge counts what has not been read", () => WaitForFs(() => Badge() >= 1, 5));
        int rows = 0;
        CheckDoes("Messages opens the inbox, listing what was told", "NotificationsButton", () =>
            WaitForFs(() => (rows = CountOf("Notif_Dismiss")) >= 2, 5));
        // The tag heads its message's row, level with the row's ✕: the panel's own element shows UI Automation none of its rows, so they are
        // found from the window, and the name is known for a message's by standing on a ✕'s line.
        Check("A message the workspace raised names the workspace", () => WaitForFs(() =>
        {
            var rows = MainWindow.FindAllDescendants(cf => cf.ByAutomationId("Notif_Dismiss")).Select(dismiss => dismiss.BoundingRectangle).ToList();
            return MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Text).And(cf.ByName(WorkspaceName())))
                             .Any(tag => rows.Any(row => tag.BoundingRectangle.Top < row.Bottom && tag.BoundingRectangle.Bottom > row.Top));
        }, 5));
        Check("Opening it marks them read: the badge goes", () => WaitForFs(() => Badge() == 0, 5));
        // A transient message leaves the inbox on its own, so a count is no measure: the message dismissed is looked for by what it says.
        Check("A message's ✕ takes that message out of the inbox", () =>
            WaitFor(() => MainWindow.FindAllDescendants(cf => cf.ByAutomationId("Notif_Dismiss")).FirstOrDefault(), 3) is { } dismiss
            && RowWords(dismiss) is { Length: > 0 } words && Invoke(dismiss)
            && WaitForFs(() => !MainWindow.FindAllDescendants(cf => cf.ByAutomationId("Notif_Dismiss")).Any(other => RowWords(other) == words), 5));
        Check("Esc closes the inbox", () => { PressKey(VirtualKeyShort.ESCAPE); return WaitForGone("Notif_Dismiss", 3); });

        // The shell's confirmation, asked by Delete.
        Check("Delete asks first, and once confirmed the file is gone", () =>
            Pick("renamed.txt") && WaitForId("DeleteFile", 5) is { } delete && Invoke(delete)
            && WaitForId("Chrome_ConfirmOk", 5) is { } ok && Invoke(ok)
            && WaitForFs(() => !File.Exists(renamed), 10));

        // '>' and a path, sent from the AI bar.
        Check("'>' and a folder, sent from the AI bar, take the file pane there", () =>
            AskTheAiBar(">" + sub) && WaitForFs(() => LastCrumb() == "sub", 10));

        // What is beside a folder is read as its ▾ is opened, so a folder made since the pane came here is listed.
        Directory.CreateDirectory(Path.Combine(folder, "beside"));
        Check("The ▾ after the folder's crumb lists the folders beside it, itself among them", () =>
            PressNth("Breadcrumb_Siblings", -1) && WaitFor(() => Sibling("beside"), 5) is not null && Sibling("sub") is not null);
        Check("The one picked is gone to, in the same tab", () =>
            Sibling("beside") is { } beside && Click(beside)
            && WaitForFs(() => LastCrumb() == "beside" && FrontTabId() == "TabItem_FileSystem" && Sibling("beside") is null, 5));
    }

    // ── The window's own chrome ──────────────────────────────────────────────

    private void WindowChrome()
    {
        // The folders Windows keeps for the person, ready-made as pages.
        Check("Documents on the ribbon opens the file pane in the Documents folder", () =>
            WaitForId("Ribbon_Documents", 5) is { } documents && Invoke(documents)
            && WaitForFs(() => FrontTabId() == "TabItem_FileSystem" && LastCrumb() == "Documents", 10));
        Check("'/Downloads' in the AI bar opens it in the Downloads folder", () =>
            AskTheAiBar("/Downloads") && WaitForFs(() => FrontTabId() == "TabItem_FileSystem" && LastCrumb() == "Downloads", 10));

        // A folder deeper than the bar is wide: the parts between are shortened, the folder itself is named whole.
        var deep = TestTemp.CreateSubdirectory("ux-shell-deep-").FullName;
        for (var level = 1; level <= 6; level++) deep = Directory.CreateDirectory(Path.Combine(deep, $"a-folder-named-at-length-to-fill-the-bar-{level}")).FullName;
        NavigateFileBrowserTo(deep);
        var parts = deep.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Length;
        Check("A deep folder's crumbs are shortened to fit the bar, the folder itself named whole", () =>
            WaitForFs(() => LastCrumb() == Path.GetFileName(deep)
                            && (CrumbButtons().Count < parts || CrumbButtons().Any(crumb => crumb.Name?.Contains('…') == true)), 5));

        // More pages than the strip has room for: the rest wait behind •••.
        Check("Pages opened past the strip's width put the rest behind •••", () =>
        {
            foreach (var page in new[] { "/Processes", "/Solver", "/Scratchpad", "/Pictures", "/Music", "/Videos", "/Desktop", "/Projects", "/Documents" })
            {
                if (Exists("Chrome_TabOverflow")) break;
                var front = FrontTabId();
                var count = Tabs().Count;
                AskTheAiBar(page);
                WaitForFs(() => Exists("Chrome_TabOverflow") || Tabs().Count > count || FrontTabId() != front, 10);
            }
            return WaitForFs(() => Exists("Chrome_TabOverflow"), 5);
        });
        Check("••• lists the tabs it hides, and the one picked comes to the front", () =>
        {
            if (WaitForId("Chrome_TabOverflow", 3) is not { } more || !Invoke(more)) return false;
            if (WaitFor(HiddenTab, 5) is not { } hidden) return false;
            var kind  = hidden.Properties.AutomationId.Value["TabOverflow_".Length..];
            var title = hidden.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text))?.Name;
            return Invoke(hidden) && WaitForFs(() =>
                FrontTabId() == "TabItem_" + kind
                && Tabs().FirstOrDefault(tab => tab.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true)
                         ?.FindFirstDescendant(cf => cf.ByName(title ?? string.Empty)) is not null, 5);
        });

        // The caption: minimise, then back; maximise, then restore.
        Check("Minimise puts the window away", () =>
            WaitForId("Chrome_Minimize", 3) is { } minimise && Invoke(minimise) && WaitForFs(() => WindowIs(WindowVisualState.Minimized), 5));
        Check("and it comes back as it was", () =>
        {
            MainWindow.Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Normal);
            MainWindow.SetForeground();
            return WaitForFs(() => WindowIs(WindowVisualState.Normal), 5);
        });
        Check("Maximise fills the screen", () =>
            WaitForId("Chrome_MaximizeRestore", 3) is { } maximise && Invoke(maximise) && WaitForFs(() => WindowIs(WindowVisualState.Maximized), 5));
        Check("and the same button restores it", () =>
            WaitForId("Chrome_MaximizeRestore", 3) is { } restore && Invoke(restore) && WaitForFs(() => WindowIs(WindowVisualState.Normal), 5));
    }

    /// <summary>A tab ••• lists, in the popup it opens: a window of its own.</summary>
    private AutomationElement? HiddenTab() =>
        App.GetAllTopLevelWindows(Automation)
           .SelectMany(window => window.FindAllDescendants(cf => cf.ByControlType(ControlType.Button)))
           .FirstOrDefault(button => button.Properties.AutomationId.ValueOrDefault?.StartsWith("TabOverflow_", StringComparison.Ordinal) == true);

    private bool WindowIs(WindowVisualState state) =>
        MainWindow.Patterns.Window.PatternOrDefault?.WindowVisualState.ValueOrDefault == state;

    // ── Options and the ribbon ───────────────────────────────────────────────

    private void OptionsAndTheRibbon()
    {
        OpenOptions();
        Check("Git's section opens", () => Section("Git", "cfg_GitManagerPath"));
        Check("Save is offered while every section is valid", () => WaitForId("Options_Save", 3)?.IsEnabled == true);
        Check("A path that is not there makes the section invalid, and Save is refused", () =>
            EnterSetting("cfg_GitManagerPath", @"C:\no\such\folder\git-manager.exe") && WaitForFs(() => WaitForId("Options_Save", 1)?.IsEnabled == false, 3));
        Check("One that is there makes it valid again, and Save is offered", () =>
            EnterSetting("cfg_GitManagerPath", Path.Combine(Environment.SystemDirectory, "cmd.exe")) && WaitForFs(() => WaitForId("Options_Save", 1)?.IsEnabled == true, 3));
        CancelOptions();

        var ribbon = Path.Combine(ConfigDir, "Contexts", "Default", "ribbon.json");
        Check("A ribbon button's menu opens the icon picker, which finds icons by name", () =>
            WaitForId("Ribbon_Music", 5) is { } music && RightClick(music) && PickMenuItem("Change icon")
            && WaitFor(() => FindInAppWindows("RibbonQuick_Icons_Search"), 5) is { } search && SetText(search, "home")
            && WaitFor(() => FindInAppWindows("RibbonQuick_Icons_Icon_FluentRegular_home"), 5) is not null);
        Check("The icon picked is the button's, kept with the workspace's ribbon", () =>
            FindInAppWindows("RibbonQuick_Icons_Icon_FluentRegular_home") is { } home && Invoke(home)
            && WaitForFs(() => MusicIcon(ribbon)?.Contains("home", StringComparison.OrdinalIgnoreCase) == true, 10));
    }

    /// <summary>The icon the workspace's saved ribbon gives its Music button, or null while it says nothing of one.</summary>
    private static string? MusicIcon(string ribbon)
    {
        try
        {
            if (!File.Exists(ribbon)) return null;
            return System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(ribbon)) is { } saved
                ? Entries(saved).Where(entry => entry.AsObject().Any(field => field.Value?.GetValueKind() == System.Text.Json.JsonValueKind.String
                                                                           && field.Value.GetValue<string>() == "Music"))
                                .Select(entry => entry["Icon"]?.ToJsonString() ?? entry["icon"]?.ToJsonString())
                                .FirstOrDefault(icon => icon is not null)
                : null;
        }
        catch (IOException) { return null; }   // mid-write: read again
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>Every object in a saved ribbon, however its entries are nested.</summary>
    private static IEnumerable<System.Text.Json.Nodes.JsonNode> Entries(System.Text.Json.Nodes.JsonNode node) => node switch
    {
        System.Text.Json.Nodes.JsonObject obj => [obj, .. obj.Select(field => field.Value).OfType<System.Text.Json.Nodes.JsonNode>().SelectMany(Entries)],
        System.Text.Json.Nodes.JsonArray list => list.OfType<System.Text.Json.Nodes.JsonNode>().SelectMany(Entries),
        _ => [],
    };

    // ── The theme ────────────────────────────────────────────────────────────

    /// <summary>A theme is what the window looks like, so it is read off the screen: how bright the window is, dark as launched, light
    /// once Light is saved, and dark again as the launch was found.</summary>
    private void TheThemeChanged()
    {
        var dark = WindowBrightness();
        Check("Light, chosen and saved, draws the window light", () => ThemeSaved("Light") && WaitForFs(() => WindowBrightness() > dark + 0.4, 10));
        Check("Dark, chosen and saved, draws it dark again", () => ThemeSaved("Dark") && WaitForFs(() => Math.Abs(WindowBrightness() - dark) < 0.1, 10));
    }

    /// <summary>The theme named chosen on Options' Shell page and saved, and Options closed on it.</summary>
    private bool ThemeSaved(string theme)
    {
        OpenOptions();
        return Section("Shell", "ShellThemeCombo") && ChooseSetting("ShellThemeCombo", theme)
            && PressNth("Options_Save", 0) && WaitForFs(() => WaitForId("Chrome_OptionsPanel", 1) is null, 5);
    }

    /// <summary>How bright the window is as drawn, 0 black to 1 white: the average of points spread evenly over it.</summary>
    private double WindowBrightness()
    {
        const int Across = 40;
        using var shown = FlaUI.Core.Capturing.Capture.Rectangle(MainWindow.BoundingRectangle);
        var picture = shown.Bitmap;
        return Enumerable.Range(0, Across * Across)
                         .Average(at => picture.GetPixel((at % Across * 2 + 1) * picture.Width / (Across * 2), (at / Across * 2 + 1) * picture.Height / (Across * 2)).GetBrightness());
    }

    /// <summary>
    /// The workspace the window is on: the launch's one, kept under <c>Contexts\Default</c> and named for it. The selector shows only its
    /// mark, so the name is the launch's own.
    /// </summary>
    private static string WorkspaceName() => "Default";

    // ── The language ─────────────────────────────────────────────────────────

    /// <summary>
    /// Saving another language restarts the window in it, so the journey follows the window that replaces the one it holds; the status
    /// under the name says Idle in the window's language. English is chosen again at the end, as the launch was found.
    /// </summary>
    private void TheLanguageChanged()
    {
        Check("French, chosen and saved, restarts the window in French", () => LanguageSaved("Fran") && WaitForFs(() => Says("Inactif"), 15));
        Check("English, chosen and saved, restarts it in English again", () => LanguageSaved("English") && WaitForFs(() => Says("Idle"), 15));
    }

    /// <summary>The language whose name begins <paramref name="name"/> chosen on Options' Shell page and saved, and the window that
    /// replaces this one followed.</summary>
    private bool LanguageSaved(string name)
    {
        OpenOptions();
        if (!Section("Shell", "ShellLanguageCombo") || WaitForId("ShellLanguageCombo", 3)?.AsComboBox() is not { } languages) return false;

        languages.Expand();
        var choice = languages.Items.FirstOrDefault(item => item.Name?.StartsWith(name, StringComparison.Ordinal) == true);
        if (choice is null) { languages.Collapse(); return false; }
        choice.Select();
        languages.Collapse();

        if (!PressNth("Options_Save", 0)) return false;
        try { FollowReplacedShellWindow(); }
        catch (TimeoutException) { return false; }
        return WaitForId("DirectoryTree", 15) is not null;
    }

    private bool Says(string words) =>
        MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Any(text => text.Name?.Contains(words, StringComparison.Ordinal) == true);

    // ── A workspace added and removed ─────────────────────────────────────────

    private void AWorkspaceAddedAndRemoved()
    {
        OpenOptions();
        Check("Options opens on its Workspaces", () => Section("Workspaces", "Workspaces_Add"));
        var before = CountOf("Workspaces_Clone");
        Check("+ Add Workspace runs the workspace's setup, and skipping it keeps the workspace", () =>
            WaitForId("Workspaces_Add", 5) is { } add && Invoke(add)
            && WaitFor(() => FindInAppWindows("WizardSkipButton"), 10) is { } skip && Invoke(skip)
            && WaitForFs(() => CountOf("Workspaces_Clone") == before + 1, 10));
        Check("The new workspace is named for what it is", () => WaitForFs(() =>
            MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Edit))
                      .Any(box => box.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault?.StartsWith("New Workspace", StringComparison.Ordinal) == true), 5));
        Check("Removing it, once confirmed, leaves the list as it was", () =>
            PressNth("Workspaces_Remove", 0) && WaitForId("Chrome_ConfirmOk", 5) is { } ok && Invoke(ok)
            && WaitForFs(() => CountOf("Workspaces_Clone") == before, 10));
        CancelOptions();
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private AutomationElement? Tab(string id) => Tabs().FirstOrDefault(tab => tab.AutomationId == id);

    /// <summary>Right-clicks the tab, as a person does — its menu opens on the pointer — and picks the item named.</summary>
    private bool FromTabMenu(string tabId, string item)
    {
        if (Tab(tabId) is not { } tab) return false;
        RightClickAt(CentreOf(tab));
        Wait.UntilInputIsProcessed();
        return PickMenuItem(item);
    }

    /// <summary>A Nexaflow window other than the main one that holds an element of this id.</summary>
    private AutomationElement? OtherWindowHolding(string id) =>
        App.GetAllTopLevelWindows(Automation)
           .Where(window => window.Properties.NativeWindowHandle.ValueOrDefault != MainWindow.Properties.NativeWindowHandle.ValueOrDefault)
           .FirstOrDefault(window => window.FindFirstDescendant(cf => cf.ByAutomationId(id)) is not null);

    /// <summary>The crumb before the last: the folder above the one the pane stands in.</summary>
    private AutomationElement? ParentCrumb() =>
        WaitFor(() => CrumbButtons() is { Count: >= 2 } crumbs ? crumbs[^2] : null, 5);

    private AutomationElement? LastCrumbButton() => WaitFor(() => CrumbButtons().LastOrDefault(), 5);

    /// <summary>The crumbs, first to last — without the ▾ that follows one with something beside it.</summary>
    private List<AutomationElement> CrumbButtons() =>
        WaitForId("Chrome_BreadcrumbBar", 1)?.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
            .Where(button => button.Properties.AutomationId.ValueOrDefault != "Breadcrumb_Siblings").ToList() ?? [];

    /// <summary>The place named in the list a crumb's ▾ has dropped down.</summary>
    private AutomationElement? Sibling(string name) =>
        FindInAppWindows("Breadcrumb_SiblingList")?.FindFirstDescendant(cf => cf.ByControlType(ControlType.ListItem).And(cf.ByName(name)));

    /// <summary>What the AI bar's dot says of the assistant, as a screen reader is told it.</summary>
    private string DotSays() => WaitForId("AiBar_StatusDot", 1)?.Properties.ItemStatus.ValueOrDefault ?? string.Empty;

    /// <summary>Whether a crumb names <paramref name="full"/>: whole, or shortened to fit with an ellipsis in its place.</summary>
    private static bool Names(string? crumb, string full)
    {
        if (crumb is null) return false;
        if (crumb == full) return true;
        var cut = crumb.IndexOf('…');
        return cut >= 0 && full.StartsWith(crumb[..cut], StringComparison.Ordinal) && full.EndsWith(crumb[(cut + 1)..], StringComparison.Ordinal);
    }

    private string? LastCrumb() => CrumbButtons().LastOrDefault()?.Name;

    /// <summary>The number the Messages button shows, or 0 where it shows none.</summary>
    private int Badge() =>
        WaitForId("NotificationsButton", 1)?.FindAllDescendants(cf => cf.ByControlType(ControlType.Text))
            .Select(text => int.TryParse(text.Name, out var n) ? n : 0).DefaultIfEmpty(0).Max() ?? 0;

    /// <summary>Whether a toast is up and says <paramref name="words"/> — with the inbox closed, the window's one copy of the message.</summary>
    private bool ToastSays(string words) =>
        Exists("Toast_Dismiss")
        && MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Text))
                     .Any(text => text.Name?.Contains(words, StringComparison.OrdinalIgnoreCase) == true);

    private bool Section(string label, string contentId)
    {
        if (WaitForId("Options_SectionList", 5)?.FindFirstDescendant(cf => cf.ByName(label)) is not { } row) return false;
        if (row.Patterns.SelectionItem.PatternOrDefault is { } item) item.Select(); else row.Click();
        Wait.UntilInputIsProcessed();
        return WaitForId(contentId, 5) is not null;
    }

    /// <summary>Chooses a file's row — clicked, unless it is chosen already, since the one chosen row clicked again is let go.</summary>
    private bool Pick(string name) => SelectInFileList(name, 10);

    private static bool Chord(VirtualKeyShort key)
    {
        PressChord(VirtualKeyShort.CONTROL, key);
        Wait.UntilInputIsProcessed();
        return true;
    }

    private static bool Pasted() => Chord(VirtualKeyShort.KEY_V);

    private static bool Click(AutomationElement element)
    {
        element.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }

    private static bool RightClick(AutomationElement element)
    {
        RightClickAt(CentreOf(element));
        Wait.UntilInputIsProcessed();
        return true;
    }

    private static bool Invoke(AutomationElement element)
    {
        element.AsButton().Invoke();
        Wait.UntilInputIsProcessed();
        return true;
    }

    private static bool SetText(AutomationElement box, string text)
    {
        box.AsTextBox().Text = text;
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>What an inbox row says: the texts beside its ✕, its title and body.</summary>
    private static string RowWords(AutomationElement dismiss) =>
        string.Join(" | ", dismiss.Parent?.FindAllDescendants(cf => cf.ByControlType(ControlType.Text))
                               .Select(text => text.Name).Where(name => name is { Length: > 1 }) ?? []);

    /// <summary>
    /// The Help pane — Core's own page, opened beside the page in use by the chrome's ? button and by F1. Walks it the way a
    /// reader would: open the help for the default File System tab (the window splits, help on the right), search it for "pane" —
    /// a word the File System and Help showcases both use — open the match from the other help page, list every help page, then F1
    /// to point help back at the page in use and F1 again to close it. The showcases come out of the English language pack beside
    /// the app, so this also proves the pack shipped with the build and that pages load from it.
    /// </summary>
    private void HelpPane()
    {
        Assert.IsNotNull(WaitForId("DirectoryTree", 15), "Default FileSystem tab did not load.");

        CheckDoes("? opens help beside the page in use", "Chrome_HelpButton",
                  () => WaitForId("Help_Document", Affordable(8)) is not null && CountOf("TabStrip") == 2);
        CheckPresent("the Help tab", "TabItem_Help");

        Check("typing searches the page shown, then every other help page", () =>
        {
            var box = WaitForId("Help_SearchBox", Affordable(5));
            if (box is null) return false;
            box.Focus();
            box.AsTextBox().Text = "pane";
            Wait.UntilInputIsProcessed();
            return WaitForId("Help_SearchStatus", Affordable(6)) is not null
                && WaitForId("Help_OtherResults", Affordable(8)) is not null;
        });
        CheckPresent("the match count", "Help_SearchMatchCount");
        CheckInvoke("next match",       "Help_SearchNext");
        CheckInvoke("previous match",   "Help_SearchPrevious");

        Check("a match on another help page opens it, with the search carried over", () =>
        {
            var first = WaitForId("Help_OtherResults", Affordable(5))
                ?.FindFirstDescendant(cf => cf.ByControlType(ControlType.ListItem));
            if (first is null) return false;
            // Clicked, as a reader opens it: reaching a result (selecting it, the arrow keys) opens nothing.
            first.Click();
            Wait.UntilInputIsProcessed();
            Thread.Sleep(500);
            return WaitForId("Help_Document", Affordable(3)) is not null
                && WaitForId("Help_SearchStatus", Affordable(3)) is not null;
        });

        CheckDoes("clearing ends the search", "Help_SearchClear",
                  () => WaitForId("Help_SearchStatus", 1) is null);
        CheckDoes("the index button lists every help page", "Help_IndexButton",
                  () => WaitForId("Help_Document", Affordable(3)) is not null);

        // Help's own page is where locate: links are shown off — the one kind of link that points at a control on screen
        // instead of navigating. Reaching it from the index is the index doing its job.
        Check("an index entry opens that help page", () => InvokeLink(link => Named(link, "Help")));
        // Picked by where it points rather than by its words, which are the help page's to reword.
        Check("a locate: link lassoes the control it names", () =>
            InvokeLink(link => GoingTo(link, "locate:Chrome_HelpButton"))
            && WaitForId("Locate_Lasso", Affordable(4)) is not null);
        Check("and a click takes the lasso down", () =>
        {
            WaitForId("Help_SearchBox", Affordable(3))?.Click();
            Wait.UntilInputIsProcessed();
            Thread.Sleep(600);
            return MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Locate_Lasso")) is null;
        });

        // The reader moved within help (a result, the index), so the pane stayed where they took it: F1 points it back
        // at the page in use, and pressed again while it shows that page, closes it.
        Check("F1 points help back at the page in use", () =>
        {
            Keyboard.Type(VirtualKeyShort.F1);
            Wait.UntilInputIsProcessed();
            Thread.Sleep(400);
            return WaitForId("Help_Document", Affordable(3)) is not null;
        });
        Check("F1 again closes help, and the split with it", () =>
        {
            Keyboard.Type(VirtualKeyShort.F1);
            Wait.UntilInputIsProcessed();
            Thread.Sleep(500);
            return WaitForId("Help_Document", 1) is null && CountOf("TabStrip") == 1;
        });
    }

    /// <summary>Follows a link in the help document. Each link is a Hyperlink in the document's automation tree, named by
    /// its words and valued by where it goes; callers pick by whichever says what they mean.</summary>
    private bool InvokeLink(Func<AutomationElement, bool> matches)
    {
        var link = WaitForId("Help_Document", Affordable(3))
            ?.FindAllDescendants(cf => cf.ByControlType(ControlType.Hyperlink))
            .FirstOrDefault(matches);
        if (link?.Patterns.Invoke.PatternOrDefault is not { } invoke) return false;

        invoke.Invoke();
        Wait.UntilInputIsProcessed();
        Thread.Sleep(400);
        return true;
    }

    private static bool Named(AutomationElement link, string name) => link.Name == name;

    private static bool GoingTo(AutomationElement link, string target) =>
        link.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault == target;
}
