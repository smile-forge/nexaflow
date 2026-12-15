using System.Threading.Tasks;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// The whole of the way out of the engine: what it asks of whoever is showing the content, one question per member, each
/// answered or not. Where nobody answers, the engine does whatever it does with nothing.
///
/// <para>
/// <strong>The engine raises no events.</strong> It is not a WPF object, and it has no window, no clipboard and no file
/// dialog. Whatever shows the content is all of those, so it implements this and turns each question into an event a host can
/// subscribe to. Nothing the engine needs from outside goes any other way.
/// </para>
/// <para>
/// <strong>Asking is not deciding.</strong> What a copy holds, what a paste comes to, whether a change may be made at all —
/// each of those is worked out in the engine, which holds what is picked out, the caret and the language every part of the
/// content is written in. A host says only what a host can: put this somewhere, hand me what is on the clipboard, draw this,
/// turn a page, or refuse.
/// </para>
/// </summary>
public interface IContentEvents
{
    /// <summary>
    /// A copy asked to be put on the clipboard, in every form it might be pasted as. What came of it once it is somewhere: true
    /// where it was put there, false where it could not be; null where nobody took it.
    /// </summary>
    Task<bool>? OnCopy(ContentCopy copy);

    /// <summary>
    /// A link to be followed, where it leads out of the content. True where somebody followed it. A link within the same
    /// content is scrolled to without anybody being asked, and a language that answers a press on its own links is asked
    /// before this is.
    /// </summary>
    bool OnNavigate(string url);

    /// <summary>
    /// Two presses landed, with whatever they landed on picked out as one press would pick it out. True where the page
    /// took them, and the content then does nothing further with them.
    ///
    /// <para>
    /// Said because two presses are a thing that happened, not because the content knows what they come to. One press
    /// on a module of an import tree picks it out and two open it in a tab, and neither of those is anything the
    /// content could decide: a tab is the page's, as a clipboard and a file dialog are.
    /// </para>
    /// </summary>
    bool OnDoubleClick(ContentSelectionChange change);

    /// <summary>
    /// What is on the clipboard asked to be written at the caret. Whoever answers reads it, and says what it comes to as plain
    /// words and as markdown — the translating is the host's, because a clipboard holds whatever put something there — writing
    /// that through the engine, now or once the clipboard has answered. True where somebody took it on.
    /// </summary>
    bool OnPaste();

    /// <summary>
    /// A picture of <paramref name="block"/>, which only whatever painted it can draw — held in the medium the content is laid out in.
    /// Null where it cannot be drawn.
    /// </summary>
    LayoutPicture? OnPicture(ContentPart block);

    /// <summary>
    /// A picture of <paramref name="block"/> asked to be kept — its corner's Save. True where somebody kept it. A file goes
    /// somewhere, and where is nobody's but a host's.
    /// </summary>
    bool OnBlockSave(ContentPart block);

    /// <summary>A page further up or down, which is as tall as whatever shows the content. True where it moved.</summary>
    bool OnPage(bool up);

    /// <summary>
    /// Asked before <paramref name="change"/> is written to what <paramref name="from"/> stands in — a key, a paste, a drop, a step taken back
    /// or forward, a page's own write: false refuses it, and nothing is written. Asked only of a change that writes; the caret moving is not one.
    /// </summary>
    bool OnBeforeChange(EditState from, ContentChange change);

    /// <summary>
    /// What is picked out, every time it changes — a stretch dragged over, a thing pressed, nothing left.
    ///
    /// <para>
    /// Told rather than asked, because a host acts on a selection somewhere else: a method chosen in a class view is brought
    /// into view in the editor beside it, which is a different control and none of this one's business.
    /// </para>
    /// </summary>
    void OnSelect(ContentSelectionChange change);
}
