using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Hex.Controls;
using Nexaflow.Features.Hex.Models;
using Nexaflow.Features.Hex.ViewModels;
using Nexaflow.Features.Hex.Views;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

using KeyModifiers = Avalonia.Input.KeyModifiers;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The hex editor as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names carries
/// its AutomationId, the scroll bar and the page move each other, the panes paint every row in sight, typed digits edit a byte where the
/// page is editable, Ctrl+C over each pane copies what that pane shows, the encoding selector follows the page however it is changed, a
/// theme change repaints the bytes, the decoded pane opens again at the width it was dragged to, and closing the page lets go of the file.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("hex-ui")]
public class HexViewTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("hexview").FullName;

    /// <summary>A file of <paramref name="length"/> bytes counting up from zero — text in places, so the decoded pane has words to show.</summary>
    private string FileOf(int length, string name = "sample.bin")
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, Enumerable.Range(0, length).Select(i => (byte)i).ToArray());
        return path;
    }

    /// <summary>A shell that runs a tool's UI work on the UI thread, which these tests are on, and takes what is copied.</summary>
    private static (IShellServices Shell, List<string> Copied) Shell()
    {
        var shell  = Substitute.For<IShellServices>();
        var copied = new List<string>();
        var clipboard = Substitute.For<IShellClipboard>();
        clipboard.WriteAsync(Arg.Any<IDragPayload>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            copied.Add((string)call.Arg<IDragPayload>().Read(DragKinds.Text)!);
            return Task.FromResult(true);
        });
        shell.Clipboard.Returns(clipboard);
        return (shell, copied);
    }

    private static Window Show(Control view, ThemeOption theme = ThemeOption.Dark)
    {
        new ThemeManager(Application.Current!).Apply(theme);
        var window = new Window { Width = 1200, Height = 700, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private async Task<(HexViewModel Page, HexView View, Window Window, List<string> Copied)> OpenAsync(int length)
    {
        var (shell, copied) = Shell();
        var page   = new HexViewModel(FileOf(length), shell, VirtualFileSystem.Instance);
        await page.Loaded;
        var view   = new HexView(page);
        var window = Show(view);
        return (page, view, window, copied);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static void Type(Control target, string text)
    {
        foreach (var c in text)
            target.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = c.ToString() });
    }

    private static void Key(Control target, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(HexView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(HexViewModel));

    [TestMethod]
    public void Opening_DrawsEveryIdTheJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window, _) = await OpenAsync(4096);

        var drawn = Ids(view);
        foreach (var id in new[] { "HexView", "Hex_Bytes", "Hex_Text", "Hex_Scroll", "Hex_ModeReadOnly", "Hex_EditMode", "Hex_ModeOverwrite",
                                   "Hex_Goto", "Hex_GotoGo", "Hex_Undo", "Hex_Redo", "Hex_Save", "Hex_SaveOptions", "Hex_Encoding",
                                   "Hex_EvalPane", "Hex_ZoomLabel", "Hex_EncodingStatus" })
            Assert.IsTrue(drawn.Contains(id), $"{id} is drawn");
        window.Close();
    });

    [TestMethod]
    public void ThePanes_FillTheirHeightWithRows_AndTheScrollBarAndThePageMoveEachOther() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(64 * 1024);

        var bytes = Named<HexRenderPanel>(view, "Hex_Bytes");
        Assert.IsTrue(page.VisibleRowCount > 10, "the grid says how many rows its height holds");
        Assert.AreEqual(bytes.VisibleRowCount, page.VisibleRowCount, "and the page pages by that");

        var bar = Named<ScrollBar>(view, "Hex_Scroll");
        Assert.AreEqual(page.TotalRows - page.VisibleRowCount, bar.Maximum, "the bar ends where the last row reaches the bottom");
        Assert.AreEqual(page.VisibleRowCount, bar.ViewportSize, "its thumb is one screen of rows");

        bar.Value = 300;
        Settle(window);
        Assert.AreEqual(300, page.TopRow, "dragging the bar scrolls the page");

        page.ScrollToRow(12);
        Settle(window);
        Assert.AreEqual(12, bar.Value, "scrolling the page moves the bar");

        bytes.RaiseEvent(new PointerWheelEventArgs(bytes, new Avalonia.Input.Pointer(0, PointerType.Mouse, true), bytes, default, 0,
                                                   new PointerPointProperties(), KeyModifiers.None, new Vector(0, -1))
                         { RoutedEvent = InputElement.PointerWheelChangedEvent });
        Settle(window);
        Assert.AreEqual(15, page.TopRow, "a notch of the wheel is three rows");
        window.Close();
    });

    [TestMethod]
    public void TheGrid_PaintsEveryRowInSight_AtEveryZoom() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(64 * 1024);

        foreach (var percent in new[] { 50, 100, 130, 400 })
        {
            page.Zoom.Percent = percent;
            Settle(window);
            Assert.IsNotNull(window.CaptureRenderedFrame(), $"the page paints at {percent}%");
            Assert.AreEqual(Named<HexRenderPanel>(view, "Hex_Bytes").VisibleRowCount, page.VisibleRowCount,
                            $"at {percent}% the page pages by the rows that now fit");
        }
        window.Close();
    });

    [TestMethod]
    public void TypingTwoHexDigits_OverwritesTheByteAtTheCursor_AndOnlyWhereThePageIsEditable() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(256);
        var bytes = Named<HexRenderPanel>(view, "Hex_Bytes");
        page.SetCursor(0x10);

        Type(bytes, "41");
        Assert.AreEqual(0x10, page.Buffer.ReadByte(0x10), "a read-only page takes no typing");

        page.SetModeOverwriteCommand.Execute(null);
        Settle(window);
        Assert.IsTrue(Named<RadioButton>(view, "Hex_ModeOverwrite").IsChecked == true, "the mode button that is on shows it");
        Assert.IsFalse(Named<RadioButton>(view, "Hex_ModeReadOnly").IsChecked == true, "and only that one");

        Type(bytes, "4");
        Assert.AreEqual(4, page.PendingNibble, "the first digit is held");
        Type(bytes, "1");
        Assert.AreEqual(0x41, page.Buffer.ReadByte(0x10), "the second writes the byte");
        Assert.AreEqual(0x11, page.CursorOffset, "and the cursor moves on");
        Assert.IsTrue(page.IsModified);
        Settle(window);
        Assert.IsTrue(Named<Button>(view, "Hex_SaveOptions").IsEnabled, "an edit opens the save menu's half of the split");

        Key(bytes, Avalonia.Input.Key.Back);
        Assert.AreEqual(255, page.Buffer.VirtualLength, "Backspace takes out the byte before the cursor");
        Assert.AreEqual(0x10, page.CursorOffset, "and steps back onto where it was");
        window.Close();
    });

    [TestMethod]
    public void CtrlC_CopiesWhatEachPaneShows() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, copied) = await OpenAsync(256);
        page.SetSelection(0x41, 3);

        Key(Named<HexRenderPanel>(view, "Hex_Bytes"), Avalonia.Input.Key.C, KeyModifiers.Control);
        Key(Named<EvalRenderPanel>(view, "Hex_Text"), Avalonia.Input.Key.C, KeyModifiers.Control);
        await Task.Yield();

        CollectionAssert.AreEqual(new[] { "41 42 43", "ABC" }, copied, "the grid copies hex pairs, the decoded pane its text");
        window.Close();
    });

    [TestMethod]
    public void TheEncodingSelector_FollowsThePage_HoweverItIsChanged() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(256);
        var combo = Named<ComboBox>(view, "Hex_Encoding");
        Assert.AreEqual(HexEncoding.Auto, ((HexEncodingOption)combo.SelectedItem!).Encoding);

        page.Encoding = HexEncoding.Utf16BE;   // as the assistant's set_encoding does
        Settle(window);
        Assert.AreEqual(HexEncoding.Utf16BE, ((HexEncodingOption)combo.SelectedItem!).Encoding, "the selector says what the pane reads with");

        combo.SelectedIndex = 1;
        Settle(window);
        Assert.AreEqual(HexEncoding.Ascii, page.ResolvedEncoding, "and picking from it changes it");
        Assert.AreEqual("ASCII", page.EncodingStatusText);
        window.Close();
    });

    [TestMethod]
    public void AThemeChange_RepaintsTheBytesInTheNewThemesColours() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window, _) = await OpenAsync(256);
        var bytes = Named<HexRenderPanel>(view, "Hex_Bytes");
        var dark  = ((ISolidColorBrush)bytes.Background!).Color;

        new ThemeManager(Application.Current!).Apply(ThemeOption.Light);
        Settle(window);
        Assert.AreNotEqual(dark, ((ISolidColorBrush)bytes.Background!).Color, "the grid takes the theme's colours, not the ones it opened with");
        window.Close();
    });

    [TestMethod]
    public void TheDecodedPane_HidesAndOpensAgain_AtTheWidthItWasDraggedTo() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(256);
        var column = view.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "ContentGrid").ColumnDefinitions[2];

        column.Width = new GridLength(320);
        Settle(window);
        page.ToggleEvaluatePaneCommand.Execute(null);
        Settle(window);
        Assert.AreEqual(0, column.Width.Value, "hidden: the pane takes no room");
        Assert.IsFalse(Ids(view).Contains("Hex_Text"));

        page.ToggleEvaluatePaneCommand.Execute(null);
        Settle(window);
        Assert.AreEqual(320, column.Width.Value, "shown again: at the width it was dragged to");
        window.Close();
    });

    [TestMethod]
    public void ClosingThePage_LetsGoOfTheFile() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(256);
        window.Close();

        view.Dispose();
        using var exclusive = new FileStream(page.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.IsTrue(exclusive.CanWrite, "nothing holds the file once the page has closed");
    });
}
