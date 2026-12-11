using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// What a right-click opens: the ribbon of what may be done where it landed — what the pieces under it answer to, what the language drawn
/// there offers (<see cref="IContentLanguage.Ribbon"/>), and what the host adds. This control adds nothing of its own: what may be done in
/// content is the language's to say.
/// </summary>
public sealed partial class NexaTextSurface
{
    private Popup? _ribbon;

    /// <summary>The ribbon a right-click last opened, open or since closed — null before the first.</summary>
    internal Popup? ContextRibbon => _ribbon;

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Handled || e.InitialPressMouseButton != MouseButton.Right) return;

        e.Handled = ShowContextRibbon(e.GetPosition(_shown));
    }

    /// <summary>
    /// What the language written where the caret stands offers there, each control saying what the content says there now — what a toolbar
    /// beside the surface shows (<see cref="ContentToolbar"/>) — or null where it offers nothing.
    /// </summary>
    public ContentRibbon? CaretRibbon() => _engine.RibbonAtCaret();

    /// <summary>
    /// Shows what may be done at <paramref name="at"/> — a point on the document as drawn — and says whether there was anything, the caret first
    /// put where the press means it (<see cref="ContentEngine.MeantAt"/>).
    /// </summary>
    internal bool ShowContextRibbon(Point at)
    {
        Focus();

        _engine.MeantAt(_shown.InContent(at));

        if (_shown.BuildRibbon(at) is not { } ribbon) return false;

        if (_ribbon is null)
        {
            // Held by the surface's own panel, so it opens from it and is let go of with it; it takes no room there.
            _ribbon = new Popup
            {
                IsLightDismissEnabled = true,
                Placement = PlacementMode.Pointer,
                PlacementTarget = this,
            };
            _ribbon.Closed += (_, _) => TakeKeyboardBack();
            ((Grid)base.Content!).Children.Add(_ribbon);
        }

        _ribbon.IsOpen = false;
        _ribbon.Child = ribbon;
        _ribbon.IsOpen = true;

        return true;
    }

    /// <summary>
    /// Gives the keyboard back to the document when the ribbon closes, where the ribbon took it: a control pressed there takes the keyboard as it
    /// is pressed, and what it did — a node put in, words begun beside one — left the caret where the reader writes next. Where the reader closed
    /// it by pressing something else that took the keyboard, that keeps it.
    /// </summary>
    private void TakeKeyboardBack()
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
        var inRibbon = focused is not null && _ribbon?.Child is { } ribbon && ribbon.IsVisualAncestorOf(focused);
        if (focused is not null && !inRibbon) return;

        Focus();
    }
}
