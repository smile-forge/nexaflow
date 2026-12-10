using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.KeyboardJourneys;

/// <summary>
/// A user of the keyboard alone opens every sample file from the file pane (<see cref="SampleSweepJourney"/>) the way the window
/// means a keyboard to go: Ctrl+Tab to the AI bar to type the folder's path, Shift+F6 back to the file list beside it, the
/// file's name typed to go to its row (then an arrow, where a longer name begins with it), Enter to open it, and Ctrl+W to close its viewer. Nothing is clicked, and nothing is
/// walked to a control at a time.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("win-file-system")]
public class KeyboardViewerJourneyTests : SampleSweepJourney
{
    /// <summary>A family with a launch of its own: markdown is a third of the corpus.</summary>
    private const string OwnLaunch = "markdown";

    /// <summary>
    /// The most F6 presses one region of the window may be away from another: the ribbon, the bar above the page, its tabs, the
    /// folder tree, the file list and the AI bar. Past this, F6 does not reach it.
    /// </summary>
    private const int RegionReach = 6;

    [TestMethod]
    [JourneyCovers("viewer:sampled")]    // JourneySuiteLedger.SampledViewers: the corpus this sweeps
    public void Every_sample_file_opens_from_the_keyboard_in_its_viewer() =>
        Sweep(TestSampleData.SetNames.Where(set => set != OwnLaunch));

    [TestMethod]
    [SecondLaunch(SecondLaunchReason.OverTwoMinutes, "Markdown alone is about two minutes of the corpus, and the other families together run past that.")]
    public void Every_markdown_sample_opens_from_the_keyboard_in_its_viewer() => Sweep([OwnLaunch]);

    /// <summary>The AI bar reached with Ctrl+Tab, the folder's path typed into it and sent with Enter.</summary>
    protected override void GoToFolder(string folder)
    {
        if (!FocusIsIn("AiInputBox")) Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.TAB);
        Wait.UntilInputIsProcessed();
        Assert.IsTrue(Retry.WhileFalse(() => FocusIsIn("AiInputBox"), TimeSpan.FromSeconds(3)).Result, "Ctrl+Tab goes to the AI bar");

        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type(folder);
        Keyboard.Type(VirtualKeyShort.RETURN);
        Assert.IsNotNull(WaitForId("NewMenuAction", 10), "the file pane went to the folder typed");
    }

    /// <summary>The file pane in front, as Ctrl+W leaves it once its viewer is closed.</summary>
    protected override bool ReturnToTheFilePane() => WaitForId("DirectoryTree", 5) is not null;

    /// <summary>
    /// The file list reached with Shift+F6 — from the AI bar it is the region before — <paramref name="name"/> typed to go to its row,
    /// and the row opened with Enter.
    /// </summary>
    protected override bool OpenRow(string name)
    {
        if (!RegionTo("FileListView")) return false;
        var list = WaitForId("FileListView", 2);
        if (list is null) return false;

        // Typing goes to the first name from the keyboard's row beginning with it, as Explorer's list does — bundle.tar can stay on
        // bundle.tar.gz — and the arrows step to the name itself, Up when the name stopped on sorts after it.
        Keyboard.Type(name);
        Wait.UntilInputIsProcessed();
        if (!Retry.WhileFalse(() => SelectedName(list)?.StartsWith(name, StringComparison.OrdinalIgnoreCase) == true, TimeSpan.FromSeconds(5)).Result)
            return false;
        for (var steps = 0; steps < 10 && SelectedName(list) is { } on && on != name; steps++)
        {
            Keyboard.Type(string.Compare(on, name, StringComparison.OrdinalIgnoreCase) > 0 ? VirtualKeyShort.UP : VirtualKeyShort.DOWN);
            Wait.UntilInputIsProcessed();
        }
        if (SelectedName(list) != name) return false;

        Keyboard.Type(VirtualKeyShort.RETURN);
        Wait.UntilInputIsProcessed();
        return true;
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

    /// <summary>Shift+F6 pressed until the keyboard's focus is on, or inside, <paramref name="automationId"/>; false past <see cref="RegionReach"/>.</summary>
    private bool RegionTo(string automationId)
    {
        for (var presses = 0; presses <= RegionReach; presses++)
        {
            if (FocusIsIn(automationId)) return true;
            Keyboard.TypeSimultaneously(VirtualKeyShort.SHIFT, VirtualKeyShort.F6);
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
