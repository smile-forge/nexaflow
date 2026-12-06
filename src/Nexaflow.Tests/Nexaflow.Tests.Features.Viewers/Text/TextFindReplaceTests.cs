using Nexaflow.IO.Common;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Text.ViewModels;
using Nexaflow.Markdown.Editing;
using Nexaflow.Tests.Features.Infrastructure;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using Nexaflow.Localization;

namespace Nexaflow.Tests.Features.Text;

/// <summary>
/// The Notepad-parity editor affordances layered on top of the existing search engine: the Find &amp; Replace
/// bar (open/close, match-case, regex, replace), Go-to-line, editor zoom, and undo that starts from what was
/// read. Cases that load a file run under <see cref="AsyncPump"/>, so what the page awaits comes back to one
/// thread; the ones that set a live find field drain the ~250 ms live-search debounce before the pump completes
/// so no continuation is posted after it closes.
/// </summary>
[TestClass]
public class TextFindReplaceTests
{
    private static string WriteTemp(string content)
    {
        var path = Path.Combine(TestTemp.Root, $"textfr_{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    /// <summary>A shell whose RunOnUiAsync does its work at once — a substitute alone would no-op the UI-marshalled replace path.</summary>
    private static IShellServices RunningShell() => UiRunningShell.Over(Substitute.For<IShellServices>());

    /// <summary>A page over no file, its time held still unless the test moves it: no search starts by itself.</summary>
    private static TextViewModel Make(IShellServices? shell = null)
        => new("nonexistent.txt", shell ?? Substitute.For<IShellServices>(), VirtualFileSystem.Instance, ContentFileWindow.DefaultSize, new SteppedClock()) { IsMonitoring = false };

    /// <summary>A page over <paramref name="path"/>, its time held still unless the test moves it with <paramref name="clock"/>.</summary>
    private static TextViewModel Make(string path, IShellServices? shell = null, SteppedClock? clock = null)
        => new(path, shell ?? Substitute.For<IShellServices>(), VirtualFileSystem.Instance, ContentFileWindow.DefaultSize, clock ?? new SteppedClock()) { IsMonitoring = false };

    // ── Find bar open / close ───────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("text-viewer-searchbar")]
    public void OpenFind_And_OpenReplace_ToggleBarState()
    {
        using var vm = Make();
        Assert.IsFalse(vm.IsFindBarOpen);

        vm.OpenFindCommand.Execute(null);
        Assert.IsTrue(vm.IsFindBarOpen);
        Assert.IsFalse(vm.IsReplaceVisible, "Ctrl+F opens the bar in find-only mode");

        vm.OpenReplaceCommand.Execute(null);
        Assert.IsTrue(vm.IsFindBarOpen);
        Assert.IsTrue(vm.IsReplaceVisible, "Ctrl+H reveals the replace row");

        vm.CloseFindBarCommand.Execute(null);
        Assert.IsFalse(vm.IsFindBarOpen);
        Assert.IsFalse(vm.IsReplaceVisible);
        Assert.IsFalse(vm.IsSearchActive, "closing the bar clears the active search");
    }

    [TestMethod]
    [CoversNode("text-viewer-searchbar")]
    public void ToggleFind_OpensThenCloses()
    {
        using var vm = Make();
        Assert.IsFalse(vm.IsFindBarOpen);

        vm.ToggleFindCommand.Execute(null);
        Assert.IsTrue(vm.IsFindBarOpen, "the toolbar Find button opens the bar");

        vm.ToggleFindCommand.Execute(null);
        Assert.IsFalse(vm.IsFindBarOpen, "clicking Find again closes the bar");
    }

    // ── Match case ──────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("text-viewer-match-case")]
    public void MatchCase_MakesSearchCaseSensitive() => AsyncPump.Run(async () =>
    {
        var path = WriteTemp("Foo\nfoo\nFOO\nbar");
        try
        {
            using var vm = Make(path);
            await vm.LoadAsync(CancellationToken.None);

            await vm.SearchConventionalAsync("foo");
            Assert.AreEqual(3, vm.SearchMatchCount, "case-insensitive by default matches all three");

            vm.MatchCase = true;
            await vm.SearchConventionalAsync("foo");
            Assert.AreEqual(1, vm.SearchMatchCount, "match-case narrows to the exact-case line");
        }
        finally { File.Delete(path); }
    });

    [TestMethod]
    [CoversNode("text-viewer-searchbar")]
    public void EachWordTyped_IsFoundWhereverItIsWritten() => AsyncPump.Run(async () =>
    {
        var path = WriteTemp("the lazy dog 130000\nline 130000\na dog\nnothing here\n");
        try
        {
            var clock = new SteppedClock();
            using var vm = Make(path, clock: clock);
            await vm.LoadAsync(CancellationToken.None);

            // Typed, the search runs once typing pauses: the pause is the clock's, moved on here, and the search it starts awaited.
            vm.FindText = "dog 130000";
            Assert.AreEqual(0, vm.SearchMatchCount, "nothing is searched for while typing has not paused");
            clock.Advance(TimeSpan.FromSeconds(1));
            await vm.Settled;

            Assert.AreEqual(4, vm.SearchMatchCount, "every dog and every 130000 is found — two on the line holding both, one on each holding either — not only the line holding both");
        }
        finally { File.Delete(path); }
    });

    [TestMethod]
    [Timeout(60_000, CooperativeCancellation = true)]
    [CoversNode("text-viewer-searchbar")]
    public void ALineHalfWayDownALargeFile_IsFound() => AsyncPump.Run(async () =>
    {
        var text = new StringBuilder();
        for (var line = 1; line <= 600_000; line++) text.Append($"{line:0000000}  The quick brown fox jumps over the lazy dog, line {line} of the sample.\n");
        var path = WriteTemp(text.ToString());

        try
        {
            using var vm = Make(path, RunningShell());
            await vm.LoadAsync(CancellationToken.None);

            await vm.SearchConventionalAsync("line 300000 of");
            Assert.AreEqual(1, vm.SearchMatchCount, "the one line that says it was not found");
        }
        finally { File.Delete(path); }
    });

    // ── Regex ───────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("text-viewer-regex")]
    public void RegexSearch_Matches_AndSurfacesInBar() => AsyncPump.Run(async () =>
    {
        var path = WriteTemp("foo\nfooo\nbar\nfoooo");
        try
        {
            using var vm = Make(path);
            await vm.LoadAsync(CancellationToken.None);

            await vm.SearchRegexAsync("fo{3,}");   // 3+ o's → "fooo", "foooo"
            Assert.AreEqual(2, vm.SearchMatchCount);
            Assert.IsTrue(vm.IsFindBarOpen, "running a search opens the bar");
            Assert.IsTrue(vm.UseRegex, "the bar reflects that this was a regex search");
            Assert.AreEqual("fo{3,}", vm.FindText, "the bar's find field shows the pattern");
        }
        finally { File.Delete(path); }
    });

    // ── Replace ─────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("text-viewer-replace")]
    public void ReplaceAll_ReplacesEveryMatch_AutoEntersEditing() => AsyncPump.Run(async () =>
    {
        var path = WriteTemp("foo\nbar\nfoo\nfoo");
        try
        {
            using var vm = Make(path, RunningShell());
            await vm.LoadAsync(CancellationToken.None);

            vm.FindText    = "foo";
            vm.ReplaceText = "X";
            await vm.ReplaceAllCommand.ExecuteAsync(null);

            Assert.IsTrue(vm.IsEditing, "Replace All auto-enters editing on an editable file");
            Assert.IsTrue(vm.IsDirty);
            Assert.AreEqual("X\nbar\nX\nX", vm.Document.ToString());

            vm.Document.Undo(vm.Editor.State);
            Assert.AreEqual("foo\nbar\nfoo\nfoo", vm.Document.ToString(), "Replace All is one step to take back");
        }
        finally { File.Delete(path); }
    });

    [TestMethod]
    [CoversNode("text-viewer-replace")]
    public void ReplaceCurrent_ReplacesOnlyTheCurrentMatch() => AsyncPump.Run(async () =>
    {
        var path = WriteTemp("foo\nbar\nfoo");
        try
        {
            using var vm = Make(path);
            await vm.LoadAsync(CancellationToken.None);

            await vm.SearchConventionalAsync("foo");   // matches lines 1 and 3; current = line 1
            Assert.AreEqual(2, vm.SearchMatchCount);

            vm.ReplaceText = "X";
            await vm.ReplaceCurrentCommand.ExecuteAsync(null);

            Assert.AreEqual("X\nbar\nfoo", vm.Document.ToString(), "only the current match is replaced");
            Assert.IsTrue(vm.IsEditing, "replacing starts editing");
            Assert.IsTrue(vm.IsDirty);
            Assert.AreEqual(1, vm.SearchMatchCount, "the remaining-match count updates");
        }
        finally { File.Delete(path); }
    });

    // ── Go to line ──────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("text-viewer-goto-line")]
    public void GoToLine_GoesToTheLineWritten_AndOffersNothingForTextThatNamesNone() => AsyncPump.Run(async () =>
    {
        var path = WriteTemp("one\ntwo\nthree\nfour\nfive");
        try
        {
            using var vm = new TextViewModel(path, Substitute.For<IShellServices>(), VirtualFileSystem.Instance) { IsMonitoring = false };
            await vm.LoadAsync(CancellationToken.None);

            var asked = 0;
            vm.GoToLineRequested += () => asked++;
            vm.GoToLineText = "stale";
            vm.AskGoToLineCommand.Execute(null);
            Assert.AreEqual(1, asked, "Go to line asks the view to open its box");
            Assert.AreEqual(string.Empty, vm.GoToLineText, "the box opens empty");
            StringAssert.Contains(vm.GoToLinePrompt, "5", "the box names the last line");

            foreach (var none in new[] { "", "   ", "not-a-number", "0", "-3" })
            {
                vm.GoToLineText = none;
                Assert.IsFalse(vm.GoToLineCommand.CanExecute(null), $"'{none}' names no line, so there is nothing to go to");
            }

            vm.GoToLineText = "3";
            Assert.IsTrue(vm.GoToLineCommand.CanExecute(null));
            vm.GoToLineCommand.Execute(null);
            Assert.AreEqual(2, vm.Document.Current.LineOf(vm.Editor.Caret), "the caret goes to the requested line");
            Assert.AreEqual(vm.Document.Current.OffsetOf(2), vm.Editor.Caret, "at its start");
            Assert.AreEqual(string.Empty, vm.GoToLineText, "and the box is emptied once it is gone to");

            vm.GoToLineText = "99";
            vm.GoToLineCommand.Execute(null);
            Assert.AreEqual(4, vm.Document.Current.LineOf(vm.Editor.Caret), "a line past the last is the last");
        }
        finally { File.Delete(path); }
    });

    [TestMethod]
    [CoversNode("text-viewer-status-caret")]
    public void CaretText_SaysTheCaretsLineAndColumn_AsItMoves() => AsyncPump.Run(async () =>
    {
        var path = WriteTemp("one\ntwo\nthree\nfour\nfive");
        try
        {
            using var vm = new TextViewModel(path, Substitute.For<IShellServices>(), VirtualFileSystem.Instance) { IsMonitoring = false };
            await vm.LoadAsync(CancellationToken.None);
            Assert.AreEqual(Str.Format("Text.Viewer.Status.CaretFormat", "1", "1"), vm.CaretText, "a file opens with the caret at its start");

            var said = new List<string>();
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TextViewModel.CaretText)) said.Add(vm.CaretText); };

            vm.Editor.MoveCaretTo(vm.Document.Current.OffsetOf(2) + 3);
            Assert.AreEqual(Str.Format("Text.Viewer.Status.CaretFormat", "3", "4"), vm.CaretText, "line three, after its fourth character's start");
            CollectionAssert.Contains(said, vm.CaretText, "and the status bar is told");
        }
        finally { File.Delete(path); }
    });

    // ── Zoom ────────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("text-viewer-zoom")]
    public void Zoom_StepsAndClampsWithinBounds()
    {
        using var vm = Make();
        Assert.AreEqual(100, vm.Zoom.Percent);
        CollectionAssert.Contains(vm.Zoom.Presets.ToArray(), 130, "130% is an offered preset");

        vm.Zoom.ZoomInCommand.Execute(null);
        Assert.AreEqual(110, vm.Zoom.Percent);

        vm.Zoom.ResetZoomCommand.Execute(null);
        Assert.AreEqual(100, vm.Zoom.Percent);

        vm.Zoom.Percent = 1000;  // clamps to the ceiling
        Assert.AreEqual(400, vm.Zoom.Percent);

        vm.Zoom.Percent = 5;     // clamps to the floor
        Assert.AreEqual(50, vm.Zoom.Percent);

        for (var i = 0; i < 100; i++) vm.Zoom.ZoomOutCommand.Execute(null);
        Assert.AreEqual(50, vm.Zoom.Percent, "Zoom Out never drops below the floor");
    }

    // ── Undo / redo ─────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("text-viewer-undo-redo")]
    public void Undo_StartsFromWhatWasRead_ThenTracksEdits() => AsyncPump.Run(async () =>
    {
        var path = WriteTemp("alpha\nbeta");
        try
        {
            using var vm = Make(path);
            await vm.LoadAsync(CancellationToken.None);
            Assert.IsFalse(vm.Document.CanUndo, "what was read is where undo starts, not a step of its own");

            await vm.ToggleEditingCommand.ExecuteAsync(null);
            vm.Document.Write(ContentChange.Write(0, 0, "X"));
            Assert.IsTrue(vm.Document.CanUndo, "an edit can be taken back");

            vm.Document.Undo(vm.Editor.State);
            Assert.AreEqual("alpha\nbeta", vm.Document.ToString(), "undo takes back the edit, and only the edit");
            Assert.IsTrue(vm.Document.CanRedo, "and it can be done again");
            Assert.IsFalse(vm.IsDirty, "taken back to what was read, there is nothing to save");
        }
        finally { File.Delete(path); }
    });
}
