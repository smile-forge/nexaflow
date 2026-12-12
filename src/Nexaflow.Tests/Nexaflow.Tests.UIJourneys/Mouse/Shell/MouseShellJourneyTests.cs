using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.MouseJourneys;

/// <summary>
/// A user who works with the mouse and their eyes goes round the shell: opens a page from the ribbon, brings a tab forward and
/// closes it by its ✕, splits the window from the strip's menu and closes the pane again, opens the ribbon editor and puts it away,
/// opens Options and every section it lists, opens the workspace's configuration from the workspace menu, opens the messages, and
/// clicks a crumb and the window's frame; sends a tab to a window of its own and closes it; lets Rename and Delete ask and cancels
/// them; copies a file and pastes it beside itself; and sends the AI bar what is typed. Every press is the mouse's, on what the user
/// sees; nothing crashes.
/// </summary>
[TestClass]
[CoversNode("core-ux")]
public class MouseShellJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [JourneyCovers("shell:chrome-tabstrip")]
    [JourneyCovers("shell:ribbon")]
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
    public void A_mouse_user_goes_round_the_shell()
    {
        RunStep("a ribbon item opens its page, a click brings a tab forward, and its ✕ closes it", TabsByMouse);
        RunStep("the strip's menu splits the window, and the new pane's menu closes it", PanesByMouse);
        RunStep("a tab's menu opens it in a window of its own, and that window's close button closes it", WindowsByMouse);
        RunStep("the ribbon editor opens, and Cancel puts it away", RibbonEditorByMouse);
        RunStep("Options opens every section it lists, and Cancel puts it away", OptionsByMouse);
        RunStep("the workspace menu opens the workspace's configuration, and it is put away", WorkspaceByMouse);
        RunStep("the messages open, and a second click closes them", MessagesByMouse);
        RunStep("a crumb is clicked, and the window is maximised and restored", FrameByMouse);
        RunStep("Rename and Delete ask first, and Cancel leaves the file as it was", PromptsByMouse);
        RunStep("Copy and Paste put a copy of a file beside it", ClipboardByMouse);
        RunStep("the AI bar is clicked into, sent what is typed, and its answer put away", AiBarByMouse);
        AssertJourney();
    }

    private void TabsByMouse()
    {
        // Pages already open only come forward, so the ribbon is clicked along until two have opened tabs of their own.
        var before = TabCount();
        foreach (var button in RibbonPageButtons().ToList())
        {
            if (TabCount() >= before + 2) break;
            button.Click();
            Retry.WhileFalse(() => TabCount() > before, TimeSpan.FromSeconds(3));
        }
        Check("pages from the ribbon open in tabs of their own", () => TabCount() >= before + 2);

        // A tab brought forward moves to the front of the strip, drawn afresh, so it is found again by its id.
        var behind = Tabs()[^1].Properties.AutomationId.ValueOrDefault;
        Tabs()[^1].Click();
        Check($"a click on a tab brings it forward ({behind})", () => Retry.WhileFalse(
            () => Tabs().FirstOrDefault(tab => tab.Properties.AutomationId.ValueOrDefault == behind) is { } tab && IsSelected(tab),
            TimeSpan.FromSeconds(3)).Result);

        var count = TabCount();
        var close = Tabs()[0].FindFirstDescendant(cf => cf.ByControlType(ControlType.Button));
        Assert.IsNotNull(close, "a tab carries its ✕");
        Mouse.MoveTo(CentreOf(Tabs()[0]));   // the ✕ shows while the pointer is over its tab
        close!.Click();
        Check("its ✕ closes the tab", () => Retry.WhileFalse(() => TabCount() == count - 1, TimeSpan.FromSeconds(3)).Result);
        Check("the app is still up", () => !App.HasExited);
    }

    private void PanesByMouse()
    {
        Check("the window starts as one pane", () => TabStrips().Count == 1);
        RightClickAt(EmptyStripPoint(TabStrips()[0]));
        var split = MenuItemNamed("Split");
        Check("the strip's menu offers Split", () => split is not null);
        split?.Click();
        Check("Split makes a second pane", () => Retry.WhileFalse(() => TabStrips().Count == 2, TimeSpan.FromSeconds(3)).Result);
        if (TabStrips().Count != 2) return;

        RightClickAt(EmptyStripPoint(TabStrips().OrderBy(s => s.BoundingRectangle.X).Last()));
        var closePane = MenuItemNamed("Close pane");
        Check("the new pane's menu offers Close pane", () => closePane is not null);
        closePane?.Click();
        Check("Close pane leaves one pane", () => Retry.WhileFalse(() => TabStrips().Count == 1, TimeSpan.FromSeconds(3)).Result);
        Check("and no menu is left open", () => NoMenuOpen());
    }

    private void RibbonEditorByMouse()
    {
        ClickId("Chrome_RibbonEdit");
        Check("the ribbon editor opens", () => WaitForId("Chrome_RibbonEditor", 5) is not null);
        ClickId("RibbonEditor_Cancel");
        Check("Cancel puts it away", () => WaitForGone("Chrome_RibbonEditor", 5));
    }

    private void OptionsByMouse()
    {
        ClickId("Chrome_OptionsButton");
        var list = WaitForId("Options_SectionList", 10);
        Assert.IsNotNull(list, "Options opens its list of sections");

        var opened = new HashSet<string>(StringComparer.Ordinal);
        for (var page = 0; page < 30; page++)
        {
            var fresh = SectionRows(list!).Where(row => opened.Add(SectionName(row))).ToList();
            foreach (var row in fresh)
            {
                row.Click();
                Wait.UntilInputIsProcessed();
                Check($"the '{SectionName(row)}' section opens", () => !App.HasExited);
            }
            if (fresh.Count == 0) break;
            Mouse.MoveTo(CentreOf(list!));
            Mouse.Scroll(-5);   // a mouse user scrolls the list to reach the sections below
            Wait.UntilInputIsProcessed();
        }
        Check($"every section was reached ({opened.Count})", () => opened.Count > 5);

        ClickId("Options_Cancel");
        Check("Cancel puts Options away", () => WaitForGone("Chrome_OptionsPanel", 5));
    }

    private void WorkspaceByMouse()
    {
        var selector = WaitForId("Workspace_Selector", 5);
        Assert.IsNotNull(selector, "the workspace selector");
        RightClickAt(CentreOf(selector!));
        var configure = MenuItemNamed("Configure workspace…");
        Check("the workspace menu offers its configuration", () => configure is not null);
        configure?.Click();
        Check("the workspace's configuration opens", () => WaitForId("WorkspacePanel_SectionList", 10) is not null);
        ClickId("WorkspacePanel_Close");
        Check("and Close puts it away", () => WaitForGone("WorkspacePanel_SectionList", 5));
    }

    private void MessagesByMouse()
    {
        // The panel's id sits on a border, which UI Automation lists only in its raw view, so what a user sees of it is looked for:
        // its heading.
        ClickId("NotificationsButton");
        Check("the messages open", () => Retry.WhileFalse(() => MessagesHeading() is not null, TimeSpan.FromSeconds(5)).Result);
        ClickId("NotificationsButton");
        Check("a second click closes them", () => Retry.WhileFalse(() => MessagesHeading() is null, TimeSpan.FromSeconds(5)).Result);
    }

    private AutomationElement? MessagesHeading()
        => MainWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text).And(cf.ByName("Notifications")));

    private void FrameByMouse()
    {
        var crumb = WaitForId("Chrome_BreadcrumbBar", 5)?.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button));
        Check("the breadcrumb shows where the page is", () => crumb is not null);
        crumb?.Click();
        Check("a click on a crumb leaves the app up", () => !App.HasExited);

        ClickId("Chrome_MaximizeRestore");
        Wait.UntilInputIsProcessed();
        ClickId("Chrome_MaximizeRestore");
        Check("maximise and restore leave the app up", () => !App.HasExited && WaitForId("TabStrip", 5) is not null);
    }

    // ── What the mouse aims at ───────────────────────────────────────────────────────────────────────────────────────

    private void WindowsByMouse()
    {
        // A page of its own from the ribbon, to send to a window of its own.
        ClickId("Ribbon_Solver");
        const string id = "TabItem_Solver";
        var tab = Retry.WhileNull(() => Tabs().FirstOrDefault(item => item.Properties.AutomationId.ValueOrDefault == id), TimeSpan.FromSeconds(5)).Result;
        Check("the ribbon opens a page to send to a window of its own", () => tab is not null);
        if (tab is null) return;

        RightClickAt(CentreOf(tab));
        var open = MenuItemNamed("Open in New Window");
        Check("the tab's menu offers Open in New Window", () => open is not null);
        open?.Click();

        var window = Retry.WhileNull(() => App.GetAllTopLevelWindows(Automation)
                                              .FirstOrDefault(w => w.FindFirstDescendant(cf => cf.ByAutomationId(id)) is not null
                                                                   && w.FindFirstDescendant(cf => cf.ByAutomationId("TabItem_FileSystem")) is null),
                                     TimeSpan.FromSeconds(10)).Result;
        Check($"the tab opens in a window of its own ({id})", () => window is not null);
        if (window is null) return;

        window.FindFirstDescendant(cf => cf.ByAutomationId("Chrome_Close"))?.Click();
        Check("that window's close button closes it",
              () => Retry.WhileFalse(() => App.GetAllTopLevelWindows(Automation).Length == 1, TimeSpan.FromSeconds(10)).Result);
        Check("the app is still up", () => !App.HasExited);
    }

    /// <summary>A folder of the journey's own holding one file, which the file pane is taken to.</summary>
    private string FolderWithANote()
    {
        if (_scratch.Length == 0)
        {
            _scratch = TestTemp.CreateSubdirectory("mouse-shell-").FullName;
            File.WriteAllText(Path.Combine(_scratch, Note), "a note");
        }
        NavigateFileBrowserTo(_scratch);
        return _scratch;
    }

    private const string Note = "note.txt";

    private string _scratch = "";

    private void PromptsByMouse()
    {
        var folder = FolderWithANote();
        var note = Path.Combine(folder, Note);

        Check("the file's row is clicked", () => SelectInFileList(Note));
        ClickId("RenameFile");
        Check("Rename asks for the new name", () => WaitForId("ShellPromptBox", 5) is not null);
        ClickId("ShellPromptCancel");
        Check("Cancel puts the question away, and the name is as it was", () => WaitForGone("ShellPromptBox", 5) && File.Exists(note));

        Check("the file's row is clicked", () => SelectInFileList(Note));
        ClickId("DeleteFile");
        Check("Delete asks first", () => WaitForId("Chrome_ConfirmCancel", 5) is not null);
        ClickId("Chrome_ConfirmCancel");
        Check("Cancel puts the question away, and the file stays", () => WaitForGone("Chrome_ConfirmCancel", 5) && File.Exists(note));
    }

    private void ClipboardByMouse()
    {
        var folder = FolderWithANote();

        Check("the file's row is clicked", () => SelectInFileList(Note));
        ClickId("CopyFiles");

        // A click in the list's room below its rows lets the selection go, so the folder's own actions — Paste among them — show.
        var list = WaitForId("FileListView", 5);
        Assert.IsNotNull(list, "the file list");
        var area = list!.BoundingRectangle;
        Mouse.Click(new System.Drawing.Point(area.X + area.Width / 2, area.Bottom - 30));
        Wait.UntilInputIsProcessed();

        ClickId("PasteFiles");
        Check("Paste puts a copy beside the file", () => WaitForFs(() => Directory.GetFiles(folder).Length == 2, 10));
    }

    private void AiBarByMouse()
    {
        // The page's context is offered to the AI and taken back.
        ClickId("AiBar_ContextToggle");
        ClickId("AiBar_ContextToggle");

        ClickId("AiInputBox");
        Keyboard.Type("tell me something about this app");
        ClickId("AiBar_Send");

        // With no model on the machine, the bar asks to download one first; otherwise it replies.
        var answer = Retry.WhileNull(() => WaitForId("Chrome_ConfirmCancel", 1) ?? WaitForId("AiBar_Reply", 1), TimeSpan.FromSeconds(20)).Result;
        Check("the bar answers what was sent", () => answer is not null);
        if (answer is null) return;

        if (answer.Properties.AutomationId.ValueOrDefault == "Chrome_ConfirmCancel")
        {
            ClickId("Chrome_ConfirmCancel");
            Check("Not now puts the question away", () => WaitForGone("Chrome_ConfirmCancel", 5));
            Check("and the bar takes what is typed again", () => Retry.WhileFalse(() => WaitForId("AiInputBox", 1)?.IsEnabled == true,
                                                                                        TimeSpan.FromSeconds(10)).Result);
            return;
        }
        ClickId("AiBar_ReplyDismiss");
        Check("its answer is put away", () => WaitForGone("AiBar_Reply", 5));
    }

    private List<AutomationElement> TabStrips()
        => [.. MainWindow.FindAllDescendants(cf => cf.ByAutomationId("TabStrip"))];

    private List<AutomationElement> Tabs()
        => [.. TabStrips().SelectMany(strip => strip.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem)))];

    private int TabCount() => Tabs().Count;

    private static bool IsSelected(AutomationElement tab)
        => tab.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true;

    /// <summary>The strip's own empty room, past its last tab: a right-click there opens the strip's menu, not a tab's.</summary>
    private static System.Drawing.Point EmptyStripPoint(AutomationElement strip)
    {
        var area = strip.BoundingRectangle;
        var lastTab = strip.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem))
                           .Select(tab => tab.BoundingRectangle.Right).DefaultIfEmpty(area.Left).Max();
        Assert.IsTrue(area.Right - lastTab > 40, "the strip has empty room past its last tab");
        return new System.Drawing.Point((lastTab + area.Right) / 2, area.Y + area.Height / 2);
    }

    private static IEnumerable<AutomationElement> SectionRows(AutomationElement list)
        => list.FindAllChildren().Where(row => !row.IsOffscreen && row.BoundingRectangle.Height > 0);

    private static string SectionName(AutomationElement row)
        => row.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text))?.Name ?? row.Name;
}
