using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Point = System.Drawing.Point;

namespace Nexaflow.Tests.UIJourneys.MouseJourneys;

/// <summary>
/// A user of the mouse opens every sample file from the file pane (<see cref="SampleSweepJourney"/>): wheels the list until the file's
/// row is in view and double-clicks it, closes a viewer by its tab's ✕, and comes back to the file pane by its tab.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("win-file-system")]
public class MouseViewerJourneyTests : SampleSweepJourney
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

    protected override void GoToFolder(string folder) => NavigateFileBrowserTo(folder);

    /// <summary>The file pane's tab clicked forward, as a user returns to it from a viewer.</summary>
    protected override bool ReturnToTheFilePane()
    {
        var tab = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("TabItem_FileSystem"));
        if (tab is null) return false;
        tab.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>
    /// The row of <paramref name="name"/> wheeled into the list, as a user scrolls to it, then double-clicked on its name: wholly in,
    /// clear of the room a horizontal scroll bar takes, or as far in as the wheel brings it — the last rows of a folder can go no
    /// further. A row not drawn yet is looked for down the list, then back up once the list goes no further. A row is found again
    /// after every turn of the wheel: the list hands its rows on to other files as it scrolls.
    /// </summary>
    protected override bool OpenRow(string name)
    {
        var list = WaitForId("FileListView", 5);
        if (list is null) return false;
        OpenStackHolding(name, 1);

        double? wasAt = null;
        var seekingDown = true;
        string? firstShown = null;
        for (var turns = 0; turns < 400; turns++)
        {
            int towards;
            if (Row(name, list) is { } row)
            {
                var r = row.BoundingRectangle;
                var (inside, below) = Where(row, list);
                var asFarAsItGoes = wasAt == r.Top && r.Top + r.Height / 2 < list.BoundingRectangle.Bottom;
                if (inside || asFarAsItGoes)
                {
                    Mouse.MoveTo(new Point(r.X + Math.Min(60, r.Width / 2), r.Y + (r.Height / 2)));
                    Mouse.DoubleClick();
                    Wait.UntilInputIsProcessed();
                    return true;
                }
                wasAt = r.Top;
                towards = below ? -1 : 1;
            }
            else
            {
                // Not drawn: the list is wheeled on, down first, and turned back once a turn draws the same rows.
                var first = DrawnRowNames(list);
                if (first is not null && first == firstShown)
                {
                    if (!seekingDown) return false;
                    seekingDown = false;
                }
                firstShown = first;
                towards = seekingDown ? -1 : 1;
            }

            Mouse.MoveTo(new Point(list.BoundingRectangle.X + (list.BoundingRectangle.Width / 2), list.BoundingRectangle.Y + (list.BoundingRectangle.Height / 2)));
            Mouse.Scroll(towards);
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

    /// <summary>The names of the rows the list draws, to tell whether a turn of the wheel moved it: rows drawn past the view can stay put a turn.</summary>
    private static string DrawnRowNames(AutomationElement list)
        => string.Join("\n", list.FindAllDescendants(cf => cf.ByControlType(ControlType.DataItem)).Select(row => row.Name));

    /// <summary>Whether a row stands wholly inside the list, clear of its headers and its scroll bar — and if not, whether it is below.</summary>
    private static (bool Inside, bool Below) Where(AutomationElement row, AutomationElement list)
    {
        var (r, l) = (row.BoundingRectangle, list.BoundingRectangle);
        var top = list.FindFirstChild(cf => cf.ByControlType(ControlType.Header))?.BoundingRectangle.Bottom ?? l.Top;
        var bottom = l.Bottom - 18;
        return (r.Top >= top && r.Bottom <= bottom && r.Height > 0, r.Bottom > bottom);
    }

    /// <summary>The viewer's tab — the one in front — closed by its ✕, the pointer brought over it first, as the ✕ shows only then.</summary>
    protected override bool CloseTheViewer(string viewerId)
    {
        var tab = MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem))
                            .FirstOrDefault(item => item.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true
                                                    && item.Properties.AutomationId.ValueOrDefault != "TabItem_FileSystem");
        if (tab?.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button)) is not { } close) return false;
        var id = tab.Properties.AutomationId.ValueOrDefault;

        var t = tab.BoundingRectangle;
        Mouse.MoveTo(new Point(t.X + (t.Width / 2), t.Y + (t.Height / 2)));
        // A web page's tab takes the page's own title once that is read, and its ✕ moves as it does: it is pressed once it stands still.
        System.Drawing.Rectangle? stood = null;
        WaitForFs(() =>
        {
            var now = close.BoundingRectangle;
            var still = stood == now;
            stood = now;
            return still;
        }, 3);
        close.Click();
        Wait.UntilInputIsProcessed();
        return WaitForGone(id ?? "", 5);
    }
}
