using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.UIJourneys.Infrastructure;

/// <summary>
/// A user opening every sample file from the file pane, one after another, and seeing what opening its kind does
/// (<see cref="BundledFileMap"/>): it opens in its viewer, which is closed again, or the file pane goes into it and is taken back out
/// to the folder — and the app is still up after each. A viewer that opens only to say it cannot show the file is a failure too, but for a
/// sample made to be refused (<see cref="SampleFile.Refused"/>), which must be. A file opening runs or hands to another app is not opened. How the user gets
/// to a folder, opens a row, closes a viewer and comes back to the file pane is their own — a mouse user's or a keyboard user's — and
/// each suite's journey says which. Every file's outcome is gathered and reported together, so one that fails does not hide the rest.
/// </summary>
public abstract class SampleSweepJourney : FileSystemUiTestBase
{
    /// <summary>The file pane taken to <paramref name="folder"/>.</summary>
    protected abstract void GoToFolder(string folder);

    /// <summary>The row of <paramref name="name"/> found in the file list and opened; false where it could not be reached.</summary>
    protected abstract bool OpenRow(string name);

    /// <summary>The viewer in front, carrying <paramref name="viewerId"/>, closed; false where it stayed.</summary>
    protected abstract bool CloseTheViewer(string viewerId);

    /// <summary>The file pane brought in front again; false where its tab is gone.</summary>
    protected abstract bool ReturnToTheFilePane();

    /// <summary>Where a viewer that says on its own page why it cannot show a file says it; the others post an error message.</summary>
    private static readonly IReadOnlyDictionary<string, string> ProblemsOnThePage = new Dictionary<string, string>
    {
        ["Model3DView"] = "Model3D_Problem",
        ["SvgView"]     = "Svg_Problem",
        ["VideoView"]   = "Video_Problem",
        ["EmailView"]   = "Email_Problem",
        ["FontView"]    = "Font_Problem",
        ["Hdf5View"]    = "Hdf5_Problem",
    };

    /// <summary>Opens every file of <paramref name="sets"/> that opening shows in the app, and fails with every file that went wrong.</summary>
    protected void Sweep(IEnumerable<string> sets)
    {
        _ = TestSampleData.Root;
        Assert.IsNotNull(WaitForId("DirectoryTree", 30), "the file pane opens");

        var failures = new List<string>();
        var refused = new List<string>();
        foreach (var set in sets)
        {
            var files = TestSampleData.FileNames(set)
                                      .Select(name => (Name: name, Outcome: BundledFileMap.OutcomeOf(name)))
                                      .Where(file => file.Outcome is DoubleClickOutcome.OpensIn or DoubleClickOutcome.BrowsedInPlace)
                                      .ToList();
            if (files.Count == 0) continue;

            var folder = TestSampleData.Path(set);
            if (!Reach(folder, set, failures)) continue;

            foreach (var (name, outcome) in files)
            {
                var label = $"{set}/{name}";
                if (!ReturnToTheFilePane()) { failures.Add($"{label}: the file pane's tab is gone"); break; }
                if (!OpenRow(name)) { failures.Add($"{label}: its row could not be reached"); continue; }

                if (outcome is DoubleClickOutcome.OpensIn(var viewerId))
                {
                    var opened = WaitForId(viewerId, 15) is not null;
                    if (App.HasExited) { failures.Add($"{label} → {viewerId}: the app crashed opening it"); break; }
                    if (!opened) { failures.Add($"{label} → {viewerId}: did not open in its viewer"); continue; }
                    if (TestSampleData.IsRefused(set, name)) refused.Add(label);
                    else if (ProblemOnThePage(viewerId) is { } problem) failures.Add($"{label} → {viewerId}: opened, and says it cannot show it — {problem}");

                    if (!CloseTheViewer(viewerId)) failures.Add($"{label} → {viewerId}: its viewer did not close");
                }
                else
                {
                    var inside = WaitForCrumb(name, 15);
                    if (App.HasExited) { failures.Add($"{label}: the app crashed going into it"); break; }
                    if (!inside) failures.Add($"{label}: the file pane did not go into it");
                    if (!Reach(folder, set, failures)) break;
                }
                if (App.HasExited) { failures.Add($"{label}: the app crashed closing it"); break; }
            }
            if (App.HasExited) break;
        }

        Assert.IsFalse(App.HasExited, "the app crashed:\n" + string.Join("\n", failures));

        // A viewer is up before its file is read, so what it could not read it says afterwards: every message is read once the last file is closed.
        IReadOnlyList<string> told = [];
        WaitForFs(() => (told = ErrorsPosted()).Count >= refused.Count, 10);
        if (told.Count != refused.Count)
            failures.Add($"{told.Count} error message(s) for the {refused.Count} sample(s) made to be refused ({string.Join(", ", refused)}):\n  " + string.Join("\n  ", told));
        Assert.AreEqual(0, failures.Count, $"{failures.Count} file(s):\n" + string.Join("\n", failures));
    }

    /// <summary>Why the viewer in front says it cannot show its file, on its page; null where it says nothing.</summary>
    private string? ProblemOnThePage(string viewerId)
        => ProblemsOnThePage.TryGetValue(viewerId, out var id) && WaitForId(id, 0) is { } said ? said.Name : null;

    /// <summary>What each error message the app has posted says, newest first, read from its list of messages.</summary>
    private IReadOnlyList<string> ErrorsPosted()
    {
        AutomationElement? Heading() => MainWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text).And(cf.ByName("Notifications")));

        if (Heading() is null) WaitForId("NotificationsButton", 5)?.Click();
        if (WaitFor(Heading, 5)?.Parent is not { } panel) throw new AssertFailedException("the messages open");

        var said = panel.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(text => text.Name).ToList();
        return [.. said.Index().Where(line => line.Item == "Error" && line.Index + 1 < said.Count).Select(line => said[line.Index + 1])];
    }

    /// <summary>The file pane taken to <paramref name="folder"/>; a failure to get there is noted against <paramref name="set"/>.</summary>
    private bool Reach(string folder, string set, List<string> failures)
    {
        if (!ReturnToTheFilePane()) { failures.Add($"{set}: the file pane's tab is gone"); return false; }
        try
        {
            GoToFolder(folder);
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
}
