using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media.Imaging;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Engine.Music;
using Avalonia.Controls;
using Avalonia.Media;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine;
using Avalonia.Media.Immutable;

namespace Nexaflow.Tests.Visuals.Markdown.Music;

/// <summary>
/// Writes the figure of a score engraved from ABC, through the picture a reader copies or saves from the block, so
/// the figure is what the app draws. Writing is opt-in: set <c>NEXAFLOW_WRITE_FIGURES</c> to the output folder (the
/// help's <c>images/markdown</c> to refresh it). That the tune engraves with nothing wrong is checked every run.
/// </summary>
[TestClass]
[TestCategory("UI")]
[NoCoverage("writes documentation figures")]
public class MusicFigureWriter
{
    /// <summary>A reel with a repeat, beamed quavers and a lyric line — enough to show what the engraver does.</summary>
    private const string Reel =
        """
        X:1
        T:Speed the Plough
        R:reel
        C:Trad.
        M:4/4
        L:1/8
        K:G
        |:GABc dedB|dedB dedB|c2ec B2dB|c2A2 A2BA|
        GABc dedB|dedB dedB|c2ec B2dB|A2AG A2:|
        w:one two three four five six sev-en eight
        """;

    [TestMethod]
    public void TheTuneEngravesWithNothingWrong() => VisualsSession.OnUi(() =>
    {
        var block = Drawn(Reel);
        Assert.AreEqual(0, block.LaidOut.Trouble.Count, string.Join(" | ", block.LaidOut.Trouble.Select(d => d.Message)));
    });

    [TestMethod]
    public void WriteFigure()
    {
        var folder = Environment.GetEnvironmentVariable("NEXAFLOW_WRITE_FIGURES");
        if (string.IsNullOrEmpty(folder)) Assert.Inconclusive("set NEXAFLOW_WRITE_FIGURES to write the figure");

        Directory.CreateDirectory(folder);

        VisualsSession.OnUi(() =>
        {
            // The score is engraved in the dark theme's ink, so it needs the dark theme's paper under it. On its own
            // it is pale staves on nothing, which disappears wherever the figure is shown against white.
            var host = new Border
            {
                Background = Ground,
                Padding = new Thickness(Margin),
                Width = Room + (2 * Margin),
                // Drawn stages the block on its own; the figure is the host, staged with the block inside it.
                Child = VisualsSession.Unstaged(Drawn(Reel)),
            };

            VisualsSession.Staged(host);
            host.Measure(new Size(host.Width, double.PositiveInfinity));
            host.Arrange(new Rect(host.DesiredSize));
            host.UpdateLayout();

            using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(host.Bounds.Width), (int)Math.Ceiling(host.Bounds.Height)), new Vector(96, 96));
            bitmap.Render(host);
            bitmap.Save(Path.Combine(folder, "music-abc.png"));
        });
    }

    /// <summary>
    /// The page the tune is laid on: wide enough that each line of the reel stays one system, its words spaced apart — a score takes
    /// four fifths of its page, and four bars with their words do not fit in four fifths of a narrower one.
    /// </summary>
    private const double Room = 924;

    /// <summary>The dark paper around the page.</summary>
    private const double Margin = 18;

    /// <summary>The dark theme's paper, the same near-black the other dark figures are drawn on.</summary>
    private static readonly IBrush Ground = new ImmutableSolidColorBrush(Color.FromRgb(0x0E, 0x11, 0x16));

    /// <summary>Engraved as the help page's own figures are drawn: in the dark theme, laid out for the page's width.</summary>
    private static NexaTextSurface Drawn(string source)
    {
        var block = Alone.Engraved(MusicDialect.Abc, source, AvaloniaStyles.Dark);
        block.Measure(new Size(Room, double.PositiveInfinity));
        block.Arrange(new Rect(block.DesiredSize));
        return block;
    }
}
