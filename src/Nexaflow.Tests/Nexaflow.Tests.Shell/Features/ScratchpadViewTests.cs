using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Scratchpad;
using Nexaflow.Features.Scratchpad.Models;
using Nexaflow.Features.Scratchpad.Services;
using Nexaflow.Features.Scratchpad.Theming;
using Nexaflow.Features.Scratchpad.ViewModels;
using Nexaflow.Features.Scratchpad.Views;
using Nexaflow.Interaction;
using Nexaflow.Interaction.Viewport;
using Nexaflow.IO.Common;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

using NSubstitute;
using Nexaflow.Session;

using Path = Avalonia.Controls.Shapes.Path;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Scratchpad as the Avalonia shell draws it, on the shell's own application and themes: every control a journey names carries its
/// AutomationId; notes stand at their places, depths and turns on the board, painted in their colour from the theme and cut to their shape;
/// a note's header drags it across the board at any zoom; the ribbon a header asks for acts on that note and closes; the zoom presets set the
/// zoom the status bar reads; a new note and a drop land where they should on the board; the view the reader leaves is kept; and closing the
/// page lets go of the board's timers.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("scratchpad")]
public class ScratchpadViewTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("scratchpadview").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private IShellServices Shell { get; } = Substitute.For<IShellServices>();

    /// <summary>A board over the test's own folder, holding <paramref name="notes"/>.</summary>
    private ScratchpadViewModel Board(params PostItNote[] notes)
    {
        var store = new PostItStore(_folder);
        foreach (var note in notes) store.Save(note);
        return new ScratchpadViewModel(new ScratchpadConfig(), store, Shell, VirtualFileSystem.Instance);
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        // The board's tokens, which the shell merges from the feature's theme contribution when it loads the feature.
        var window = new Window { Width = 1200, Height = 800 };
        window.Resources.MergedDictionaries.Add(Tokens());
        window.Content = view;
        window.Show();
        Settle(window);
        return window;
    }

    private static ResourceDictionary Tokens() =>
        (ResourceDictionary)AvaloniaXamlLoader.Load(new ScratchpadThemeContribution().ResourceDictionaryUris.Single());

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static PanZoomSurface Surface(Control view) => view.GetVisualDescendants().OfType<PanZoomSurface>().Single();

    private static PostItControl NoteOf(Control view, PostItViewModel note) =>
        view.GetVisualDescendants().OfType<PostItControl>().Single(c => ReferenceEquals(c.DataContext, note));

    /// <summary>A press as UI Automation makes one: the button's click, then its command.</summary>
    private static void Press(Button button) =>
        ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(button)).Invoke();

    [TestMethod]
    public void TheView_DrawsTheBoard() =>
        CollectionAssert.Contains(typeof(ScratchpadView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(ScratchpadViewModel));

    [TestMethod]
    [CoversNode("scratchpad-ui")]
    public void TheView_CarriesTheIdsItsJourneyNames() => HeadlessShell.Run(() =>
    {
        var board = Board(new PostItNote { Content = "a note" });
        var view = new ScratchpadView(board);
        var window = Show(view);

        CollectionAssert.IsSubsetOf(new[]
        {
            "ScratchpadView", "Scratchpad_AddNote", "Scratchpad_ZoomToFit", "Scratchpad_RecycleBin", "Scratchpad_BinOptions",
            "Scratchpad_Canvas", "Scratchpad_ZoomLabel", "Scratchpad_NoteRemove", "Scratchpad_NotePin",
        }, Ids(view).ToArray());

        board.ToggleRecycleBinCommand.Execute(null);
        board.Notes[0].RemoveCommand.Execute(null);
        Settle(window);
        CollectionAssert.IsSubsetOf(new[] { "Scratchpad_BinRestore", "Scratchpad_BinDelete" }, Ids(view).ToArray());

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("postit-note")]
    public void ANote_StandsAtItsPlace_Depth_AndTurn_AndASearchThatMissedItTakesItOff() => HeadlessShell.Run(() =>
    {
        var board = Board(new PostItNote { X = 120, Y = 80, Width = 220, Height = 180, Rotation = 6, ZIndex = 4 });
        var view = new ScratchpadView(board);
        var window = Show(view);
        var note = board.Notes[0];
        var control = NoteOf(view, note);
        var slot = (ContentPresenter)control.GetVisualParent()!;

        Assert.AreEqual(120, Canvas.GetLeft(slot));
        Assert.AreEqual(80, Canvas.GetTop(slot));
        Assert.AreEqual(4, slot.ZIndex);
        Assert.AreEqual(new Size(220, 180), control.Bounds.Size);
        Assert.AreEqual(6, ((RotateTransform)control.RenderTransform!).Angle);

        note.X = 300;
        note.IsHiddenBySearch = true;
        Settle(window);
        Assert.AreEqual(300, Canvas.GetLeft(slot), "it follows its note");
        Assert.IsFalse(slot.IsVisible, "a note a search missed is off the board, not marked");

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("postit-colors")]
    public void ANote_IsPaintedInItsColour_FromTheTheme_AndRepaintedWhenItChanges() => HeadlessShell.Run(() =>
    {
        var board = Board(new PostItNote { Color = "Yellow" });
        var view = new ScratchpadView(board);
        var window = Show(view);
        var control = NoteOf(view, board.Notes[0]);
        var paper = control.GetVisualDescendants().OfType<Rectangle>().First(r => r.Name == "Paper");

        Assert.IsTrue(view.TryFindResource("PostIt.Yellow.Fill", view.ActualThemeVariant, out var yellow));
        Assert.AreSame(yellow, paper.Fill);

        board.Notes[0].ChangeColorCommand.Execute("Green");
        Settle(window);
        Assert.IsTrue(view.TryFindResource("PostIt.Green.Fill", view.ActualThemeVariant, out var green));
        Assert.AreSame(green, paper.Fill);

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("speech")]
    public void ASpeechBubble_HangsItsTailBelowTheBody_AndNoOtherShapeHasOne() => HeadlessShell.Run(() =>
    {
        var board = Board(new PostItNote { Shape = "Rounded", Width = 200, Height = 200 });
        var view = new ScratchpadView(board);
        var window = Show(view);
        var tail = NoteOf(view, board.Notes[0]).GetVisualDescendants().OfType<Path>().Single(p => p.Name == "Tail");

        Assert.IsFalse(tail.IsVisible);

        board.Notes[0].ChangeShapeCommand.Execute("SpeechBubble");
        Settle(window);
        Assert.IsTrue(tail.IsVisible);
        Assert.IsTrue(tail.Data!.Bounds.Bottom > 200, "the tail hangs below the body");
        Assert.IsInstanceOfType<IGradientBrush>(view.FindResource("PostIt.Yellow.Fill"));
        Assert.IsInstanceOfType<ISolidColorBrush>(tail.Fill, "the tail is the gradient's end, solid, so it meets the body without a seam");

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("diagonal")]
    public void TheBodyIsCutToTheShape() =>
        Assert.IsNull(NoteOutline.Tail("DiagonalsRounded", 200, 200),
                      "only a bubble has a tail; the other shapes are their body's outline alone");

    [TestMethod]
    [CoversNode("postit-drag-move")]
    public void DraggingAHeader_MovesTheNoteOnTheBoard_AtTheBoardsZoom_AndRaisesIt() => HeadlessShell.Run(() =>
    {
        var board = Board(new PostItNote { X = 100, Y = 100, Rotation = 0, ZIndex = 1 }, new PostItNote { X = 600, Y = 400, ZIndex = 5 });
        var view = new ScratchpadView(board);
        var window = Show(view);
        Surface(view).RestoreView(new PanZoomView(2, 0, 0));
        Settle(window);

        var note = board.Notes.Single(n => n.X == 100);
        var header = NoteOf(view, note).GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Header");
        var from = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;

        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + new Point(40, 20), RawInputModifiers.LeftMouseButton);
        window.MouseUp(from + new Point(40, 20), MouseButton.Left);
        Settle(window);

        Assert.AreEqual(120, note.X, 0.01, "forty pixels at 200% is twenty on the board");
        Assert.AreEqual(110, note.Y, 0.01);
        Assert.AreEqual(6, note.ZIndex, "a note being moved comes to the front");
        Assert.AreEqual(2, Surface(view).View.Scale, "and the board stays where it was: the press was the note's");

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("postit-mini-ribbon")]
    public void AHeadersRibbon_ActsOnItsNote_AndCloses() => HeadlessShell.Run(() =>
    {
        var board = Board(new PostItNote { Color = "Yellow", Shape = "Rounded" });
        var view = new ScratchpadView(board);
        var window = Show(view);
        var note = board.Notes[0];
        var control = NoteOf(view, note);

        control.RaiseEvent(new RoutedEventArgs(PostItControl.RibbonRequestedEvent, control));
        Settle(window);

        var ribbon = (Flyout)view.Resources["NoteRibbon"]!;
        Assert.IsTrue(ribbon.IsOpen, "the header's ask opens the board's ribbon");
        var content = (Control)ribbon.Content!;
        Assert.AreSame(note, content.DataContext, "for the note that asked");

        var rounded = content.GetLogicalDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "Scratchpad_NoteShapeRounded");
        Assert.IsTrue(rounded.Classes.Contains("current"), "its own shape is lit");

        Press(content.GetLogicalDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "Scratchpad_NoteColorPurple"));
        Settle(window);

        Assert.AreEqual("Purple", note.Color, "the button's command ran before the ribbon closed");
        Assert.IsFalse(ribbon.IsOpen);

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("zoom-preset-picker")]
    public void AZoomPreset_SetsTheZoom_ThatTheStatusBarReads() => HeadlessShell.Run(() =>
    {
        var board = Board(new PostItNote());
        var view = new ScratchpadView(board);
        var window = Show(view);
        var label = Named<Button>(view, "Scratchpad_ZoomLabel");

        Assert.AreEqual("100%", label.Content);

        label.Flyout!.ShowAt(label);
        Settle(window);
        Press(((Control)((Flyout)label.Flyout).Content!).GetLogicalDescendants().OfType<Button>()
                  .Single(b => AutomationProperties.GetAutomationId(b) == "Scratchpad_Zoom150"));
        Settle(window);

        Assert.AreEqual(1.5, Surface(view).View.Scale, 1e-9);
        Assert.AreEqual("150%", label.Content);
        Assert.AreEqual(1.5, board.Scale, 1e-9, "the board remembers the view the reader set");
        Assert.IsFalse(label.Flyout.IsOpen);

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("toolbar-new-note")]
    public void New_PutsANoteInTheMiddleOfWhatShows_ReadyToType() => HeadlessShell.Run(() =>
    {
        var board = Board();
        var view = new ScratchpadView(board);
        var window = Show(view);
        var surface = Surface(view);
        surface.RestoreView(new PanZoomView(0.5, 100, 50));
        Settle(window);

        Press(Named<Button>(view, "Scratchpad_AddNote"));
        Settle(window);

        var note = board.Notes.Single();
        var middle = new Point((surface.Bounds.Width / 2 - 100) / 0.5, (surface.Bounds.Height / 2 - 50) / 0.5);
        Assert.AreEqual(middle.X - 100, note.X, 0.01, "centred on the middle of the view, in the board's own coordinates");
        Assert.AreEqual(middle.Y - 100, note.Y, 0.01);

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("universal-drop-target")]
    public void WhatIsDroppedOnTheBoard_BecomesANoteWhereItWasLetGo() => HeadlessShell.Run(() =>
    {
        var board = Board();
        var view = new ScratchpadView(board);
        var window = Show(view);
        var surface = Surface(view);
        surface.RestoreView(new PanZoomView(1, 0, 0));
        Settle(window);

        var at = surface.TranslatePoint(new Point(400, 300), view)!.Value;
        view.AcceptDropAsync(new DropRequest(new DragPayload((DragKinds.Text, "dropped words")), new DropPoint(at.X, at.Y)));

        var note = board.Notes.Single();
        Assert.AreEqual("dropped words", note.Content);
        Assert.AreEqual(300, note.X, 0.01);
        Assert.AreEqual(200, note.Y, 0.01);

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("minimap-navigation")]
    public void TheBoardsExtent_IsWhereverItsNotesAre_AndFollowsThem() => HeadlessShell.Run(() =>
    {
        var board = Board(new PostItNote { X = -300, Y = 50, Width = 200, Height = 200 }, new PostItNote { X = 900, Y = 700, Width = 200, Height = 100 });
        var view = new ScratchpadView(board);
        var window = Show(view);
        var surface = Surface(view);

        Assert.AreEqual(new CanvasBounds(-300, 50, 1100, 800), surface.Extent);
        Assert.IsNotNull(surface.Overview, "each note is drawn on the overview in its own paper");

        board.Notes[1].X = 1500;
        Settle(window);
        Assert.AreEqual(1700, surface.Extent!.Value.MaxX);

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("canvas-view")]
    public void TheViewTheReaderLeft_IsKept_AndShownAgain() => HeadlessShell.Run(() =>
    {
        var board = Board(new PostItNote());
        board.Scale = 0.75; board.OffsetX = 40; board.OffsetY = -20;

        var view = new ScratchpadView(board);
        var window = Show(view);

        Assert.AreEqual(new PanZoomView(0.75, 40, -20), Surface(view).View, "a page shown again comes back where it was left");

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("scratchpad-theming")]
    public void TheThemeContribution_NamesADictionaryHoldingEveryTokenTheBoardDrawsWith() => HeadlessShell.Run(() =>
    {
        var tokens = Tokens();
        string[] colours = ["Yellow", "Blue", "Green", "Pink", "Orange", "Purple", "White"];

        foreach (var key in colours.SelectMany(c => new[] { $"PostIt.{c}.Fill", $"PostIt.{c}.Header" })
                                   .Concat(["PostIt.Knob", "PostIt.Ink.Glyph", "PostIt.Ink.Timer", "PostIt.Ink.Strong", "PostIt.Wash",
                                            "PostIt.Wash.Strong", "PostIt.Shadow", "Scratchpad.Paper",
                                            "Scratchpad.MinimapViewportStroke", "Scratchpad.MinimapViewportFill"]))
            Assert.IsTrue(tokens.ContainsKey(key), $"{key} is in the contributed dictionary");
    });

    [TestMethod]
    public void ClosingThePage_LetsGoOfTheBoardsTimers() => HeadlessShell.Run(() =>
    {
        var timer = Substitute.For<IUiTimer>();
        Shell.CreateUiTimer(Arg.Any<TimeSpan>(), Arg.Any<Action>()).Returns(timer);
        var view = new ScratchpadView(Board());
        Show(view);

        view.Dispose();

        timer.Received().Dispose();
    });
}
