using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Matrix;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Matrix.Aztec;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Tests.Visuals.Markdown.Matrix;

/// <summary>
/// Writes the Aztec figure for the user documentation, through the real builder so the picture in the
/// docs is the picture the app draws. Opt-in: set <c>NEXAFLOW_WRITE_FIGURES</c> to the output folder.
/// </summary>
[TestClass]
[TestCategory("UI")]
[NoCoverage("writes a documentation figure")]
public class AztecFigureWriter
{
    [TestMethod]
    public void WriteAztecFigure()
    {
        var folder = Environment.GetEnvironmentVariable("NEXAFLOW_WRITE_FIGURES");
        if (string.IsNullOrEmpty(folder)) Assert.Inconclusive("set NEXAFLOW_WRITE_FIGURES to write the figure");

        Directory.CreateDirectory(folder);

        VisualsSession.OnUi(() =>
        {
            var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Background = Brushes.White };

            foreach (var (caption, source) in ((string, string)[])
                     [
                         ("compact",     "type: url\nurl: https://markdown.org\ncellSize: 6"),
                         ("full range",  "type: url\nurl: https://markdown.org\nformat: full\ncellSize: 6"),
                         ("GS1",         "type: gs1\ndata: (01)04150123456782(10)LOT7(21)SN9\ncellSize: 6"),
                         ("styled",      "type: text\ntext: An Aztec Code\ncellSize: 6\ndark: #1D4ED8\nlight: #EFF6FF"),
                     ])
            {
                Assert.IsTrue(AztecBlockReader.TryRead(MatrixParser.Parse(language: "aztec", source:source), out _, out var wrong), wrong.Reason);

                var column = new StackPanel
                {
                    Margin            = new Thickness(14, 12, 14, 6),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom,   // so the captions share a baseline
                };
                column.Children.Add(VisualsSession.Unstaged(Alone.Drawn("aztec", source, AvaloniaStyles.Light)));
                column.Children.Add(new TextBlock
                {
                    Text                = caption,
                    FontFamily          = new FontFamily("Segoe UI"),
                    FontSize            = 12,
                    Foreground          = Brushes.Black,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                });
                row.Children.Add(column);
            }

            VisualsSession.Staged(row);
            row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            row.Arrange(new Rect(row.DesiredSize));
            row.UpdateLayout();

            using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(row.DesiredSize.Width), (int)Math.Ceiling(row.DesiredSize.Height)),
                                                      new Vector(96, 96));
            bitmap.Render(row);
            bitmap.Save(Path.Combine(folder, "aztec.png"));
        });
    }
}
