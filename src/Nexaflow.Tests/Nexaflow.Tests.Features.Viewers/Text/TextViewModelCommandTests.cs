using Nexaflow.IO.Common;
using System.Linq;
using Nexaflow.Features.Common;
using Nexaflow.Features.Text.ViewModels;
using Nexaflow.Markdown.Editing;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Text;

/// <summary>
/// Headless command/state logic behind the Text toolbar &amp; split panel — the view toggles and
/// split-mode wiring that need no file load. Reading and editing a file are covered by
/// <see cref="TextViewModelTests"/>; the interactive controls are exercised end-to-end by the UI
/// journey. Everything here runs synchronously on the test thread.
/// </summary>
[TestClass]
public class TextViewModelCommandTests
{
    private static TextViewModel Make()
        => new("nonexistent.txt", Substitute.For<IShellServices>(), VirtualFileSystem.Instance) { IsMonitoring = false };

    [TestMethod]
    [CoversNode("text-viewer-split")]
    [CoversNode("text-viewer-split-close")]
    public void ToggleSplitPanel_FlipsOpenState()
    {
        using var vm = Make();
        Assert.IsFalse(vm.IsSplitPanelOpen);

        vm.ToggleSplitPanelCommand.Execute(null);
        Assert.IsTrue(vm.IsSplitPanelOpen);

        vm.ToggleSplitPanelCommand.Execute(null);   // the same toggle closes the panel
        Assert.IsFalse(vm.IsSplitPanelOpen);
    }

    [TestMethod]
    [CoversNode("text-viewer-split")]
    [CoversNode("text-viewer-split-mode")]
    [CoversNode("text-viewer-split-value")]
    public void SelectedSplitMode_ByLineCount_SetsLineHintAndDefault()
    {
        using var vm = Make();
        var byLines = vm.SplitModes.First(m => m.Label == "By line count");

        vm.SelectedSplitMode = byLines;

        Assert.AreEqual("Lines per file", vm.SplitValueHint);
        Assert.AreEqual("1000", vm.SplitValue);
    }

    [TestMethod]
    [CoversNode("text-viewer-split")]
    [CoversNode("text-viewer-split-mode")]
    [CoversNode("text-viewer-split-value")]
    public void SelectedSplitMode_BySize_SetsMegabyteHintAndDefault()
    {
        using var vm = Make();
        var bySize = vm.SplitModes.First(m => m.Label == "By size (MB)");

        vm.SelectedSplitMode = bySize;

        Assert.AreEqual("Megabytes per file", vm.SplitValueHint);
        Assert.AreEqual("10", vm.SplitValue);
    }

    [TestMethod]
    [CoversNode("text-viewer-split")]
    [CoversNode("text-viewer-split-mode")]
    [CoversNode("text-viewer-split-value")]
    public void SelectedSplitMode_ByRegex_SetsRegexHintAndDefault()
    {
        using var vm = Make();
        var byRegex = vm.SplitModes.First(m => m.Label == "At lines matching regex");

        vm.SelectedSplitMode = byRegex;

        Assert.AreEqual("Regex — new file at each match", vm.SplitValueHint);
        Assert.AreEqual("^", vm.SplitValue);
    }

    [TestMethod]
    [CoversNode("text-viewer-editing-toggle")]
    [CoversNode("editing")]
    public void ToggleEditing_EntersThenExitsEditMode()
    {
        using var vm = Make();   // no file to hold → editing starts at once, and nothing written means no prompt to leave it
        Assert.IsFalse(vm.IsEditing);
        Assert.IsTrue(vm.IsReadOnly, "a file opens read-only");

        vm.ToggleEditingCommand.Execute(null);
        Assert.IsTrue(vm.IsEditing, "first toggle switches the 'Edit' button into the 'Editing' state");
        Assert.IsFalse(vm.IsReadOnly);

        vm.ToggleEditingCommand.Execute(null);   // not dirty → exits without a discard prompt
        Assert.IsFalse(vm.IsEditing, "toggling again leaves edit mode");
        Assert.IsTrue(vm.IsReadOnly);
    }

    [TestMethod]
    [CoversNode("text-viewer-monitor")]
    public void ToggleMonitoring_FlipsFlag_AndIsSafeWithoutFile()
    {
        using var vm = Make();   // path doesn't exist → StartMonitoring is a guarded no-op
        Assert.IsFalse(vm.IsMonitoring);

        vm.ToggleMonitoringCommand.Execute(null);
        Assert.IsTrue(vm.IsMonitoring);

        vm.ToggleMonitoringCommand.Execute(null);
        Assert.IsFalse(vm.IsMonitoring);
    }

    [TestMethod]
    [CoversNode("text-viewer-linenumbers")]
    [CoversNode("text-viewer-wordwrap")]
    public void DisplayToggles_DefaultToLineNumbersOnAndWrapOff()
    {
        using var vm = Make();
        Assert.IsTrue(vm.ShowLineNumbers);
        Assert.IsFalse(vm.WordWrap);

        vm.ShowLineNumbers = false;
        vm.WordWrap        = true;

        Assert.IsFalse(vm.ShowLineNumbers);
        Assert.IsTrue(vm.WordWrap);
    }

    [TestMethod]
    [CoversNode("text-viewer-find")]
    [CoversNode("text-viewer-clear-search")]
    public void CancelSearch_ResetsSearchState()
    {
        using var vm = Make();

        vm.CancelSearchCommand.Execute(null);

        Assert.IsFalse(vm.IsSearchActive);
        Assert.AreEqual(0, vm.SearchMatchCount);
        Assert.AreEqual(string.Empty, vm.CurrentSearchTerm);
        Assert.AreEqual(0, vm.MiniMapMarks.Count);
        Assert.AreEqual(0, vm.Editor.Marks.Mark(new ContentMarkRequest(vm.Editor.Written, 0, vm.Editor.Written.LengthWritten)).Count, "nothing is marked");
    }
}
