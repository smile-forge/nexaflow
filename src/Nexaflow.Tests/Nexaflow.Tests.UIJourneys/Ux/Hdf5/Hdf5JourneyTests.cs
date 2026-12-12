using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The HDF5 page does what it is for, end to end. The sample is opened through <b>Open in HDF5 viewer</b>: its tree filters to what
/// matches and back; a 3-D dataset lies on rows and columns with its first dimension held at an index typed for it; a wide dataset gets a
/// column window; a group shows its members; typing a row's index in a 1-D dataset goes to that row, read as it comes into view; the
/// details drawer closes and opens. Then the file is browsed in the file pane as the folder it reads as — its groups folders, its
/// datasets files.
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("hdf5")]
public class Hdf5JourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [CoversNode("hdf5-ui")]
    [JourneyCovers("node:hdf5-open-actions")]
    [JourneyCovers("node:hdf5-windowing")]
    [JourneyCovers("node:hdf5-vfs")]
    [JourneyCovers("node:hdf5-projection")]
    [JourneyCovers("node:winfs-path-query")]
    public void A_file_is_filtered_sliced_windowed_and_browsed_as_a_folder()
    {
        var folder = TestSampleData.Path("hdf5");
        var view = OpenFileVia(folder, "experiment.h5", "ShowHdf5Action", "Hdf5View");
        Assert.IsNotNull(view, "Hdf5View did not open via the 'Open in HDF5 viewer' action.");

        var tree = CheckPresent("Object tree", "Hdf5_Tree");
        Check("Filtering the tree by 'meas' leaves the measurements, not the metadata", () =>
            TypeInto("Hdf5_TreeFilter", "meas") && WaitForFs(() => TreeRow(tree, "metadata") is null && TreeRow(tree, "measurements") is not null, 3));
        Check("Clearing the filter brings every group back", () =>
            TypeInto("Hdf5_TreeFilter", string.Empty) && WaitForFs(() => TreeRow(tree, "metadata") is not null, 3));

        Check("A 3-D dataset opens in the table, on rows and columns", () =>
            SelectInTree(tree, "measurements", "frames") && WaitForId("Hdf5_Table", 5) is not null
            && WaitForId("Hdf5_SliceRowAxis", 3) is not null && WaitForId("Hdf5_SliceColAxis", 3) is not null);
        Check("An index typed for the held dimension holds it there", () => TypeIndex("Hdf5_SliceIndexBox0", "Hdf5_SliceIndex0", 2));

        Check("A dataset wider than the table gets a column window", () =>
            SelectInTree(tree, "measurements", "matrix") && WaitForFs(() => Exists("Hdf5_ColumnOffset"), 5));
        Check("A group shows its members", () => SelectInTree(tree, "metadata") && WaitForFs(() => Exists("Hdf5_GroupSummary"), 5));

        Check("A 1-D dataset opens", () => SelectInTree(tree, "measurements", "temperature"));
        Check("Typing an index goes to its row, read as it comes into view", () => TypeRowIndex("Hdf5_Table", "480"));
        Check("Its details show its storage and attributes", () =>
            WaitForFs(() => Exists("Hdf5_ObjectDetails") && Exists("Hdf5_StorageDetails") && Exists("Hdf5_Attributes"), 5));
        CheckDoes("Details toggle closes the drawer", "Hdf5_DetailsToggle", () => WaitForFs(() => !Exists("Hdf5_AttributeFilter"), 3));
        CheckDoes("Details toggle opens it again", "Hdf5_DetailsToggle", () => WaitForFs(() => Exists("Hdf5_AttributeFilter"), 3));

        // ── The file as a folder ──────────────────────────────────────────────
        Check("'>' and the file's group, typed in the AI bar, take the file pane into that group", () =>
        Return() && AskTheAiBar(">" + Path.Combine(folder, "experiment.h5", "measurements"))
            && WaitFor(() => WaitForId("Chrome_BreadcrumbBar", 1)?.FindFirstDescendant(cf => cf.ByName("measurements")), 10) is not null);
        Check("Its datasets are files: the temperature series reads as a NumPy file", () => FindInFileList("temperature.npy", 10) is not null);

        AssertJourney();
    }

    private bool Return()
    {
        if (MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("TabItem_FileSystem")) is not { } tab) return false;
        tab.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }

    private static AutomationElement? TreeRow(AutomationElement? tree, string name) =>
        tree?.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.TreeItem)));

    /// <summary>Types an index into a held dimension's box and Enter, then waits for the dimension's slider to stand at it.</summary>
    private bool TypeIndex(string boxId, string sliderId, int index)
    {
        var box = WaitFor(() => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(boxId)), 5);
        if (box?.FindFirstDescendant(cf => cf.ByControlType(ControlType.Edit)) is not { } edit) return false;
        edit.AsTextBox().Text = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        edit.Focus();
        Keyboard.Type(VirtualKeyShort.RETURN);
        Wait.UntilInputIsProcessed();

        var slider = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(sliderId));
        return slider is not null && WaitForFs(() => slider.Patterns.RangeValue.Pattern.Value.Value == index, 3);
    }

    /// <summary>Types a row's index into the table and waits for the row of that index to be in the grid, read past the first window.</summary>
    private bool TypeRowIndex(string gridId, string index)
    {
        if (WaitFor(() => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(gridId)), 5) is not { } grid) return false;
        grid.Focus();
        Keyboard.Type(index);
        Wait.UntilInputIsProcessed();
        return WaitForFs(() => grid.FindFirstDescendant(cf => cf.ByName(index).And(cf.ByControlType(ControlType.DataItem))) is not null, 5);
    }

    /// <summary>Expands each named row down the tree and selects the last, through the rows' own patterns.</summary>
    private bool SelectInTree(AutomationElement? tree, params string[] names)
    {
        if (tree is null) return false;
        AutomationElement scope = tree;
        AutomationElement? row = null;
        for (int i = 0; i < names.Length; i++)
        {
            var name = names[i];
            var within = scope;
            row = WaitFor(() => within.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.TreeItem))), 5);
            if (row is null) return false;
            if (i < names.Length - 1)
            {
                row.Patterns.ExpandCollapse.PatternOrDefault?.Expand();
                Wait.UntilInputIsProcessed();
                scope = row;
            }
        }
        row!.Patterns.SelectionItem.Pattern.Select();
        Wait.UntilInputIsProcessed();
        return true;
    }
}
