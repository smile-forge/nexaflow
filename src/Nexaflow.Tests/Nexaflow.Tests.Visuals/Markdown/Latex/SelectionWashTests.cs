using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Latex;

using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Latex;

namespace Nexaflow.Tests.Visuals.Markdown.Latex;

/// <summary>
/// What a selection looks like, asked of the drawing.
///
/// <para>
/// Reported from the app: selecting a lower-case <c>a</c> showed the wash through the counter of the
/// letter and almost nowhere else, and an <c>i</c> or an <c>l</c> as a stripe too narrow to notice. The
/// wash was exactly the glyph's box — its advance and its own height — and a box that size, painted
/// behind the very thing it marks, is hidden by it. Text does not do it that way either: a selected
/// character is washed over the whole line box, which is why a selected <c>i</c> reads as selected.
/// </para>
///
/// Needs an STA thread for WPF's font machinery. It opens no window and takes no focus.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("latex-selection-wash")]
public class SelectionWashTests
{
    [TestMethod]
    public void TheWashReachesPastTheGlyphItMarks() => VisualsSession.OnUi(() =>
    {
        // The three the report named, and a wide one beside them so the wash cannot simply be the
        // element: `i` and `l` for width, `a` for height. Read with room round the formula, as a wash
        // may reach past its edge.
        const int around = 8;
        foreach (var offset in new[] { 0, 1, 2 })
        {
            var formula = Measured("ailW");
            var before = Alone.Painted(formula, around);
            formula.Select(offset, 1);

            // What selecting it changed: the wash, and the letter drawn over it.
            var wash = AvaloniaHandles.Changed(before.Bgra, Alone.Painted(formula, around).Bgra, before.Width) is { } box
                ? box.Translate(new PixelVector(-around, -around))
                : (PixelRect?)null;
            var glyph = formula.LaidOut.Root.Leaves().Single(n => n.Sits().Start == offset);

            var letter = formula.Document.ToString().Substring(offset, 1);
            Assert.IsNotNull(wash, $"'{letter}': selecting it showed nothing");
            var (left, top, right, bottom) = (wash.Value.X, wash.Value.Y, wash.Value.Right, wash.Value.Bottom);

            Assert.IsTrue(wash.Value.Width < formula.Bounds.Size.Width,
                $"'{letter}': the wash marks the letter, not the formula");
            Assert.IsTrue(left < glyph.Bounds.Left && right > glyph.Bounds.Right,
                $"'{letter}': wash {left}..{right} around glyph {glyph.Bounds.Left:0.##}..{glyph.Bounds.Right:0.##} leaves nothing to see");
            Assert.IsTrue(top < glyph.Bounds.Top && bottom > glyph.Bounds.Bottom,
                $"'{letter}': wash {top}..{bottom} around glyph {glyph.Bounds.Top:0.##}..{glyph.Bounds.Bottom:0.##} leaves nothing to see");
        }
    });

    /// <summary>A formula laid out and measured, so it has a render size to draw into.</summary>
    private static NexaTextSurface Measured(string latex)
    {
        var formula = Alone.Drawn("latex", latex, AvaloniaStyles.Dark with { TextSize = 22 });
        formula.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        formula.Arrange(new Rect(formula.DesiredSize));
        return formula;
    }
}
