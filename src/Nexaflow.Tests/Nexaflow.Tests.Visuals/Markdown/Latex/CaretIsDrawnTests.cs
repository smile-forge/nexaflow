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
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Latex;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Nexaflow.Tests.Visuals.Markdown.Latex;

/// <summary>
/// Whether a formula holding the caret actually draws one.
///
/// <para>
/// Asked of the drawing rather than of any state, because the state was right the whole time an empty
/// Latex tab showed no caret. The formula had it, the editor had the keyboard, and nothing was drawn —
/// <see cref="LatexLayout.Build"/> returns null for an empty formula, and the paint took that branch
/// and returned before it got to the caret. The first character typed looked like it summoned the
/// caret; what it really did was create the layout the caret was being drawn from.
/// </para>
/// <para>
/// So a dozen plausible focus fixes all failed, each for a good reason and none of them the reason.
/// This test asks the only question that distinguishes them.
/// </para>
///
/// Needs an STA thread for WPF's font machinery. It opens no window and takes no focus.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("latex-caret")]
public class CaretIsDrawnTests
{
    [TestMethod]
    public void AnEmptyFormulaHoldingTheCaretDrawsOne() => VisualsSession.OnUi(() =>
    {
        // The Latex tab as it opens: nothing written yet, and everything to write.
        var formula = Measured(string.Empty);
        var before = Alone.Painted(formula);

        formula.TakeCaret(0);
        ACaretIsDrawn(before, Alone.Painted(formula), "an empty formula is still a place being written in, so it still shows where");
    });

    [TestMethod]
    public void AFormulaWithSomethingInItDrawsOneToo() => VisualsSession.OnUi(() =>
    {
        // The case that always worked, kept alongside so the fix cannot be "draw it only when empty".
        var formula = Measured("x+1");
        var before = Alone.Painted(formula);
        formula.TakeCaret(3);

        ACaretIsDrawn(before, Alone.Painted(formula), "a formula with something in it shows where it is written in too");
    });

    [TestMethod]
    public void ReleasingItStopsDrawingIt() => VisualsSession.OnUi(() =>
    {
        var formula = Measured(string.Empty);
        var before = Alone.Painted(formula);
        formula.TakeCaret(0);
        // The keyboard gone elsewhere, as a reader clicking away takes it: the caret goes with it.
        formula.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));

        var after = Alone.Painted(formula);
        Assert.IsNull(AvaloniaHandles.Changed(before.Bgra, after.Bgra, before.Width), "one caret on the page, and only where it is");
    });

    /// <summary>A formula laid out and measured, so it has a render size to draw into.</summary>
    private static NexaTextSurface Measured(string latex)
    {
        var formula = Alone.Drawn("latex", latex, AvaloniaStyles.Dark with { TextSize = 16 });
        formula.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        formula.Arrange(new Rect(formula.DesiredSize));
        return formula;
    }

    /// <summary>
    /// That what changed between two paintings of a formula is a caret: an upright line, one or two pixels wide and as tall as a line of
    /// words — asked of the pixels, the formula drawing whatever it draws for its own sake in both.
    /// </summary>
    private static void ACaretIsDrawn((byte[] Bgra, int Width, int Height) before, (byte[] Bgra, int Width, int Height) after, string why)
    {
        var changed = AvaloniaHandles.Changed(before.Bgra, after.Bgra, before.Width);

        Assert.IsNotNull(changed, why);
        Assert.IsTrue(changed.Value.Width <= 3, $"{why}: a line, not something {changed.Value.Width} pixels wide");
        Assert.IsTrue(changed.Value.Height >= 8, $"{why}: upright, as tall as a line of words, not {changed.Value.Height} pixels");
    }
}
