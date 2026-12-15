using System;
using System.Collections.Generic;
using System.Linq;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// The ribbon a right-click opens: what goes on it is the engine's to decide, from the language written where the click landed and what the
/// host adds — whatever shows the content only draws it (<see cref="ContentRibbon"/>).
/// </summary>
public sealed partial class ContentEngine
{
    /// <summary>
    /// The ribbon a right-click opens at <paramref name="at"/>: what the piece under it answers to, what the language drawn there offers and the
    /// clipboard's ways it allows, and what the host adds — or, where the press landed inside a selection, only what every chosen piece answers
    /// to, so a control appears when it means the same thing for all of them. A control the language keeps to a toolbar
    /// (<see cref="MiniRibbonControl.DockedOnly"/>) is left off. Null where nothing is offered there.
    /// </summary>
    public ContentRibbon? RibbonAt(LayoutPoint at)
    {
        var over = ActsSelected();
        var under = Offered(at, LayoutGesture.ContextMenu) ?? Offered(at, LayoutGesture.Click);

        // A press outside what is picked out means the thing it landed on, which is what every editor does.
        if (under is { } one && !over.Any(piece => piece.At == one.Piece.At)) over = [one.Piece];

        // Over words that answer to nothing themselves, the ribbon is still about where the caret is: what the content and the host offer there.
        if (over.Count == 0 && _laid.Root.PieceAt(at) is { Exists: true } there) over = [there];
        if (over.Count == 0) return null;

        var act = new LayoutAct(LayoutGesture.ContextMenu, under?.Intent ?? default, over[0], over[0].Naming(), over[0].Naming().TreePart(), over, at);

        var controls = SharedBy(over).Select(intent => Offering(intent, over, at))
            .Concat(Asked(at).Where(control => !control.DockedOnly))
            .Concat(Hosted(act).Select(intent => Offering(intent, over, at)))
            .DistinctBy(control => control.Id)
            .ToList();

        return controls.Count == 0 ? null : new ContentRibbon(this, at, controls);
    }

    /// <summary>
    /// What the language written where the caret stands offers there — its own controls and the clipboard's ways it allows, found by the same
    /// walk a key makes — for a toolbar beside the content rather than a ribbon over it; null where it offers nothing. Each control says what the
    /// content says there now, so a toolbar asked again as the caret moves shows what is set where it stands.
    /// </summary>
    public ContentRibbon? RibbonAtCaret()
    {
        var controls = Asked(default(LayoutPiece));
        return controls.Count == 0 ? null : new ContentRibbon(this, null, controls);
    }

    /// <summary>What every one of <paramref name="over"/> offers, by verb, in the order the first of them says it.</summary>
    private static List<LayoutIntent> SharedBy(IReadOnlyList<LayoutPiece> over)
    {
        var first = PressedAs(over[0]);
        return [.. first.Where(offer => over.All(piece => PressedAs(piece).Any(other => other.Verb == offer.Verb)))];
    }

    /// <summary>Everything a piece says can be done to it: what a press on it means.</summary>
    private static IEnumerable<LayoutIntent> PressedAs(LayoutPiece piece) =>
        LayoutAnswers.Offer(piece.Acts?.Click) is { } press ? [press] : [];

    /// <summary>
    /// A button for what a piece answers to, or the host adds: pressed, it is told to each piece it was offered for, or — where no piece offered
    /// it, because the host did — once, for where the ribbon was opened. Answered by whoever hosts the content, so it writes nothing itself.
    /// </summary>
    private MiniRibbonButton Offering(LayoutIntent meant, IReadOnlyList<LayoutPiece> over, LayoutPoint where) =>
        new(meant.Verb, RibbonMarks.Names(meant), _ =>
        {
            var told = false;

            foreach (var piece in over)
                if (PressedAs(piece).FirstOrDefault(offer => offer.Verb == meant.Verb) is { Verb.Length: > 0 } theirs)
                {
                    var part = piece.Naming();
                    Answered(new LayoutAct(LayoutGesture.ContextMenu, theirs, piece, part, part.TreePart(), over, where));
                    told = true;
                }

            if (!told && over.Count > 0)
            {
                var named = over[0].Naming();
                Answered(new LayoutAct(LayoutGesture.ContextMenu, meant, over[0], named, named.TreePart(), over, where));
            }

            return null;
        }) { Shape = RibbonMarks.Marked(_medium, meant) };
}
