using Avalonia;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Surface;

/// <summary>
/// A formula holding the caret draws one — asked of what is drawn, not of any state: an empty formula is still a place being
/// written in, and the caret is what shows where.
/// </summary>
[TestClass]
[CoversNode("latex-caret")]
public class SurfaceCaretDrawnTests
{
    [TestMethod]
    [DataRow("latex", "")]
    [DataRow("latex", "x+1")]
    [DataRow(null, "words")]
    public void ContentHoldingTheCaret_DrawsOne(string? language, string latex) => AvaloniaSession.Run(() =>
    {
        var surface = new NexaTextSurface { WrittenIn = language ?? ContentLanguages.MarkdownLanguage, IsReadOnly = false, Palette = AvaloniaStyles.Dark with { TextSize = 16 }, Document = new EditedDocument(latex) };

        Themed.Showing(surface, _ =>
        {
            var before = Lines(surface);
            surface.Editor.TakeCaret(latex.Length);
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.AreEqual(before + 1, Lines(surface), "the caret is a line drawn where it is held");
        });
    });

    /// <summary>The straight lines every visual of the surface draws, through every group it draws into.</summary>
    private static int Lines(NexaTextSurface surface)
    {
        surface.UpdateLayout();
        var lines = 0;
        foreach (var visual in surface.GetSelfAndVisualDescendants())
        {
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open()) visual.Render(dc);
            lines += Count(drawing);
        }
        return lines;
    }

    private static int Count(Drawing drawing) => drawing switch
    {
        DrawingGroup group => group.Children.Sum(Count),
        // A line, recorded: Avalonia's recorder keeps a line drawn as an outline stroked by a pen and filled with nothing, not as a line geometry.
    GeometryDrawing { Pen: not null, Brush: null } => 1,
            _ => 0,
        };
}
