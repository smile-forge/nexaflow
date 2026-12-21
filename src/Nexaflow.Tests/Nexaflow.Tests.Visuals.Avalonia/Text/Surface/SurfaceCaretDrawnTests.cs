using Avalonia;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Editing;
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;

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
            var before = Drawn(surface);
            surface.Editor.TakeCaret(latex.Length);
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var after = Drawn(surface);

            var (left, top, right, bottom) = Changed(before, after, surface);
            Assert.IsTrue(right >= left, "taking the caret draws something");
            Assert.IsTrue(right - left < 3, $"and only a line, {right - left + 1} pixels wide");
            Assert.IsTrue(bottom - top >= 8, $"upright, as tall as a line of words, not {bottom - top + 1} pixels");
        });
    });

    /// <summary>The surface as it is drawn, its pixels four bytes each.</summary>
    private static byte[] Drawn(NexaTextSurface surface)
    {
        surface.UpdateLayout();
        var size = new PixelSize(Math.Max(1, (int)Math.Ceiling(surface.Bounds.Width)), Math.Max(1, (int)Math.Ceiling(surface.Bounds.Height)));
        using var picture = new RenderTargetBitmap(size);
        picture.Render(surface);

        var pixels = new byte[size.Width * size.Height * 4];
        var held = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            picture.CopyPixels(new PixelRect(size), held.AddrOfPinnedObject(), pixels.Length, size.Width * 4);
        }
        finally
        {
            held.Free();
        }

        return pixels;
    }

    /// <summary>The box round every pixel that differs between two drawings of the surface — right before left where none does.</summary>
    private static (int Left, int Top, int Right, int Bottom) Changed(byte[] before, byte[] after, NexaTextSurface surface)
    {
        var wide = Math.Max(1, (int)Math.Ceiling(surface.Bounds.Width));
        var (left, top, right, bottom) = (int.MaxValue, int.MaxValue, -1, -1);

        for (var at = 0; at + 3 < Math.Min(before.Length, after.Length); at += 4)
        {
            if (before[at] == after[at] && before[at + 1] == after[at + 1] && before[at + 2] == after[at + 2] && before[at + 3] == after[at + 3]) continue;

            var (x, y) = (at / 4 % wide, at / 4 / wide);
            (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        }

        return (left, top, right, bottom);
    }
}
