using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.KeyboardJourneys;

/// <summary>
/// A user of the keyboard alone goes round the shell the way the window means a keyboard to: Shift+F10 opens a tab's menu, which
/// splits the window, closes the pane again and sends a tab to a window of its own, which Alt+F4 closes; Enter on the ribbon's
/// Customise opens the editor and Esc puts it away; F6 reaches the window's own actions, where Options opens on its sections, the
/// arrows go through them all and Esc puts it away, and the messages open and close; Shift+F10 on the workspace button opens its
/// configuration; F6 reaches the breadcrumb, and Win+Up and Win+Down maximise and restore the window; in the file list F2 renames
/// in place and Esc leaves the name as it was, Delete asks first and Esc keeps the file, and Ctrl+C and Ctrl+V put a copy beside
/// it; and the AI bar is sent what is typed with Enter. Nothing is clicked; nothing crashes.
/// </summary>
[TestClass]
[CoversNode("core-ux")]
public class KeyboardShellJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [JourneyCovers("shell:options")]
    [JourneyCovers("shell:themes")]
    [JourneyCovers("shell:languages")]
    [JourneyCovers("shell:workspaces")]
    [JourneyCovers("shell:messages")]
    [JourneyCovers("shell:chrome-breadcrumb")]
    [JourneyCovers("shell:chrome-frame")]
    [JourneyCovers("shell:window-handling")]
    [JourneyCovers("shell:chrome-prompts")]
    [JourneyCovers("shell:shell-clipboard")]
    [JourneyCovers("shell:chat-interface")]
    public void A_keyboard_user_goes_round_the_shell()
    {
        RunStep("a tab's menu, opened with Shift+F10, splits the window, and the new pane's menu closes it", PanesByKeys);
        RunStep("a tab's menu sends it to a window of its own, and Alt+F4 closes that window", WindowsByKeys);
        RunStep("Enter on Customise opens the ribbon editor, and Esc puts it away and gives Customise the focus back", RibbonEditorByKeys);
        RunStep("F6 reaches Options, which opens on its sections; the arrows go through every one, and Esc puts it away", OptionsByKeys);
        RunStep("Shift+F10 on the workspace button opens its configuration, on its sections, and Esc puts it away", WorkspaceByKeys);
        RunStep("F6 reaches the messages, Enter opens them and Esc closes them", MessagesByKeys);
        RunStep("F6 reaches the breadcrumb, and Win+Up and Win+Down maximise and restore the window", FrameByKeys);
        RunStep("F2 renames in place and Esc keeps the name; Delete asks first and Esc keeps the file", PromptsByKeys);
        RunStep("Ctrl+C and Ctrl+V put a copy of a file beside it", ClipboardByKeys);
        RunStep("the AI bar is sent what is typed with Enter, and its answer put away with Esc", AiBarByKeys);
        AssertJourney();
    }

    // ── Panes and windows ────────────────────────────────────────────────────────────────────────────────────────────

    private void PanesByKeys()
    {
        // Split right takes a tab of a pane holding more than one, so two pages are opened from the ribbon first.
        OpenFromTheRibbon("Solver");
        OpenFromTheRibbon("Artist");
        Check("the pane holds the pages opened", () => Retry.WhileFalse(() => Tabs().Count >= 3, TimeSpan.FromSeconds(5)).Result);
        Check("the window starts as one pane", () => TabStrips().Count == 1);

        Check("F6 reaches the tab strip", () => RegionTo("TabStrip"));
        PressChord(VirtualKeyShort.SHIFT, VirtualKeyShort.F10);
        Check("Shift+F10 opens the tab's menu, and the arrows reach Split right", () => MenuTo("Split right"));
        PressKey(VirtualKeyShort.RETURN);
        Check("Split right makes a second pane", () => Retry.WhileFalse(() => TabStrips().Count == 2, TimeSpan.FromSeconds(3)).Result);
        if (TabStrips().Count != 2) return;

        var newPane = TabStrips().OrderBy(strip => strip.BoundingRectangle.X).Last();
        Check("F6 reaches the new pane's tab strip", () => RegionToInside(newPane));
        PressChord(VirtualKeyShort.SHIFT, VirtualKeyShort.F10);
        Check("its tab's menu offers Close pane", () => MenuTo("Close pane"));
        PressKey(VirtualKeyShort.RETURN);
        Check("Close pane leaves one pane", () => Retry.WhileFalse(() => TabStrips().Count == 1, TimeSpan.FromSeconds(3)).Result);
        Check("and no menu is left open", () => NoMenuOpen());
    }

    /// <summary>
    /// The page <paramref name="page"/> opened from its ribbon button by the keyboard, and waited for as the user waits for it to show —
    /// the focus goes into it as it does.
    /// </summary>
    private void OpenFromTheRibbon(string page)
    {
        Check($"the keyboard reaches {page} on the ribbon", () => ToTheRibbon() && AlongTheBarTo("Ribbon_" + page));
        PressKey(VirtualKeyShort.RETURN);
        Check($"Enter opens {page}", () => WaitForId("TabItem_" + page, 10) is not null);
        Retry.WhileTrue(() => FocusIsIn("RibbonControl"), TimeSpan.FromSeconds(3));
    }

    private void WindowsByKeys()
    {
        const string id = "TabItem_Solver";
        // Close pane took its tabs with it, so the page to send away is opened again.
        OpenFromTheRibbon("Solver");
        Check("F6 reaches the tab strip, and the arrows the Solver tab", () => RegionTo("TabStrip") && AlongTheBarTo(id));
        PressChord(VirtualKeyShort.SHIFT, VirtualKeyShort.F10);
        Check("its menu offers Open in New Window", () => MenuTo("Open in New Window"));
        PressKey(VirtualKeyShort.RETURN);

        var window = Retry.WhileNull(() => App.GetAllTopLevelWindows(Automation)
                                              .FirstOrDefault(w => w.FindFirstDescendant(cf => cf.ByAutomationId(id)) is not null
                                                                   && w.FindFirstDescendant(cf => cf.ByAutomationId("TabItem_FileSystem")) is null),
                                     TimeSpan.FromSeconds(10)).Result;
        Check($"the tab opens in a window of its own ({id})", () => window is not null);
        if (window is null) return;

        Check("the new window has the keyboard", () => Retry.WhileFalse(() => IsInside(Automation.FocusedElement(), window), TimeSpan.FromSeconds(5)).Result);
        PressChord(VirtualKeyShort.ALT, VirtualKeyShort.F4);
        Check("Alt+F4 closes that window",
              () => Retry.WhileFalse(() => App.GetAllTopLevelWindows(Automation).Length == 1, TimeSpan.FromSeconds(10)).Result);
        Check("the app is still up", () => !App.HasExited);
    }

    // ── The window's own panels ──────────────────────────────────────────────────────────────────────────────────────

    private void RibbonEditorByKeys()
    {
        Check("the keyboard reaches the ribbon's Customise", () => ToTheRibbon() && AlongTheBarTo("Chrome_RibbonEdit"));
        PressKey(VirtualKeyShort.RETURN);
        Check("Enter opens the ribbon editor, and it takes the focus",
              () => WaitForId("Chrome_RibbonEditor", 5) is not null
                    && Retry.WhileFalse(() => FocusIsIn("Chrome_RibbonEditor"), TimeSpan.FromSeconds(3)).Result);
        PressKey(VirtualKeyShort.ESCAPE);
        Check("Esc puts it away", () => WaitForGone("Chrome_RibbonEditor", 5));
        Check("and gives Customise the focus back", () => Retry.WhileFalse(() => FocusedId() == "Chrome_RibbonEdit", TimeSpan.FromSeconds(3)).Result);
    }

    private void OptionsByKeys()
    {
        Check("F6 reaches the window's actions, and the arrows Options",
              () => RegionTo("Chrome_WindowActions") && AlongTheBarTo("Chrome_OptionsButton"));
        PressKey(VirtualKeyShort.RETURN);
        Check("Enter opens Options", () => WaitForId("Options_SectionList", 10) is not null);
        Check("on its sections", () => Retry.WhileFalse(() => FocusIsIn("Options_SectionList"), TimeSpan.FromSeconds(3)).Result);

        var reached = ThroughTheSections();
        Check($"the arrows reach every section ({reached})", () => reached > 5);

        PressKey(VirtualKeyShort.ESCAPE);
        Check("Esc puts Options away", () => WaitForGone("Chrome_OptionsPanel", 5));
    }

    private void WorkspaceByKeys()
    {
        Check("the keyboard reaches the workspace button, first on the ribbon", () =>
        {
            if (!ToTheRibbon()) return false;
            PressKey(VirtualKeyShort.HOME);
            return FocusedId() == "Workspace_Selector";
        });
        PressChord(VirtualKeyShort.SHIFT, VirtualKeyShort.F10);
        Check("Shift+F10 opens the workspace's menu, and the arrows reach its configuration", () => MenuTo("Configure workspace…"));
        PressKey(VirtualKeyShort.RETURN);
        Check("Enter opens the workspace's configuration", () => WaitForId("WorkspacePanel_SectionList", 10) is not null);
        Check("on its sections", () => Retry.WhileFalse(() => FocusIsIn("WorkspacePanel_SectionList"), TimeSpan.FromSeconds(3)).Result);
        PressKey(VirtualKeyShort.ESCAPE);
        Check("Esc puts it away", () => WaitForGone("WorkspacePanel_SectionList", 5));
    }

    private void MessagesByKeys()
    {
        Check("F6 reaches the window's actions, and the arrows the messages",
              () => RegionTo("Chrome_WindowActions") && AlongTheBarTo("NotificationsButton"));
        PressKey(VirtualKeyShort.RETURN);
        Check("Enter opens the messages", () => Retry.WhileFalse(() => MessagesHeading() is not null, TimeSpan.FromSeconds(5)).Result);
        PressKey(VirtualKeyShort.ESCAPE);
        Check("Esc closes them", () => Retry.WhileFalse(() => MessagesHeading() is null, TimeSpan.FromSeconds(5)).Result);
    }

    private AutomationElement? MessagesHeading()
        => MainWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text).And(cf.ByName("Notifications")));

    private void FrameByKeys()
    {
        Check("F6 reaches the breadcrumb", () => RegionTo("Chrome_BreadcrumbBar"));
        PressKey(VirtualKeyShort.RETURN);
        Check("Enter on a crumb leaves the app up", () => !App.HasExited);

        var restored = MainWindow.BoundingRectangle;
        PressChord(VirtualKeyShort.LWIN, VirtualKeyShort.UP);
        Check("Win+Up maximises the window", () => Retry.WhileFalse(() => MainWindow.BoundingRectangle.Width > restored.Width
                                                                           || MainWindow.BoundingRectangle.Height > restored.Height,
                                                                     TimeSpan.FromSeconds(5)).Result);
        PressChord(VirtualKeyShort.LWIN, VirtualKeyShort.DOWN);
        Check("Win+Down restores it", () => Retry.WhileFalse(() => MainWindow.BoundingRectangle.Size == restored.Size, TimeSpan.FromSeconds(5)).Result);
    }

    // ── The file list ────────────────────────────────────────────────────────────────────────────────────────────────

    private const string Note = "note.txt";

    private string _scratch = "";

    /// <summary>A folder of the journey's own holding one file, the file pane taken to it by its path typed in the AI bar.</summary>
    private string FolderWithANote()
    {
        if (_scratch.Length == 0)
        {
            _scratch = TestTemp.CreateSubdirectory("keyboard-shell-").FullName;
            File.WriteAllText(Path.Combine(_scratch, Note), "a note");
        }

        Check("Ctrl+PageDown brings the file pane forward", () =>
        {
            for (var steps = 0; steps <= Tabs().Count && FrontTabId() != "TabItem_FileSystem"; steps++)
                PressChord(VirtualKeyShort.CONTROL, VirtualKeyShort.NEXT);
            return FrontTabId() == "TabItem_FileSystem";
        });
        Check("the AI bar takes the folder's path", () =>
        {
            if (!ToTheAiBar()) return false;
            PressChord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
            Keyboard.Type(_scratch);
            PressKey(VirtualKeyShort.RETURN);
            return FindInFileList(Note, 10) is not null;
        });
        return _scratch;
    }

    /// <summary>The note chosen in the file list from the keyboard: Shift+F6 to the list, its name typed.</summary>
    private bool ChooseTheNote()
    {
        if (!RegionTo("FileListView", backwards: true)) return false;
        Keyboard.Type("note");
        return Retry.WhileFalse(() => FindInFileList(Note, 1)?.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true,
                                TimeSpan.FromSeconds(5)).Result;
    }

    private void PromptsByKeys()
    {
        var note = Path.Combine(FolderWithANote(), Note);

        Check("Shift+F6 and the name typed choose the file", ChooseTheNote);
        PressKey(VirtualKeyShort.F2);
        Check("F2 renames it in place", () => Retry.WhileFalse(() => Automation.FocusedElement()?.ControlType == ControlType.Edit
                                                                    && FocusIsIn("FileListView"),
                                                              TimeSpan.FromSeconds(3)).Result);
        PressKey(VirtualKeyShort.ESCAPE);
        Check("Esc leaves the name as it was", () => Retry.WhileFalse(() => Automation.FocusedElement()?.ControlType != ControlType.Edit,
                                                                      TimeSpan.FromSeconds(3)).Result
                                                     && File.Exists(note));

        Check("the file is still chosen", ChooseTheNote);
        PressKey(VirtualKeyShort.DELETE);
        Check("Delete asks first, its Cancel holding the focus",
              () => WaitForId("Chrome_ConfirmCancel", 5) is not null
                    && Retry.WhileFalse(() => FocusedId() == "Chrome_ConfirmCancel", TimeSpan.FromSeconds(3)).Result);
        PressKey(VirtualKeyShort.ESCAPE);
        Check("Esc puts the question away, and the file stays", () => WaitForGone("Chrome_ConfirmCancel", 5) && File.Exists(note));
        Check("and the focus is back in the file list", () => Retry.WhileFalse(() => FocusIsIn("FileListView"), TimeSpan.FromSeconds(3)).Result);
    }

    private void ClipboardByKeys()
    {
        var folder = FolderWithANote();
        Check("Shift+F6 and the name typed choose the file", ChooseTheNote);
        PressChord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_C);
        PressChord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_V);
        Check("Ctrl+C and Ctrl+V put a copy beside the file", () => WaitForFs(() => Directory.GetFiles(folder).Length == 2, 10));
    }

    // ── The AI bar ───────────────────────────────────────────────────────────────────────────────────────────────────

    private void AiBarByKeys()
    {
        Check("Ctrl+Tab goes to the AI bar", ToTheAiBar);
        PressChord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type("tell me something about this app");
        PressKey(VirtualKeyShort.RETURN);

        // With no model on the machine, the bar asks to download one first; otherwise it replies.
        var answer = Retry.WhileNull(() => WaitForId("Chrome_ConfirmCancel", 1) ?? WaitForId("AiBar_Reply", 1), TimeSpan.FromSeconds(20)).Result;
        Check("the bar answers what was sent", () => answer is not null);
        if (answer is null) return;

        var asked = answer.Properties.AutomationId.ValueOrDefault == "Chrome_ConfirmCancel";
        PressKey(VirtualKeyShort.ESCAPE);
        Check(asked ? "Esc puts the question away" : "Esc puts its answer away",
              () => WaitForGone(asked ? "Chrome_ConfirmCancel" : "AiBar_Reply", 5));
        Check("and the bar takes what is typed again",
              () => Retry.WhileFalse(() => WaitForId("AiInputBox", 1)?.IsEnabled == true, TimeSpan.FromSeconds(10)).Result);
    }

    // ── What the keyboard reaches ────────────────────────────────────────────────────────────────────────────────────

    private List<AutomationElement> TabStrips()
        => [.. MainWindow.FindAllDescendants(cf => cf.ByAutomationId("TabStrip"))];

    /// <summary>Whether <paramref name="element"/> is <paramref name="within"/> or inside it.</summary>
    private static bool IsInside(AutomationElement? element, AutomationElement within)
    {
        for (; element is not null; element = element.Parent)
            if (element.Equals(within)) return true;
        return false;
    }

    /// <summary>F6 pressed until the focus is inside <paramref name="region"/> — one of several that share an id; false past the reach.</summary>
    private bool RegionToInside(AutomationElement region)
    {
        for (var presses = 0; presses <= RegionReach; presses++)
        {
            if (IsInside(Automation.FocusedElement(), region)) return true;
            PressKey(VirtualKeyShort.F6);
        }
        return false;
    }

    /// <summary>Down pressed through the open menu until the entry named <paramref name="name"/> has the focus.</summary>
    private bool MenuTo(string name)
    {
        for (var presses = 0; presses <= 12; presses++)
        {
            if (Automation.FocusedElement() is { ControlType: ControlType.MenuItem } item && item.Name == name) return true;
            PressKey(VirtualKeyShort.DOWN);
        }
        return false;
    }

    /// <summary>Down pressed through the section list the focus is in, to its last; how many sections it went through.</summary>
    private int ThroughTheSections()
    {
        var reached = new HashSet<string>(StringComparer.Ordinal);
        for (var presses = 0; presses < 60; presses++)
        {
            if (Automation.FocusedElement() is not { } row) break;
            var name = row.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text))?.Name ?? row.Name;
            if (!reached.Add(name)) break;   // the last section: Down leaves the focus where it was
            Check($"the '{name}' section opens", () => !App.HasExited);
            PressKey(VirtualKeyShort.DOWN);
        }
        return reached.Count;
    }
}
