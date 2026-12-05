using Avalonia;
using Avalonia.Threading;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// The surface as a view of its document's <see cref="ContentEditor"/>: what a page asks of the caret, what is picked out and the page goes
/// through the editor, which the surface makes as it makes a key — and what a toolbar or a menu asks of the clipboard and the history is
/// said as a text box says it (<see cref="CanCopy"/> and the rest), so their buttons are enabled when they can do something.
/// </summary>
public sealed partial class NexaTextSurface
{
    /// <summary>
    /// The view of the document this shows — where its caret is, what is picked out, which lines are on its page — which a page holds and reads
    /// and moves them through, whatever draws them. Handed over, it brings its document with it; otherwise the surface has one of its own over
    /// <see cref="Document"/>.
    /// </summary>
    public static readonly StyledProperty<ContentEditor?> EditorProperty = AvaloniaProperty.Register<NexaTextSurface, ContentEditor?>(nameof(Editor));

    /// <summary>The view of the document this shows — the page's, where it handed one over, and otherwise one of the surface's own.</summary>
    public ContentEditor Editor
    {
        get => _engine.Editor;
        set => SetValue(EditorProperty, value);
    }

    /// <summary>
    /// Moves the page so line <paramref name="line"/>, counting from nought, stands where <paramref name="place"/> says — once the page is laid
    /// out, where it is not yet.
    /// </summary>
    public void ScrollToLine(int line, ShownPlace place = ShownPlace.Nearest)
    {
        if (_shown.Bounds.Height <= 0)
        {
            Dispatcher.UIThread.Post(() => Scrolled(line, place), DispatcherPriority.Loaded);
            return;
        }

        Scrolled(line, place);
    }

    private void Scrolled(int line, ShownPlace place)
    {
        if (_engine.View.ScrollToLine(line, place, Seen.Height) is { } box) HolderBrings(box);
    }

    /// <summary>Tells the view of the document which lines are on the page, where anything holds a view to be told.</summary>
    private void Reported()
    {
        if (_engine.EditorIfAny is not { } editor) return;

        var lines = LinesShown();
        if (lines.Count > 0) editor.Showed(lines[0].Number - 1, lines[^1].Number - 1);
    }

    /// <summary>Whether what is picked out can be copied now — a toolbar's Copy, enabled where it would copy something.</summary>
    public static readonly DirectProperty<NexaTextSurface, bool> CanCopyProperty =
        AvaloniaProperty.RegisterDirect<NexaTextSurface, bool>(nameof(CanCopy), surface => surface.CanCopy);

    /// <summary>Whether what is picked out can be cut now.</summary>
    public static readonly DirectProperty<NexaTextSurface, bool> CanCutProperty =
        AvaloniaProperty.RegisterDirect<NexaTextSurface, bool>(nameof(CanCut), surface => surface.CanCut);

    /// <summary>Whether anything can be pasted here now.</summary>
    public static readonly DirectProperty<NexaTextSurface, bool> CanPasteProperty =
        AvaloniaProperty.RegisterDirect<NexaTextSurface, bool>(nameof(CanPaste), surface => surface.CanPaste);

    /// <summary>Whether there is anything to take back.</summary>
    public static readonly DirectProperty<NexaTextSurface, bool> CanUndoProperty =
        AvaloniaProperty.RegisterDirect<NexaTextSurface, bool>(nameof(CanUndo), surface => surface.CanUndo);

    /// <summary>Whether anything taken back could be written again.</summary>
    public static readonly DirectProperty<NexaTextSurface, bool> CanRedoProperty =
        AvaloniaProperty.RegisterDirect<NexaTextSurface, bool>(nameof(CanRedo), surface => surface.CanRedo);

    private bool _canCopy, _canCut, _canPaste, _canUndo, _canRedo;

    public bool CanCopy
    {
        get => _canCopy;
        private set => SetAndRaise(CanCopyProperty, ref _canCopy, value);
    }

    public bool CanCut
    {
        get => _canCut;
        private set => SetAndRaise(CanCutProperty, ref _canCut, value);
    }

    public bool CanPaste
    {
        get => _canPaste;
        private set => SetAndRaise(CanPasteProperty, ref _canPaste, value);
    }

    public bool CanUndo
    {
        get => _canUndo;
        private set => SetAndRaise(CanUndoProperty, ref _canUndo, value);
    }

    public bool CanRedo
    {
        get => _canRedo;
        private set => SetAndRaise(CanRedoProperty, ref _canRedo, value);
    }

    /// <summary>What the clipboard and the history can do now, said again after anything that may have changed it.</summary>
    private void Abled()
    {
        var picked = _engine.EditorIfAny?.HasSelection ?? false;

        CanCopy = picked;
        CanCut = Writable && picked;
        CanPaste = Writable;
        CanUndo = Writable && History.CanUndo;
        CanRedo = Writable && History.CanRedo;
    }

    /// <summary>Whether anybody may write in what it shows.</summary>
    private bool Writable => !IsReadOnly;
}
