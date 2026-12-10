using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.KeyboardJourneys;

/// <summary>
/// A user of the keyboard alone opens every sample file from the file pane (<see cref="SampleSweepJourney"/>): Tabs to the AI bar and
/// types the folder's path, Tabs into the file list and walks it with the arrows to the file, opens it with Shift+Enter — a
/// double-click's keys — and closes its viewer with Ctrl+W. Nothing is clicked.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("win-file-system")]
public class KeyboardViewerJourneyTests : SampleSweepJourney
{
    /// <summary>A family with a launch of its own: markdown is a third of the corpus.</summary>
    private const string OwnLaunch = "markdown";

    /// <summary>The most Tab presses a control may be away: past this, the keyboard does not reach it.</summary>
    private const int TabReach = 60;

    [TestMethod]
    [JourneyCovers("viewer:sampled")]    // JourneySuiteLedger.SampledViewers: the corpus this sweeps
    public void Every_sample_file_opens_from_the_keyboard_in_its_viewer() =>
        Sweep(TestSampleData.SetNames.Where(set => set != OwnLaunch));

    [TestMethod]
    [SecondLaunch(SecondLaunchReason.OverTwoMinutes, "Markdown alone is about two minutes of the corpus, and the other families together run past that.")]
    public void Every_markdown_sample_opens_from_the_keyboard_in_its_viewer() => Sweep([OwnLaunch]);

    /// <summary>The AI bar reached with Tab, the folder's path typed into it and sent with Enter.</summary>
    protected override void GoToFolder(string folder)
    {
        Assert.IsTrue(TabTo("AiInputBox"), "Tab reaches the AI bar");
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type(folder);
        Keyboard.Type(VirtualKeyShort.RETURN);
        Assert.IsNotNull(WaitForId("NewMenuAction", 10), "the file pane went to the folder typed");
    }

    /// <summary>The file pane in front, as Ctrl+W leaves it once its viewer is closed.</summary>
    protected override bool ReturnToTheFilePane() => WaitForId("DirectoryTree", 5) is not null;

    /// <summary>
    /// The file list reached with Tab, its first row taken with Home, the arrow walked down to <paramref name="name"/>, and the row
    /// opened with Shift+Enter.
    /// </summary>
    protected override bool OpenRow(string name)
    {
        if (!TabTo("FileListView")) return false;
        Keyboard.Type(VirtualKeyShort.HOME);
        Wait.UntilInputIsProcessed();

        var list = WaitForId("FileListView", 2)!;
        for (var steps = 0; steps < 400; steps++)
        {
            if (SelectedName(list) == name)
            {
                Keyboard.TypeSimultaneously(VirtualKeyShort.SHIFT, VirtualKeyShort.RETURN);
                Wait.UntilInputIsProcessed();
                return true;
            }
            Keyboard.Type(VirtualKeyShort.DOWN);
            Wait.UntilInputIsProcessed();
        }
        return false;
    }

    /// <summary>The viewer in front closed with Ctrl+W.</summary>
    protected override bool CloseTheViewer(string viewerId)
    {
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_W);
        Wait.UntilInputIsProcessed();
        return WaitForGone(viewerId, 5);
    }

    /// <summary>The name of the row selected in <paramref name="list"/>, or null.</summary>
    private static string? SelectedName(AutomationElement list)
        => list.Patterns.Selection.PatternOrDefault?.Selection.ValueOrDefault?.FirstOrDefault() is { } row
               ? row.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Text))?.Name ?? row.Name
               : null;

    /// <summary>Tab pressed until the keyboard's focus is on, or inside, <paramref name="automationId"/>; false past <see cref="TabReach"/>.</summary>
    private bool TabTo(string automationId)
    {
        for (var presses = 0; presses <= TabReach; presses++)
        {
            if (FocusIsIn(automationId)) return true;
            Keyboard.Type(VirtualKeyShort.TAB);
            Wait.UntilInputIsProcessed();
        }
        return false;
    }

    /// <summary>Whether the element with the keyboard's focus is <paramref name="automationId"/>'s, or inside it.</summary>
    private bool FocusIsIn(string automationId)
    {
        for (var element = Automation.FocusedElement(); element is not null; element = element.Parent)
            if (element.Properties.AutomationId.ValueOrDefault == automationId) return true;
        return false;
    }
}
