using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;

using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Point = System.Drawing.Point;

namespace Nexaflow.Tests.UIJourneys.MouseJourneys;

/// <summary>
/// A user of the mouse opens every sample file from the file pane: wheels the list until the file's row is in view, double-clicks
/// it, and sees what a double-click on its kind does (<see cref="BundledFileMap"/>) — it opens in its viewer, whose tab the ✕
/// closes, or the file pane goes into it, and is taken back out — and the app is still up after each. A file a double-click runs or
/// hands to another app is not opened. Every file's outcome is gathered and reported together, so one that fails does not hide the
/// rest.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("win-file-system")]
public class MouseViewerJourneyTests : FileSystemUiTestBase
{
    /// <summary>A family with a launch of its own: markdown is a third of the corpus.</summary>
    private const string OwnLaunch = "markdown";

    [TestMethod]
    [JourneyCovers("viewer:sampled")]    // JourneySuiteLedger.SampledViewers: the corpus this sweeps
    public void Every_sample_file_opens_by_double_click_in_its_viewer() =>
        Sweep(TestSampleData.SetNames.Where(set => set != OwnLaunch));

    [TestMethod]
    [SecondLaunch(SecondLaunchReason.OverTwoMinutes, "Markdown alone is about two minutes of the corpus, and the other families together run past that.")]
    public void Every_markdown_sample_opens_by_double_click_in_its_viewer() => Sweep([OwnLaunch]);

    private void Sweep(IEnumerable<string> sets)
    {
        _ = TestSampleData.Root;
        Assert.IsNotNull(WaitForId("DirectoryTree", 30), "the file pane opens");

        var failures = new List<string>();
        foreach (var set in sets)
        {
            var files = TestSampleData.FileNames(set)
                                      .Select(name => (Name: name, Outcome: BundledFileMap.OutcomeOf(name)))
                                      .Where(file => file.Outcome is DoubleClickOutcome.OpensIn or DoubleClickOutcome.BrowsedInPlace)
                                      .ToList();
            if (files.Count == 0) continue;

            var folder = TestSampleData.Path(set);
            if (!GoTo(folder, set, failures)) continue;

            foreach (var (name, outcome) in files)
            {
                var label = $"{set}/{name}";
                if (!BringBackTheFilePane()) { failures.Add($"{label}: the file pane's tab is gone"); break; }
                if (!DoubleClickRow(name)) { failures.Add($"{label}: its row could not be brought into view"); continue; }

                if (outcome is DoubleClickOutcome.OpensIn(var viewerId))
                {
                    var opened = WaitForId(viewerId, 15) is not null;
                    if (App.HasExited) { failures.Add($"{label} → {viewerId}: the app crashed opening it"); break; }
                    if (!opened) { failures.Add($"{label} → {viewerId}: did not open in its viewer"); continue; }

                    if (!CloseTheTabInFront()) failures.Add($"{label} → {viewerId}: its tab's ✕ did not close it");
                }
                else
                {
                    var inside = WaitForCrumb(name, 15);
                    if (App.HasExited) { failures.Add($"{label}: the app crashed going into it"); break; }
                    if (!inside) failures.Add($"{label}: the file pane did not go into it");
                    if (!GoTo(folder, set, failures)) break;
                }
                if (App.HasExited) { failures.Add($"{label}: the app crashed closing it"); break; }
            }
            if (App.HasExited) break;
        }

        Assert.IsFalse(App.HasExited, "the app crashed:\n" + string.Join("\n", failures));
        Assert.AreEqual(0, failures.Count, $"{failures.Count} file(s):\n" + string.Join("\n", failures));
    }

    /// <summary>The file pane taken to <paramref name="folder"/>; a failure to get there is noted against <paramref name="set"/>.</summary>
    private bool GoTo(string folder, string set, List<string> failures)
    {
        if (!BringBackTheFilePane()) { failures.Add($"{set}: the file pane's tab is gone"); return false; }
        try
        {
            NavigateFileBrowserTo(folder);
            return true;
        }
        catch (Exception ex)
        {
            failures.Add($"{set}: could not go to its folder — {ex.Message.Split('\n')[0]}");
            return false;
        }
    }

    /// <summary>Whether the breadcrumb comes to show <paramref name="name"/>: the file pane has gone into it.</summary>
    private bool WaitForCrumb(string name, int seconds)
        => WaitFor(() => WaitForId("Chrome_BreadcrumbBar", 1)?.FindFirstDescendant(cf => cf.ByName(name)), seconds) is not null;

    /// <summary>The file pane's tab clicked forward, as a user returns to it from a viewer.</summary>
    private bool BringBackTheFilePane()
    {
        var tab = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("TabItem_FileSystem"));
        if (tab is null) return false;
        tab.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>
    /// The row of <paramref name="name"/> wheeled wholly into the list, as a user scrolls to it, then double-clicked on its name.
    /// A row is found again after every turn of the wheel: the list hands its rows on to other files as it scrolls.
    /// </summary>
    private bool DoubleClickRow(string name)
    {
        var list = WaitForId("FileListView", 5);
        if (list is null) return false;

        for (var turns = 0; turns < 60; turns++)
        {
            if (Row(name, list) is not { } row) return false;
            var (inside, below) = Where(row, list);
            if (inside)
            {
                var r = row.BoundingRectangle;
                Mouse.MoveTo(new Point(r.X + Math.Min(60, r.Width / 2), r.Y + (r.Height / 2)));
                Mouse.DoubleClick();
                Wait.UntilInputIsProcessed();
                return true;
            }

            Mouse.MoveTo(new Point(list.BoundingRectangle.X + (list.BoundingRectangle.Width / 2), list.BoundingRectangle.Y + (list.BoundingRectangle.Height / 2)));
            Mouse.Scroll(below ? -1 : 1);
            Wait.UntilInputIsProcessed();
        }
        return false;
    }

    private static AutomationElement? Row(string name, AutomationElement list)
    {
        var cell = list.FindFirstDescendant(cf => cf.ByName(name));
        while (cell is not null && cell.ControlType != ControlType.DataItem) cell = cell.Parent;
        return cell;
    }

    /// <summary>Whether a row stands wholly inside the list, clear of its headers and its scroll bar — and if not, whether it is below.</summary>
    private static (bool Inside, bool Below) Where(AutomationElement row, AutomationElement list)
    {
        var (r, l) = (row.BoundingRectangle, list.BoundingRectangle);
        var top = list.FindFirstChild(cf => cf.ByControlType(ControlType.Header))?.BoundingRectangle.Bottom ?? l.Top;
        var bottom = l.Bottom - 18;
        return (r.Top >= top && r.Bottom <= bottom && r.Height > 0, r.Bottom > bottom);
    }

    /// <summary>The tab in front closed by its ✕, the pointer brought over it first, as the ✕ shows only then.</summary>
    private bool CloseTheTabInFront()
    {
        var tab = MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem))
                            .FirstOrDefault(item => item.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true
                                                    && item.Properties.AutomationId.ValueOrDefault != "TabItem_FileSystem");
        if (tab?.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button)) is not { } close) return false;
        var id = tab.Properties.AutomationId.ValueOrDefault;

        var t = tab.BoundingRectangle;
        Mouse.MoveTo(new Point(t.X + (t.Width / 2), t.Y + (t.Height / 2)));
        close.Click();
        Wait.UntilInputIsProcessed();
        return WaitForGone(id ?? "", 5);
    }
}
