using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Visuals.Text.Markdown;

/// <summary>
/// What is written and laid, and the reader's hand on it, asked of the surface itself — the one control there is to ask. Writing at the
/// caret and how large the content comes to are a page's (a palette key types itself, a viewport fits a diagram); the rest — the laid
/// tree, the caret's offsets, a press at a point — is what a test of the surface asks. Points are in this surface's own pixels.
/// </summary>
public sealed partial class NexaTextSurface
{
    // ── Writing at the caret ────────────────────────────────────────────────

    /// <summary>
    /// Inserts <paramref name="text"/> at the caret, replacing any selection — how a palette key types itself. <paramref name="caretBack"/>
    /// walks the caret back into a template's first hole.
    /// </summary>
    public void Insert(string text, int caretBack = 0) => Editor.Insert(text, caretBack);

    /// <summary>Wraps the selection in <paramref name="before"/> and <paramref name="after"/>, or inserts the pair at the caret.</summary>
    public void Wrap(string before, string after) => Editor.Wrap(before, after);

    /// <summary>How large what is laid out comes to, in the content's own units — for a host that fits a view to it.</summary>
    public LayoutSize LaidSize => _engine.Frame.Laid.Size;

    // ── What is laid ────────────────────────────────────────────────────────

    /// <summary>What is laid out. Always something: a builder always makes a layout.</summary>
    internal Laid LaidOut => _engine.Frame.Laid;

    /// <summary>The root of what is laid out.</summary>
    internal LayoutPiece Root => _engine.Frame.Laid.Root;

    /// <summary>What of the source could not be read, and where.</summary>
    internal IReadOnlyList<LayoutDiagnostic> Diagnostics => _engine.Frame.Laid.Trouble;

    /// <summary>Whether any of the source could not be read.</summary>
    internal bool HasError => _engine.Frame.Laid.Trouble.Count > 0;

    /// <summary>The links in what is shown, as the engine lays them out.</summary>
    internal IReadOnlyList<LaidLink> LaidLinks() => _engine.LaidLinks();

    /// <summary>Whether <paramref name="link"/> still describes what is shown.</summary>
    internal bool Holds(LaidLink link) => _engine.Holds(link);

    /// <summary>Follows <paramref name="link"/> as a click on it would.</summary>
    internal bool Open(LaidLink link) => _engine.Open(link);

    /// <summary>Whether any of a stretch of the content is on screen — everything is, where nothing has said what the screen is.</summary>
    internal bool ReachesScreen(LayoutRect content) => _engine.View.OnScreen is not { } screen || screen.IntersectsWith(content);

    // ── The pointer, at a point on this surface ─────────────────────────────

    /// <summary>A press at <paramref name="at"/>, held with <paramref name="modifiers"/>. True where the content took it.</summary>
    internal bool BeginPointerSelect(Point at, ModifierKeys modifiers = ModifierKeys.None) => _shown.BeginPointerSelect(OnArea(at), modifiers);

    /// <summary>The pointer moved to <paramref name="at"/> while pressed.</summary>
    internal void ExtendPointerSelect(Point at) => _shown.ExtendPointerSelect(OnArea(at));

    /// <summary>The press was let go.</summary>
    internal void EndPointerSelect() => _shown.EndPointerSelect();

    /// <summary>Two presses at <paramref name="at"/>.</summary>
    internal bool PointerDoubleClick(Point at) => _shown.PointerDoubleClick(OnArea(at));

    /// <summary>The wheel turned sideways <paramref name="notches"/> over <paramref name="at"/>. False where nothing there slides.</summary>
    internal bool PointerSlid(Point at, double notches) => _shown.PointerSlid(OnArea(at), notches);

    /// <summary>What the pointer is over <paramref name="at"/>.</summary>
    internal Cursor? PointerCursor(Point at) => _shown.PointerCursor(OnArea(at));

    /// <summary>What the piece under the pointer says while it is pointed at; null where it says nothing.</summary>
    internal string? Saying => _shown.Saying;

    /// <summary>The mini ribbon a right-click at <paramref name="at"/> opens, or null where there is nothing to offer there.</summary>
    internal FrameworkElement? BuildRibbon(Point? at) => _shown.BuildRibbon(at is { } point ? OnArea(point) : null);

    // ── Between this surface's pixels and the content's units ───────────────

    /// <summary>A point on this surface, as a point in the content — measured from the view where there is one.</summary>
    internal LayoutPoint InContent(Point at) => _shown.InContent(OnArea(at));

    /// <summary>A point in the content, where it stands on this surface.</summary>
    internal Point FromContent(Point content) => OnSurface(_shown.FromContent(content));

    /// <summary>A point in the content, where it stands on this surface.</summary>
    internal Point FromContent(LayoutPoint content) => OnSurface(_shown.FromContent(content));

    /// <summary>A stretch of the content, where it stands on this surface.</summary>
    internal Rect FromContent(Rect content) =>
        content.IsEmpty ? Rect.Empty : new Rect(FromContent(content.TopLeft), FromContent(content.BottomRight));

    /// <summary>A stretch of the content, where it stands on this surface.</summary>
    internal Rect FromContent(LayoutRect content) => FromContent(content.ToWpf());

    /// <summary>
    /// How large the content is drawn, as a multiple of its natural size — a render scale: laid out the same and drawn larger, a pointer
    /// divided back by it.
    /// </summary>
    internal double Zoom
    {
        get => _shown.Zoom;
        set
        {
            _shown.Zoom = value;

            Padded();
            _shown.InvalidateMeasure();
            _shown.InvalidateVisual();
            Synced();
        }
    }

    /// <summary>A picture of the content at its shown size, with nothing drawn only for the writer.</summary>
    /// <param name="ground">What it is drawn on, or null for nothing behind what the content draws.</param>
    internal BitmapSource Picture(Brush? ground = null) => _shown.Picture(ground);

    private Point OnArea(Point onSurface) => TranslatePoint(onSurface, _shown);

    private Point OnSurface(Point onArea) => _shown.TranslatePoint(onArea, this);
}
