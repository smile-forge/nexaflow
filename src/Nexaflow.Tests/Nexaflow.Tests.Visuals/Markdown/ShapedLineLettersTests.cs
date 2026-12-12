using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// Where a line's letters stand, asked once for the whole line (<see cref="ShapedLine.Letters"/>): each where the type engine sets it, asked a letter
/// at a time — over every line of every sample, in the faces text is shown as written in — and a line however long answered in its length's time.
/// </summary>
[TestClass]
[CoversNode("markdown-text")]
public class ShapedLineLettersTests
{
    [TestMethod]
    public void EveryLettersBox_IsWhereTheTypeEngineSetsThatLetter() => UiThread.Run(() =>
    {
        var medium = AvaloniaMedium.OnThisThread;
        var differing = new List<string>();
        var letters = 0;

        foreach (var family in (string[])["Consolas", "Segoe UI"])
        {
            var face = medium.Face(family);
            foreach (var path in TestSampleData.Files("markdown"))
                foreach (var text in File.ReadAllLines(path).Where(line => line.Length > 0))
                {
                    using var line = medium.Line(text, face, 14);
                    var placed = line.Letters();
                    var expected = OneAtATime(text, (AvaloniaFace)face, 14);

                    Assert.AreEqual(text.Length, placed.Count, "a box for every letter");
                    for (var at = 0; at < text.Length; at++, letters++)
                        if (!Alike(expected[at], placed[at]) && differing.Count < 10)
                            differing.Add($"{Path.GetFileName(path)} '{text}' @{at}: {expected[at]} asked one at a time, {placed[at]} asked for the line");
                }
        }

        Assert.IsTrue(letters > 10_000, $"only {letters} letter(s) were compared — are the samples there?");
        Assert.AreEqual(0, differing.Count, string.Join('\n', differing));
    });

    [TestMethod]
    public void ALineAHundredThousandLettersLong_IsAnsweredInItsLengthsTime() => UiThread.Run(() =>
    {
        var medium = AvaloniaMedium.OnThisThread;
        var face = medium.Face("Consolas");
        var text = string.Concat(Enumerable.Repeat("<w:r><w:t>word</w:t></w:r>", 4_000));

        using var line = medium.Line(text, face, 14);
        var clock = Stopwatch.StartNew();
        var placed = line.Letters();

        Assert.AreEqual(text.Length, placed.Count);
        Assert.IsTrue(clock.Elapsed < TimeSpan.FromSeconds(1), $"a hundred thousand letters took {clock.ElapsedMilliseconds} ms — a walk per letter, not one along the line");
    });

    /// <summary>Each letter of <paramref name="text"/> where the type engine sets it, asked for one at a time.</summary>
    private static LayoutRect[] OneAtATime(string text, AvaloniaFace face, double size)
    {
        var setting = AvaloniaLine.Run(face, size);
        using var line = TextFormatter.Current.FormatLine(new RunSource(text, FacedStretches.Of(text, [(0, setting)])), 0, double.PositiveInfinity,
                                                          new LineSetting(setting, TextAlignment.Left, TextWrapping.NoWrap), null)!;
        var boxes = new LayoutRect[text.Length];
        for (var at = 0; at < text.Length; at++)
        {
            boxes[at] = LayoutRect.Empty;
            foreach (var piece in line.GetTextBounds(at, 1))
                if (piece.Rectangle.Width > 0)
                {
                    var box = new LayoutRect(piece.Rectangle.X, 0, piece.Rectangle.Width, 1);
                    boxes[at] = boxes[at].IsEmpty ? box : LayoutRect.Union(boxes[at], box);
                }
        }

        return boxes;
    }

    private static bool Alike(LayoutRect expected, LayoutRect placed) =>
        expected.IsEmpty == placed.IsEmpty && (expected.IsEmpty || (Math.Abs(expected.X - placed.X) < 0.01 && Math.Abs(expected.Width - placed.Width) < 0.01));
}
