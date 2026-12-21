using System.Diagnostics;
using System.Text;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Markdown.Prose;

/// <summary>
/// A paragraph of many lines is laid in time that grows with its lines, not with their square: every line end in it asks whether it closes
/// what holds it, and that is answered from the end of the paragraph, where the answer is, rather than by reading the paragraph from its start.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("markdown-text")]
public class LongParagraphLayingTests
{
    [TestMethod]
    public void AParagraphOfThirtyThousandLines_IsLaidInSeconds() => UiThread.Run(() =>
    {
        var text = new StringBuilder();
        for (var line = 0; line < 30_000; line++) text.Append("words on line ").Append(line).Append('\n');

        var clock = Stopwatch.StartNew();
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, ContentLanguages.MarkdownLanguage);
        engine.EditedDocument = new EditedDocument(text.ToString());
        engine.Show(new ShownAs(AvaloniaStyles.Dark));
        engine.Fit(400);
        clock.Stop();

        Assert.IsTrue(engine.Laid.Height > 0, "the paragraph is laid");
        Assert.IsTrue(clock.Elapsed.TotalSeconds < 20, $"laying the paragraph took {clock.Elapsed.TotalSeconds:0.0}s");
    });
}
