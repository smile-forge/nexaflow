using Avalonia;
using Avalonia.Input;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// What is written and laid, and the reader's hand on it, asked of the surface itself — the one control there is to ask. Writing at the caret
/// and how large the content comes to are a page's (a palette key types itself, a viewport fits a diagram); the rest — the laid tree, the
/// caret's offsets, a press at a point — is what a test of the surface asks. Points are in this surface's own pixels.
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
    public LayoutSize LaidSize => Engine.Frame.Laid.Size;

    // ── What is laid ────────────────────────────────────────────────────────

    /// <summary>What is laid out. Always something: a builder always makes a layout.</summary>
    internal Laid LaidOut => Engine.Frame.Laid;

    /// <summary>The root of what is laid out.</summary>
    internal LayoutPiece Root => Engine.Frame.Laid.Root;

    /// <summary>The links in what is shown, as the engine lays them out.</summary>
    internal IReadOnlyList<LaidLink> LaidLinks() => Engine.LaidLinks();

    /// <summary>Whether <paramref name="link"/> still describes what is shown.</summary>
    internal bool Holds(LaidLink link) => Engine.Holds(link);

    /// <summary>Follows <paramref name="link"/> as a click on it would.</summary>
    internal bool Open(LaidLink link) => Engine.Open(link);

    /// <summary>Whether any of a stretch of the content is on screen — everything is, where nothing has said what the screen is.</summary>
    internal bool ReachesScreen(LayoutRect content) => Engine.View.OnScreen is not { } screen || screen.IntersectsWith(content);

    /// <summary>
    /// The engine showing the content. Reached before <see cref="WrittenIn"/> names the language the content is written in, it throws: nothing is
    /// shown in a language nobody named.
    /// </summary>
    internal ContentEngine Engine => _made ?? throw NothingNamed();

    /// <summary>
    /// Whether the surface has its engine yet — made once <see cref="WrittenIn"/> names the language its content is written in — for what follows
    /// the surface's editor and document, which it has none of before.
    /// </summary>
    internal bool HasEngine => _made is not null;

    // ── The pointer, at a point on this surface ─────────────────────────────

    /// <summary>A press at <paramref name="at"/>, a point on this surface, held with <paramref name="modifiers"/> — as a test presses with no pointer.</summary>
    internal bool Press(Point at, KeyModifiers modifiers = KeyModifiers.None) => _shown.BeginPointerSelect(OnArea(at), modifiers);

    /// <summary>The press held, dragged to <paramref name="at"/>.</summary>
    internal void Drag(Point at) => _shown.ExtendPointerSelect(OnArea(at));

    /// <summary>The press let go.</summary>
    internal void Release() => _shown.EndPointerSelect();

    // ── Between this surface's pixels and the content's units ───────────────

    /// <summary>A point on this surface, as a point in the content — measured from the view where there is one.</summary>
    internal LayoutPoint InContent(Point at) => _shown.InContent(OnArea(at));

    /// <summary>
    /// The laid piece of <paramref name="kind"/> under <paramref name="onSurface"/>, a point on this surface: the part of the source it was laid
    /// for, and where it stands in the content's own units — a PDF's page under the pointer — or null where no such piece is there.
    /// </summary>
    public (ISourcePart Part, LayoutRect Bounds)? PieceUnder(Point onSurface, string kind)
    {
        var at = InContent(onSurface);

        foreach (var (piece, where) in Root.Placed())
            if (piece.Kind == kind && piece.Part is { } part && where.Contains(at)) return (part, where);

        return null;
    }

    /// <summary>A point in the content, where it stands on this surface.</summary>
    internal Point FromContent(LayoutPoint content) => OnSurface(_shown.FromContent(content));

    /// <summary>A stretch of the content, where it stands on this surface.</summary>
    public Rect FromContent(LayoutRect content) =>
        content.IsEmpty ? default : new Rect(FromContent(new LayoutPoint(content.Left, content.Top)), FromContent(new LayoutPoint(content.Right, content.Bottom)));

    private Point OnArea(Point onSurface) => this.TranslatePoint(onSurface, _shown) ?? onSurface;

    private Point OnSurface(Point onArea) => _shown.TranslatePoint(onArea, this) ?? onArea;
}
