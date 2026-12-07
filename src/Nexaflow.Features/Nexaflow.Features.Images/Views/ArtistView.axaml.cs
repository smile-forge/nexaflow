using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// Artist's page: the picture on the editing canvas with the tools beside it, or the start screen while it holds none. Made once for its
/// page and kept until the page closes, when it lets go of the view-model.
/// </summary>
[ViewFor(typeof(ArtistViewModel))]
public partial class ArtistView : UserControl, IKeyboardHandler, IDisposable
{
    public ArtistViewModel ViewModel { get; } = null!;

    public ArtistView() => InitializeComponent();

    public ArtistView(ArtistViewModel viewModel) : this()
    {
        ViewModel   = viewModel;
        DataContext = viewModel;

        // The save options' quality slider: a drag is one undo step, as in the tool panel.
        SaveOptionsPanel.AddHandler(Thumb.DragStartedEvent, (_, _) => ViewModel.Editor.BeginGesture());
        SaveOptionsPanel.AddHandler(Thumb.DragCompletedEvent, (_, _) => ViewModel.Editor.EndGesture());
    }

    // The page is on screen while its view is in the window: the shell hosts only the shown pages.
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        ViewModel.OnActivated();
        Focus();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        ViewModel.OnDeactivated();
        base.OnUnloaded(e);
    }

    // ── IKeyboardHandler: history and saving, painting and arranging, what a selection does to a layer ──
    // The shell hands the active page its keys from the window, and skips it while a text box has the keyboard.

    public bool CanProcessKey(ConsoleKey key, KeyModifiers modifiers) => ActionFor(key, modifiers) is not null;

    public bool ProcessKey(ConsoleKey key, KeyModifiers modifiers)
    {
        if (ActionFor(key, modifiers) is not { } action) return false;
        action();
        return true;
    }

    /// <summary>What a key does on the page as it stands; none where it does nothing here.</summary>
    private Action? ActionFor(ConsoleKey key, KeyModifiers modifiers)
    {
        if (!ViewModel.IsEditing) return null;   // the start screen's keys are its controls'
        bool ctrl = modifiers.HasFlag(KeyModifiers.Control), shift = modifiers.HasFlag(KeyModifiers.Shift);
        bool bare = modifiers == KeyModifiers.None;
        var editor = ViewModel.Editor;
        var arranging = ViewModel.Arranging;
        var marks = editor.RegionMarks;
        bool selects = editor.TakesSelection || ViewModel.IsLayered;
        bool layered = ViewModel.IsLayered;

        return key switch
        {
            ConsoleKey.Z when ctrl && shift => () => ViewModel.RedoEditCommand.Execute(null),
            ConsoleKey.Y when ctrl => () => ViewModel.RedoEditCommand.Execute(null),
            ConsoleKey.Z when ctrl => () => ViewModel.UndoEditCommand.Execute(null),
            ConsoleKey.S when ctrl && shift => () => editor.SaveCopyCommand.Execute(null),
            ConsoleKey.S when ctrl => () => editor.SaveCommand.Execute(null),
            ConsoleKey.P when ctrl && !shift && ViewModel.Printing.CanPrint => () => ViewModel.Printing.IsOpen = true,
            // Painting and arranging: B the brush, E the eraser, I the eyedropper, G the fill, V move, Ctrl+T transform.
            ConsoleKey.B when bare => () => ChoosePaint(PaintTool.Brush),
            ConsoleKey.E when bare => () => ChoosePaint(PaintTool.Eraser),
            ConsoleKey.I when bare => () => ChoosePaint(PaintTool.Eyedropper),
            ConsoleKey.G when bare => () => ChoosePaint(PaintTool.Fill),
            ConsoleKey.V when bare => () => editor.Tool = EditTool.Move,
            ConsoleKey.T when ctrl && !shift && layered => () =>
            {
                editor.Tool = EditTool.Move;
                arranging.TransformCommand.Execute(null);
            },
            ConsoleKey.Enter when arranging.IsTransforming => arranging.Apply,
            ConsoleKey.Escape when arranging.IsTransforming => arranging.Cancel,
            ConsoleKey.Enter when arranging.HasFloating => arranging.Drop,
            // A layered picture: what a selection does to the active layer, wherever the tools are.
            ConsoleKey.Delete or ConsoleKey.Backspace when layered && marks.Draft.Count == 0 && !(editor.IsMarkupTool && editor.HasSelection)
                => () => ViewModel.Layers.DeleteSelectedCommand.Execute(null),
            ConsoleKey.F5 when shift && layered => () => ViewModel.Layers.FillCommand.Execute(null),
            ConsoleKey.C when ctrl && layered => () => (shift ? ViewModel.Layers.CopyMergedCommand : ViewModel.Layers.CopyCommand).Execute(null),
            ConsoleKey.X when ctrl && layered => () => ViewModel.Layers.CutCommand.Execute(null),

            ConsoleKey.Delete when editor.IsMarkupTool => () => editor.DeleteSelectedCommand.Execute(null),
            ConsoleKey.M when bare && selects => editor.ChooseMarquee,
            ConsoleKey.L when bare && selects => editor.ChooseLasso,
            ConsoleKey.W when bare && selects => editor.ChooseColour,
            ConsoleKey.A when ctrl && !shift && selects => () => marks.SelectAllCommand.Execute(null),
            ConsoleKey.D when ctrl && !shift && selects => () => marks.DeselectCommand.Execute(null),
            ConsoleKey.I when ctrl && shift && selects => () => marks.InvertCommand.Execute(null),
            ConsoleKey.Backspace when marks.Draft.Count > 0 => () => marks.RemoveDraftPoint(),
            ConsoleKey.Enter when marks.Draft.Count > 0 => () => marks.CloseDraft(),
            ConsoleKey.Enter when editor.IsCropTool => () => editor.Tool = EditTool.Adjust,   // the crop is applied: show the cropped picture
            ConsoleKey.Escape => () =>
            {
                if (marks.CancelDraft()) return;   // an outline half drawn goes first
                if (editor.IsCropTool) editor.CancelCrop();
                else if (marks.HasSelection) marks.DeselectCommand.Execute(null);   // then the selection, as Ctrl+D lets it go
            },
            _ => null,
        };
    }

    /// <summary>The Paint tool out, in the way <paramref name="tool"/> says.</summary>
    private void ChoosePaint(PaintTool tool)
    {
        ViewModel.Editor.Tool = EditTool.Paint;
        ViewModel.Painting.Tool = tool;
    }

    public void Dispose()
    {
        EditSurface.Detach();
        ViewModel.Dispose();
    }
}
