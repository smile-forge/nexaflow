using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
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
/// What a drag over a matrix selects, drawn.
///
/// <para>
/// Opt-in, and a picture rather than an assertion, because the rules are proved in
/// <c>ContentSelectionTests</c> over hand-built trees and what a picture answers is the other question:
/// that the runs the typesetter's tree carries are the ones a reader sees. A column selection that is
/// arithmetically perfect and lands one cell to the left is a passing test and a broken feature.
/// </para>
/// </summary>
[TestClass]
[TestCategory("UI")]
[NoCoverage("a picture to look at, not a check")]
[DoNotParallelize]
public class MatrixSelectionPicture
{
    private const string Latex = @"\begin{pmatrix} 1 & 2 & 3 \\ 4 & 5 & 6 \\ 7 & 8 & 9 \end{pmatrix}";

    [TestMethod]
    public void ShowWhatEachDragOverAMatrixSelects() => UiThread.Run(() =>
    {
        var into = Environment.GetEnvironmentVariable("NEXAFLOW_MATRIX_IMAGES");
        if (string.IsNullOrWhiteSpace(into)) { Assert.Inconclusive("set NEXAFLOW_MATRIX_IMAGES"); return; }

        var shots = new[]
        {
            ("down the middle column", Shot("2", "8")),
            ("across the middle row", Shot("4", "6")),
            ("corner to corner", Shot("1", "5")),
            // A formula places the caret on a press rather than selecting what was pressed, which is its own
            // behaviour and not the grid's — here so the difference is visible rather than surprising.
            ("a press, which puts the caret down", Shot("5", "5")),
        };

        var width = (int)shots.Max(s => s.Item2.Size.Width) + 20;
        var height = shots.Sum(s => (int)s.Item2.Size.Height + 26) + 10;

        using var page = AvaloniaHandles.Drawn(width, height, dc =>
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            double y = 6;

            foreach (var (what, shot) in shots)
            {
                dc.DrawText(
                    new FormattedText(what, System.Globalization.CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.DimGray),
                    new Point(10, y));

                y += 20;
                dc.DrawImage(shot, new Rect(10, y, shot.Size.Width, shot.Size.Height));
                y += shot.Size.Height + 6;
            }
        });

        page.Save(Path.Combine(into, "matrix-selection.png"));
    });

    private static RenderTargetBitmap Shot(string from, string to)
    {
        var formula = VisualsSession.Staged(Alone.Drawn("latex", Latex, AvaloniaStyles.Light with { TextSize = 26 }));
        formula.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        formula.Arrange(new Rect(formula.DesiredSize));

        // The drag is the engine's to take, on the same formula laid the same way; what it picked out is shown on the surface, which is
        // what paints the wash.
        var dragged = new ShownEngine(Latex, "latex", AvaloniaStyles.Light with { TextSize = 26 }, room: double.PositiveInfinity);
        dragged.BeginPointerSelect(Middle(Cell(dragged.Laid, from)));
        dragged.ExtendPointerSelect(Middle(Cell(dragged.Laid, to)));
        dragged.EndPointerSelect();
        formula.Restore(formula.Current with { Caret = dragged.Caret, Selected = dragged.Current.Selected });

        // What the selection set going is run first, so the picture is of the formula as the selection left it.
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);

        var shot = new RenderTargetBitmap(new PixelSize((int)formula.DesiredSize.Width, (int)formula.DesiredSize.Height), new Vector(96, 96));
        shot.Render(formula);
        return shot;
    }

    private static LayoutPiece Cell(Laid laid, string digit) =>
        laid.Root.Leaves()
            .Single(n => n.Sits() is { Length: > 0 } at && Latex.Substring(at.Start, at.Length) == digit);

    private static Point Middle(LayoutPiece node) =>
        new(node.Bounds.X + (node.Bounds.Width / 2), node.Bounds.Y + (node.Bounds.Height / 2));
}
