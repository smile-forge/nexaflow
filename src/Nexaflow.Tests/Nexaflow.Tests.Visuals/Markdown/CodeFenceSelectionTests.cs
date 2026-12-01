using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;

using System.Windows.Threading;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Text.Editing;
using Nexaflow.Visuals.Text.Painting;
using Nexaflow.Visuals.Text.Surface;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// Picking out code in a fenced block, as a reader drags through it: the characters between where the drag started and where
/// it is now, across as many tokens and lines as it passes — and a copy is those characters.
/// </summary>
[TestClass]
[TestCategory("Desktop")]
[DoNotParallelize]
[CoversNode("md-code-selection")]
public class CodeFenceSelectionTests
{
    private const string Document = "Before.\n\n```csharp\nvar x = 1;\nvar y = 2;\n```\n\nAfter.\n";

    /// <summary>From the <c>x</c> on the first line to just past the <c>2</c> on the second.</summary>
    private const string Dragged = "x = 1;\nvar y = 2";

    [TestMethod]
    public void DraggingThroughCodePicksOutTheCharactersBetween() => UiThread.Run(() =>
    {
        var surface = Shown(Document);

        Sweep(surface, Before(surface, "x = 1"), After(surface, "2;"));

        Assert.AreEqual(Dragged, surface.Current.SelectedText,
            "the characters dragged over, from one token into the next and one line into the next — not the whole fence");
    });

    [TestMethod]
    public void AndACopyOfThemIsThoseCharacters() => UiThread.Run(() =>
    {
        var surface = Shown(Document);
        var asked = surface.Copied;

        Sweep(surface, Before(surface, "x = 1"), After(surface, "2;"));
        surface.Pressed(Key.C, ModifierKeys.Control);

        Assert.AreEqual(Dragged, ContentClipboard.PlainWords(asked.Single()).ReplaceLineEndings("\n"), "the code picked out, and no fence round it");
    });

    [TestMethod]
    public void AndSoInADocumentThatIsOnlyRead() => UiThread.Run(() =>
    {
        var surface = Shown(Document, readOnly: true);
        var asked = surface.Copied;

        Sweep(surface, Before(surface, "x = 1"), After(surface, "2;"));
        surface.Pressed(Key.C, ModifierKeys.Control);

        Assert.AreEqual(Dragged, surface.Current.SelectedText, "a reader who may not write may still pick code out");
        Assert.AreEqual(Dragged, ContentClipboard.PlainWords(asked.Single()).ReplaceLineEndings("\n"), "and copy it");
    });

    /// <summary>A press, a move half way and a move the rest of the way, and letting go — as a hand drags.</summary>
    private static void Sweep(ShownEngine surface, Point from, Point to)
    {
        var element = surface;
        element.BeginPointerSelect(from);
        element.ExtendPointerSelect(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2));
        element.ExtendPointerSelect(to);
        element.EndPointerSelect();
    }

    /// <summary>Just inside the first character of <paramref name="text"/>, where a press means the place before it.</summary>
    private static Point Before(ShownEngine surface, string text)
    {
        var box = Character(surface, surface.Document.ToString().IndexOf(text, StringComparison.Ordinal));
        return new Point(box.Left + 0.5, box.Top + (box.Height / 2));
    }

    /// <summary>Just inside the right edge of the first character of <paramref name="text"/>, where a press means the place after it.</summary>
    private static Point After(ShownEngine surface, string text)
    {
        var box = Character(surface, surface.Document.ToString().IndexOf(text, StringComparison.Ordinal));
        return new Point(box.Right - 0.5, box.Top + (box.Height / 2));
    }

    /// <summary>Where the character at <paramref name="offset"/> is drawn, in the element's own units.</summary>
    private static Rect Character(ShownEngine surface, int offset)
    {
        Assert.IsTrue(offset >= 0, "precondition: the text is in the document");

        var box = surface.Laid.Root.RangeRects(offset, 1).First();
        return box.ToWpf();
    }

    /// <summary>
    /// The document laid out, and laid again once its code's grammar has read it — what a reader has in front of them by the time
    /// they drag. A drag begun on the first laying would be begun on pieces the second one replaces.
    /// </summary>
    private static ShownEngine Shown(string markdown, bool readOnly = false)
    {
        var shown = new ShownEngine(markdown, readOnly: readOnly, room: 640);

        Assert.IsTrue(shown.Reread(TimeSpan.FromSeconds(10)), "precondition: the code's grammar has read it");
        return shown;
    }
}
