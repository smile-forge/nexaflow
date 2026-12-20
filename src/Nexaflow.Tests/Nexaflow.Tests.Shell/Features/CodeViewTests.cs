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

using Nexaflow.Features.Code.ViewModels;
using Nexaflow.Features.Code.Views;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The As Code page as the Avalonia shell draws it, on the shell's own application and themes: every control its journey and help page name
/// carries its AutomationId, the file is read when the page is first shown and not again when it moves, the code map collapses to a tab and
/// opens again at the width it was dragged to, a member row in the map puts the caret on its declaration, the command groups and the footer's
/// line operations drop menus that run their commands, the line numbers follow their toggle, Ctrl+wheel zooms the text, and closing the page
/// lets go of the file's watch.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("code-view")]
public class CodeViewTests
{
    private const string CSharp = """
        namespace Demo;

        public class Calculator
        {
            public int Add(int a, int b) => a + b;

            public void Reset() { }
        }

        """;

    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("codeview").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Sample(string name = "calc.cs", string text = CSharp)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text.ReplaceLineEndings("\n"));
        return path;
    }

    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        return shell;
    }

    private static CodeViewModel Page(string path, IShellServices? shell = null) =>
        new(path, shell ?? Shell(), VirtualFileSystem.Instance, maxEditableBytes: long.MaxValue);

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

    private static NexaTextSurface Surface(Control view) => view.FindControl<NexaTextSurface>("Surface")!;

    /// <summary>Drops the menu of the button <paramref name="automationId"/> names, and says what its entries say.</summary>
    private static async Task<List<MenuItem>> Drop(Window window, Control view, string automationId)
    {
        var button = Named<Button>(view, automationId);
        var flyout = (MenuFlyout)button.Flyout!;
        flyout.ShowAt(button);
        await Until(window, () => flyout.IsOpen, $"{automationId} drops its menu");
        return flyout.Popup.Child!.GetSelfAndVisualDescendants().OfType<MenuItem>().ToList();
    }

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(CodeView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(CodeViewModel));

    [TestMethod]
    [CoversNode("code-editor-toolbar")]
    public void TheView_CarriesTheIdsItsJourneyAndHelpPageName() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Sample());
        var view = new CodeView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        CollectionAssert.IsSubsetOf(new[]
        {
            "CodeView", "Editor_Encoding", "Editor_Eol", "Editor_LineNumbers", "Editor_Whitespace", "Editor_Save", "Editor_FileSize",
            "Editor_LineCommands", "Editor_Cmd_Checksum", "Code_ZoomLabel", "Code_MapToggle", "Code_Map",
        }, Ids(view).ToArray());
        Assert.IsFalse(Ids(view).Contains("Code_MapReopen"), "the map is open, so there is no tab to bring it back");
        Assert.IsFalse(Named<Button>(view, "Editor_Save").IsEffectivelyEnabled, "nothing is written yet, so there is nothing to save");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("code-map-toggle")]
    public void TheMap_CollapsesToATab_AndOpensAgainAtTheWidthItWasDraggedTo() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Sample());
        var view = new CodeView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        var column = view.FindControl<Grid>("Columns")!.ColumnDefinitions[2];
        Assert.AreEqual(380, column.Width.Value, "the map opens at its width");

        column.Width = new GridLength(250);   // as the splitter leaves it
        Settle(window);

        page.TogglePanelCommand.Execute(null);
        Settle(window);
        Assert.IsTrue(Ids(view).Contains("Code_MapReopen"), "collapsed, the map leaves a tab on the edge");
        Assert.IsFalse(Ids(view).Contains("Code_Map"));
        Assert.IsTrue(column.Width.IsAuto, "and its column is only as wide as the tab");

        Named<Button>(view, "Code_MapReopen").Command!.Execute(null);
        Settle(window);
        Assert.IsTrue(Ids(view).Contains("Code_Map"), "the tab brings the map back");
        Assert.AreEqual(250, column.Width.Value, "at the width it was dragged to");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("code-map-toggle")]
    public void AFileWithNothingToMap_ShowsNoMap_AndNoTab() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Sample("notes.txt", "just some words\n"));
        var view = new CodeView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        Assert.IsFalse(Ids(view).Contains("Code_Map"));
        Assert.IsFalse(Ids(view).Contains("Code_MapReopen"));
        Assert.IsTrue(view.FindControl<Grid>("Columns")!.ColumnDefinitions[2].Width.IsAuto, "the file takes the whole width");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("code-map-nav")]
    public void AMemberRowInTheMap_PutsTheCaretOnItsDeclaration() => HeadlessShell.RunAsync(async () =>
    {
        var path = Sample();
        var page = Page(path);
        var view = new CodeView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        var map = view.FindControl<NexaTextSurface>("Map")!;
        var link = new ContentLinkEventArgs(NexaTextSurface.LinkNavigateEvent, new Uri(path).AbsoluteUri + "#ast=" + Uri.EscapeDataString("T:Calculator/M:Reset"));
        map.RaiseEvent(link);
        Settle(window);

        Assert.IsTrue(link.Handled, "the page follows the map's own links rather than handing them to the browser");
        var line = page.Document.Current.LineOf(page.Editor.Caret);
        StringAssert.Contains(CSharp.Split('\n')[line], "Reset");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("code-checksum")]
    public void ACommandGroup_DropsItsCommands_AndTheSelectionsComeWithASelection() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Sample());
        var view = new CodeView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        var entries = (await Drop(window, view, "Editor_Cmd_Checksum")).Select(m => m.Header as string).ToList();
        CollectionAssert.IsSubsetOf(new[] { "MD5 of document", "SHA-256 of document" }, entries, $"the menu offered: [{string.Join(", ", entries)}]");
        CollectionAssert.DoesNotContain(entries, "MD5 of selection", "nothing is picked out, so the selection's are not offered");
        Assert.IsFalse(Ids(view).Contains("Editor_Cmd_Encode"));

        page.Editor.Select(0, 9);
        Settle(window);
        Assert.IsTrue(Ids(view).Contains("Editor_Cmd_Encode"), "with something picked out, Encode is offered");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("code-line-ops")]
    public void TheLineCounter_DropsTheLineOperations_AndOneRunsOverTheFile() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Sample());
        var view = new CodeView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);
        Assert.AreEqual("LF", page.LineEndingLabel);

        var entries = await Drop(window, view, "Editor_LineCommands");
        Assert.IsFalse(entries.Any(m => (m.Header as string)!.StartsWith("Sort", StringComparison.Ordinal)), "reordering lines means nothing in code");

        entries.Single(m => (string)m.Header! == "Convert to CRLF").Command!.Execute(null);
        Settle(window);

        StringAssert.Contains(page.Document.ToString(), "\r\n");
        Assert.AreEqual("CRLF", page.LineEndingLabel, "and the footer says what the lines now end with");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("code-line-numbers")]
    public void TheLineNumbers_ComeAndGoWithTheirToggle() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Sample());
        var view = new CodeView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        var numbers = Surface(view).LeadingMargins.OfType<LineNumberMargin>().Single();
        Assert.IsTrue(numbers.IsEffectivelyVisible && numbers.Bounds.Width > 0, "line numbers are on when a file opens");
        Assert.IsTrue(Surface(view).LeadingMargins.OfType<FoldMargin>().Single().IsEffectivelyVisible, "beside the fold margin");

        Named<ToggleButton>(view, "Editor_LineNumbers").IsChecked = false;
        Settle(window);
        Assert.IsFalse(page.ShowLineNumbers);
        Assert.IsFalse(numbers.IsEffectivelyVisible, "and the toggle takes them away");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("code-zoom")]
    public void CtrlWheelOverTheText_ZoomsIt_AndThePlainWheelDoesNot() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Sample());
        var view = new CodeView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        var surface = Surface(view);
        var over = surface.TranslatePoint(new Point(surface.Bounds.Width / 2, surface.Bounds.Height / 2), window)!.Value;

        window.MouseWheel(over, new Vector(0, 1), RawInputModifiers.Control);
        Settle(window);
        Assert.AreEqual(110, page.Zoom.Percent, "Ctrl+wheel steps the zoom");
        Assert.AreEqual(page.Zoom.FontSize, surface.BaseFontSize, "and the text is drawn at it");

        window.MouseWheel(over, new Vector(0, -1), RawInputModifiers.None);
        Settle(window);
        Assert.AreEqual(110, page.Zoom.Percent, "a plain wheel scrolls");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("code-reload")]
    public void APageMovedToAnotherWindow_KeepsItsFile_WithoutReadingItAgain() => HeadlessShell.RunAsync(async () =>
    {
        var path = Sample();
        var page = Page(path);
        var view = new CodeView(page);
        var first = Show(view);
        await page.EnsureLoadedAsync();
        Settle(first);
        var lines = page.LineCount;

        // Written meanwhile: a page that read the file again as it moved would show this.
        File.AppendAllText(path, "// more\n");

        first.Content = null;
        Settle(first);
        var second = Show(view);
        await page.EnsureLoadedAsync();
        Settle(second);

        Assert.AreEqual(lines, page.LineCount, "showing the page again reads nothing");
        view.Dispose();
        first.Close();
        second.Close();
    });

    /// <summary>
    /// A code file of five megabytes — a hundred thousand lines, every one a comment — opens to be edited, mapped and shown in seconds: its
    /// map reads the file's top-level nodes in one pass, and the page lays it once, as code, rather than first as one long paragraph of prose
    /// for being handed its document before its language.
    /// </summary>
    [TestMethod]
    public void AFileOfFiveMegabytes_OpensToBeEdited_InSeconds() => HeadlessShell.RunAsync(async () =>
    {
        var lines = new System.Text.StringBuilder();
        for (var line = 0; lines.Length < 5_400_000; line++) lines.Append("// line ").Append(line).AppendLine(" of a file of five megabytes");
        var path = Sample("big.cs", lines.ToString());

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var page = Page(path);
        await page.EnsureLoadedAsync();
        var view = new CodeView(page);
        var window = Show(view);
        clock.Stop();

        Assert.IsFalse(page.IsReadOnlyMode, "under the limit, it is there to be edited");
        Assert.IsTrue(page.LineCount > 100_000, "the whole file is held");
        Assert.IsTrue(clock.Elapsed.TotalSeconds < 20, $"opening it took {clock.Elapsed.TotalSeconds:0.0}s");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("code-reload")]
    public void ClosingThePage_LetsGoOfTheFilesWatch() => HeadlessShell.RunAsync(async () =>
    {
        var watch = Substitute.For<IFileWatch>();
        var shell = Shell();
        shell.WatchFile(Arg.Any<string>(), Arg.Any<Action>()).Returns(watch);

        var page = Page(Sample(), shell);
        var view = new CodeView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();
        Settle(window);

        view.Dispose();
        window.Close();

        watch.Received().Dispose();
    });
}
