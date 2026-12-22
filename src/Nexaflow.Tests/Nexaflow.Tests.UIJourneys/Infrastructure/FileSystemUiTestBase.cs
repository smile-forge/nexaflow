using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.Infrastructure;

/// <summary>
/// Shared helpers for the file-browser create UI tests: element waits and navigating the
/// file browser to a folder by typing its path into the AI input bar (the existing
/// path-navigation route handled by <c>FileSystemQueryHandler</c>) — so no production
/// startup hook is needed to open a controlled temp folder.
/// </summary>
public abstract class FileSystemUiTestBase : UITestBase
{
    /// <summary>
    /// Navigates the (default) file-browser tab to <paramref name="path"/> via the AI input bar,
    /// then waits for the strip's "New" button to confirm the folder is open.
    /// </summary>
    protected void NavigateFileBrowserTo(string path)
    {
        BringFileBrowserForward();
        Assert.IsNotNull(WaitForId("DirectoryTree", 15), "File browser tab did not load.");

        var ai = WaitForId("AiInputBox", 10);
        Assert.IsNotNull(ai, "AI input box not found.");
        ai!.Click();
        System.Threading.Thread.Sleep(150);
        Keyboard.Type(path);
        Keyboard.Type(VirtualKeyShort.RETURN);

        Assert.IsNotNull(WaitForId("NewMenuAction", 10),
            "File browser did not navigate to the target folder (the 'New' button never appeared).");
    }

    /// <summary>
    /// Puts a file browser in front when another page is: its tab is selected where the app has one, and opened from the
    /// ribbon's This PC where it has none — a journey launched into its own page (<c>--openTab</c>) starts with that page
    /// alone, and its other scenarios open files from a browser.
    /// </summary>
    protected void BringFileBrowserForward()
    {
        if (MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("DirectoryTree")) is { IsOffscreen: false }) return;

        if (MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("TabItem_FileSystem")) is { } tab) tab.Click();
        else MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Ribbon_This PC"))?.Click();
        Wait.UntilInputIsProcessed();
    }

    protected void SetText(string automationId, string value)
    {
        var box = WaitForId(automationId, 5);
        Assert.IsNotNull(box, $"Text box '{automationId}' not found.");
        box!.AsTextBox().Text = value;
    }

    /// <summary>
    /// The on-screen control carrying <paramref name="automationId"/>. With two tabs of one kind open, the one behind keeps
    /// its controls in the automation tree, off screen — and may be found first, so the first match is taken only when it
    /// is on screen, and the rest are looked through when it is not.
    /// </summary>
    protected AutomationElement? WaitForId(string automationId, int seconds = 5)
        => WaitFor(() =>
        {
            var first = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
            if (first is null || !first.IsOffscreen) return first;
            return MainWindow.FindAllDescendants(cf => cf.ByAutomationId(automationId)).FirstOrDefault(element => !element.IsOffscreen) ?? first;
        }, seconds);

    protected AutomationElement? WaitForName(string name, int seconds = 5)
        => WaitFor(() => MainWindow.FindFirstDescendant(cf => cf.ByName(name)), seconds);

    protected static AutomationElement? WaitFor(Func<AutomationElement?> find, int seconds)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            AutomationElement? el = null;
            try { el = find(); } catch { /* tree churned — retry */ }
            if (el is not null && !el.IsOffscreen) return el;
            System.Threading.Thread.Sleep(120);
        }
        return null;
    }

    /// <summary>
    /// True once no on-screen element carries <paramref name="automationId"/> — for asserting that a
    /// modal actually went away. Only meaningful for ids on real controls (which have automation peers);
    /// on a Border or a panel this would "pass" by finding nothing either way.
    /// </summary>
    protected bool WaitForGone(string automationId, int seconds = 4)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            AutomationElement? el = null;
            try { el = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId)); }
            catch { /* tree churned — retry */ }
            if (el is null || el.IsOffscreen) return true;
            System.Threading.Thread.Sleep(120);
        }
        return false;
    }

    protected static bool WaitForFs(Func<bool> condition, int seconds = 5)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            // A window torn down while the tree is walked — a web page's, as its tab closes — ends the walk with an error: not yet.
            try { if (condition()) return true; }
            catch (System.Runtime.InteropServices.COMException) { }
            System.Threading.Thread.Sleep(150);
        }
        return condition();
    }

    /// <summary>
    /// <paramref name="name"/>'s row in the file list, scrolled into view, made the selection a page acts on: clicked, unless it is the
    /// selection already — the one selected row clicked again lets the selection go, as the file pane means it to.
    /// </summary>
    protected bool SelectInFileList(string name, int seconds = 30)
    {
        var cell = FindInFileList(name, seconds);
        if (cell is null) return false;

        var row = cell;
        while (row is not null && row.ControlType != FlaUI.Core.Definitions.ControlType.DataItem) row = row.Parent;
        if (row?.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true) return true;

        cell.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>
    /// <paramref name="name"/>'s cell in the file list, on screen. The list virtualises its rows, so a folder longer than the
    /// window holds only the rows near its scroll position: when the name is not among them, the list is scrolled from the
    /// top a page at a time until it is. How many rows fit depends on the screen the journey runs on, never on the folder. Scoped to the list on purpose: a window-wide search by name also matches the folder tree, whose node may be off screen, where a click lands on the desktop.
    /// </summary>
    protected AutomationElement? FindInFileList(string name, int seconds = 30)
    {
        var list = WaitForId("FileListView", seconds);
        if (list is null) return null;

        AutomationElement? Shown(int wait) => WaitFor(() => list.FindFirstDescendant(cf => cf.ByName(name)), wait);

        var cell = Shown(Math.Min(seconds, 3)) ?? (OpenStackHolding(name, 1) ? Shown(1) : null);
        if (cell is null && list.Patterns.Scroll.PatternOrDefault is { } scroll && scroll.VerticallyScrollable.Value)
        {
            scroll.SetScrollPercent(-1, 0);   // -1: leave the horizontal position as it is
            Wait.UntilInputIsProcessed();
            cell = Shown(1);
            while (cell is null && scroll.VerticalScrollPercent.Value < 99.0)
            {
                scroll.Scroll(FlaUI.Core.Definitions.ScrollAmount.NoAmount, FlaUI.Core.Definitions.ScrollAmount.LargeIncrement);
                Wait.UntilInputIsProcessed();
                cell = Shown(1);
            }
        }
        cell?.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
        return cell;
    }

    /// <summary>
    /// Waits for <paramref name="fileName"/> to be listed, opening the stack Smart gathered it into where it is in one: files named alike are
    /// one row until its chevron opens them beneath it. Returns whether a stack was opened.
    /// </summary>
    protected bool OpenStackHolding(string fileName, int seconds = 5)
    {
        if (WaitForId("FileListView", seconds) is not { } list) return false;

        static string Shape(string name) => System.Text.RegularExpressions.Regex.Replace(name, "[0-9]+", "#");

        AutomationElement? stack = null;
        WaitFor(() => list.FindFirstDescendant(cf => cf.ByName(fileName))
                      ?? (stack = list.FindAllDescendants(cf => cf.ByAutomationId("FileList_StackToggle"))
                                      .FirstOrDefault(toggle => Shape(toggle.Name.Split(" \u2013 ")[0]) == Shape(fileName))), seconds);
        if (stack is null) return false;

        stack.AsButton().Invoke();
        Wait.UntilInputIsProcessed();
        return true;
    }
}
