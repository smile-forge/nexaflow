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
/// path, pasted into the AI bar and cleared from it; a rename asked for in the shell's prompt renames the file, and one Windows refuses
/// is told as an error toast; a copy pasted beside itself is announced, counted on the Messages badge, listed in the inbox and
/// dismissed from it; a delete asked about is confirmed and the file is gone; and '>' with a path takes the file pane there.</item>
/// <item>The window's own chrome: Documents from the ribbon and Downloads from the slash open the file pane there; pages opened past
/// the strip's width are listed behind •••, where one picked comes to the front; a deep folder's crumbs are shortened to fit, the folder
/// itself named whole; and the caption's buttons minimise, maximise and restore the window.</item>
/// <item>A workspace added from Options appears in the list, and is removed again so the launch is left as it was found.</item>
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
    public void The_shell_opens_arranges_and_closes_pages_answers_its_prompts_tells_its_messages_and_adds_a_workspace()
    {
        RunStep("tabs and panes", TabsAndPanes);
        RunStep("breadcrumbs, prompts and messages", BreadcrumbsPromptsAndMessages);
        RunStep("the window's own chrome: named folders, a crowded strip, a deep crumb trail and the caption", WindowChrome);
        RunStep("a workspace added and removed", AWorkspaceAddedAndRemoved);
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

    private List<AutomationElement> CrumbButtons() =>
        WaitForId("Chrome_BreadcrumbBar", 1)?.FindAllDescendants(cf => cf.ByControlType(ControlType.Button)).ToList() ?? [];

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
}
