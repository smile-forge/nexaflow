using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Text.ViewModels;
using Nexaflow.Features.Text.Views;
using Nexaflow.IO.Common;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using NSubstitute;
using Nexaflow.Session;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Text page as the Avalonia shell draws it, on the shell's own application and themes: the file is read when the page is first
/// shown and not again when it moves, every control a journey names carries its AutomationId, the editing buttons come and go with
/// editing and follow what the surface can do, the find box steps through matches on Enter and gives the keyboard back to the text on
/// Esc, the go-to-line box drops from its button, and closing the page lets go of the file.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("text-viewer")]
public class TextViewTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("textview").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Sample(string text = "the quick fox\njumps over\nthe quick dog\nand rests\n")
    {
        var path = Path.Combine(_folder, "sample.txt");
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>A page over <paramref name="path"/>, its time held still unless the test moves it with <paramref name="clock"/>.</summary>
    private static TextViewModel Page(string path, SteppedClock? clock = null, long? copyRoom = null)
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        shell.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        return new TextViewModel(path, shell, VirtualFileSystem.Instance, ContentFileWindow.DefaultSize, clock ?? new SteppedClock(), copyRoom) { IsMonitoring = false };
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1400, Height = 800, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>
    /// Turns the dispatcher until <paramref name="done"/> holds — so many turns of it, not so much time, so a busy machine takes the same
    /// steps as an idle one.
    /// </summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var turn = 0; turn < 50 && !done(); turn++)
        {
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            Settle(window);
        }

        Assert.IsTrue(done(), because);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static NexaTextSurface Surface(Control view) => view.GetVisualDescendants().OfType<NexaTextSurface>().Single();

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(TextView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(TextViewModel));

    [TestMethod]
    [CoversNode("text-viewer-toolbar")]
    public void TheView_CarriesTheIdsItsJourneyAndHelpPageName_AndTheEditingOnesOnlyWhileEditing() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Sample());
        var view = new TextView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        CollectionAssert.IsSubsetOf(new[]
        {
            "TextView", "Text_Encoding", "Text_EditToggle", "Text_Find", "Text_FindMenu", "Text_GoToLine", "Text_LineNumbers",
            "Text_WordWrap", "Text_Copy", "Text_Monitor", "Text_SplitToggle", "Text_ZoomLabel",
        }, Ids(view).ToArray());
        foreach (var editing in new[] { "Text_Save", "Text_Undo", "Text_Redo", "Text_Cut", "Text_Paste" })
            Assert.IsFalse(Ids(view).Contains(editing), $"{editing} is editing's, and the page opens read-only");

        await page.ToggleEditingCommand.ExecuteAsync(null);
        Settle(window);
        CollectionAssert.IsSubsetOf(new[] { "Text_Save", "Text_Undo", "Text_Redo", "Text_Cut", "Text_Paste" }, Ids(view).ToArray());

        page.OpenReplaceCommand.Execute(null);
        page.ToggleSplitPanelCommand.Execute(null);
        Settle(window);
        CollectionAssert.IsSubsetOf(new[]
        {
            "Text_FindBox", "Text_MatchCase", "Text_UseWildcards", "Text_UseRegex", "Text_FindPrevious", "Text_FindNext", "Text_CloseFind",
            "Text_ReplaceBox", "Text_Replace", "Text_ReplaceAll", "Text_SplitMode", "Text_SplitValue", "Text_SplitNow", "Text_SplitClose",
        }, Ids(view).ToArray());

        await page.ToggleEditingCommand.ExecuteAsync(null);
        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("editing")]
    public void TheClipboardAndHistoryButtons_FollowWhatTheSurfaceCanDo() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Sample());
        var view = new TextView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);
        await page.ToggleEditingCommand.ExecuteAsync(null);
        Settle(window);

        Assert.IsFalse(Named<Button>(view, "Text_Cut").IsEffectivelyEnabled, "nothing is picked out, so there is nothing to cut");
        Assert.IsFalse(Named<Button>(view, "Text_Undo").IsEffectivelyEnabled, "nothing has been written yet");

        Surface(view).SelectAll();
        Settle(window);
        Assert.IsTrue(Named<Button>(view, "Text_Cut").IsEffectivelyEnabled);
        Assert.IsTrue(Named<Button>(view, "Text_Copy").IsEffectivelyEnabled);

        Surface(view).Write(Nexaflow.Markdown.Editing.ContentChange.Write(0, 3, "a"));
        Settle(window);
        Assert.IsTrue(Named<Button>(view, "Text_Undo").IsEffectivelyEnabled, "a step was written, so it can be taken back");

        Named<Button>(view, "Text_Undo").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        StringAssert.StartsWith(page.Document.Current.ToString(), "the quick fox", "the button takes the step back");

        await page.ToggleEditingCommand.ExecuteAsync(null);
        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("text-viewer-linenumbers")]
    public void TheLineNumbers_ComeAndGoWithTheirToggle() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Sample());
        var view = new TextView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        var numbers = Surface(view).LeadingMargins.OfType<LineNumberMargin>().Single();
        Assert.IsTrue(numbers.IsEffectivelyVisible && numbers.Bounds.Width > 0, "line numbers are on when a file opens");

        page.ShowLineNumbers = false;
        Settle(window);
        Assert.IsFalse(numbers.IsEffectivelyVisible, "and the toggle takes them away");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("text-viewer-find-nav")]
    public void EnterInTheFindBox_StepsToTheNextMatch_AndEscGivesTheKeyboardBackToTheText() => HeadlessShell.RunAsync(async () =>
    {
        var clock = new SteppedClock();
        var page = Page(Sample(), clock);
        var view = new TextView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        page.OpenFindCommand.Execute(null);
        Settle(window);
        var box = Named<TextBox>(view, "Text_FindBox");
        await Until(window, () => box.IsFocused, "the find box takes the keyboard as the bar opens");

        // The box searches once typing pauses: the pause is the clock's, moved on here, and the search it starts awaited.
        page.FindText = "quick";
        clock.Advance(TimeSpan.FromSeconds(1));
        await page.Settled;
        Settle(window);
        Assert.AreEqual(2, page.SearchMatchCount, "the box searches as it is typed in");
        var first = page.Editor.Caret;

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Settle(window);
        Assert.AreNotEqual(first, page.Editor.Caret, "Enter steps to the next match");

        window.KeyPress(Key.Enter, RawInputModifiers.Shift, PhysicalKey.Enter, null);
        Settle(window);
        Assert.AreEqual(first, page.Editor.Caret, "and Shift+Enter back");

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Settle(window);
        Assert.IsFalse(page.IsFindBarOpen, "Esc closes the bar");
        Assert.IsTrue(Surface(view).IsKeyboardFocusWithin, "and the keyboard goes back to the text it was searching");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("text-viewer-goto-line")]
    public void CtrlG_DropsTheGoToLineBox_AndEnterGoesThereAndClosesIt() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Sample());
        var view = new TextView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        Surface(view).Focus();
        window.KeyPress(Key.G, RawInputModifiers.Control, PhysicalKey.G, "g");
        Settle(window);

        var flyout = FlyoutBase.GetAttachedFlyout(Named<Button>(view, "Text_GoToLine"))!;
        await Until(window, () => flyout.IsOpen, "Ctrl+G opens the box under its button");
        var box = ((Control)((Flyout)flyout).Content!).GetLogicalDescendants().OfType<TextBox>().Single();
        Assert.AreEqual("Text_GoToLineBox", AutomationProperties.GetAutomationId(box));
        await Until(window, () => box.IsFocused, "with the keyboard in its box");

        page.GoToLineText = "3";
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Settle(window);

        Assert.AreEqual(2, page.Document.Current.LineOf(page.Editor.Caret), "Enter goes to the line");
        await Until(window, () => !flyout.IsOpen, "and closes the box");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("text-viewer-goto-line")]
    public void TheGoButton_GoesToTheLine_BeforeItClosesTheBox() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Sample());
        var view = new TextView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        page.AskGoToLineCommand.Execute(null);
        var flyout = (Flyout)FlyoutBase.GetAttachedFlyout(Named<Button>(view, "Text_GoToLine"))!;
        await Until(window, () => flyout.IsOpen, "the box drops from its button");
        var go = ((Control)flyout.Content!).GetLogicalDescendants().OfType<Button>().Single();
        Assert.AreEqual("Text_GoToLineGo", AutomationProperties.GetAutomationId(go));
        Assert.IsFalse(go.IsEffectivelyEnabled, "an empty box names no line to go to");

        page.GoToLineText = "4";
        Settle(window);
        Assert.IsTrue(go.IsEffectivelyEnabled);

        // Closing the box takes the button out of the page: a click that closed it first would close it and go nowhere.
        go.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.AreEqual(3, page.Document.Current.LineOf(page.Editor.Caret), "Go goes to the line");
        await Until(window, () => !flyout.IsOpen, "and then closes the box");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("text-viewer-editor")]
    public void APageMovedToAnotherWindow_KeepsItsFile_WithoutReadingItAgain() => HeadlessShell.RunAsync(async () =>
    {
        var path = Sample();
        var page = Page(path);
        var view = new TextView(page);
        var first = Show(view);
        await page.EnsureLoadedAsync();
        Settle(first);

        // Written meanwhile: a page that read the file again as it moved would show this.
        File.AppendAllText(path, "more\n");

        first.Content = null;
        Settle(first);
        var second = Show(view);
        await page.Settled;
        Settle(second);

        Assert.AreEqual(5, page.LineCount, "showing the page again reads nothing");
        view.Dispose();
        first.Close();
        second.Close();
    });

    [TestMethod]
    [CoversNode("text-viewer-editing-toggle")]
    public void ClosingThePage_LetsGoOfAFileTooLongToCopy_HeldWhileItIsEdited() => HeadlessShell.RunAsync(async () =>
    {
        var path = Sample();
        var page = Page(path, copyRoom: 0); // no room for a copy, so the file is held while it is edited
        var view = new TextView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        await page.ToggleEditingCommand.ExecuteAsync(null);
        Assert.IsTrue(page.IsEditing);
        Assert.ThrowsExactly<IOException>(() => new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose(),
            "a file too long to copy is held while it is edited: no other program writes it");

        view.Dispose();
        window.Close();

        using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) { }
    });
}
