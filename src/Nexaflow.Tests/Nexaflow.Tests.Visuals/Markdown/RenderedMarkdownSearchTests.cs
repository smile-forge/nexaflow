using System.Collections.Generic;
using Nexaflow.Features.Common.Search;
using Nexaflow.Markdown.Engine;
using Nexaflow.Search;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// The rendered-text search that the markdown editor and the email body share. It matches the VISIBLE words
/// (not the markdown source) and highlights them in place — so these assert whole-word/wildcard semantics
/// hold against rendered text, and that clearing leaves the document as it was.
/// <para>Interactive desktop only — the editor builds its document during a render pass. Run with
/// <c>--filter "TestCategory=UI"</c>.</para>
/// </summary>
[TestClass]
[TestCategory("Desktop")]
[DoNotParallelize]   // each case spins an off-screen Window; concurrent WPF layout makes the counts flaky
[NoCoverage("exercises the shared rendered-search helper across surfaces, not one product node")]
public class RenderedMarkdownSearchTests
{
    private static TextSearchMatcher Matcher(string query, bool regex = false)
    {
        Assert.IsTrue(TextSearchMatcher.TryCreate(new SearchRequest(query, IsRegex: regex), out var m, out var err), err);
        return m!;
    }

    // Words containing "fig": "figures" (heading), then "config", "fig", "prefigure" (body).
    //   fig   (whole word)  → 1 : the standalone "fig"
    //   fig*  (prefix)      → 2 : "figures", "fig"
    //   *fig* (substring)   → 4 : "figures", "config", "fig", "prefigure"
    private const string Doc = """
        # Heading about figures

        The config value and a fig, but not prefigure.
        """;

    // The editor must be built and driven on an STA thread (UiThread.Run), like the other editor UI tests.
    private static void InEditor(System.Action<NexaTextSurface> test) =>
        UiThread.Run(() => MarkdownEditorHarness.Run(Doc, test));

    [TestMethod]
    public void WildcardPrefix_MatchesWholeWordsInRenderedText() => InEditor(editor =>
    {
        // "fig*" is a word starting "fig": the heading's "figures" and the body's "fig" — but NOT the
        // "fig" buried inside "config" or "prefigure".
        var matches = Found(editor, Matcher("fig*"));

        Assert.AreEqual(2, matches.Count, "figures + fig, not config/prefigure");
        Assert.IsTrue(matches.All(m => m.Preview.Length > 0));
    });

    [TestMethod]
    public void LiteralWord_DoesNotMatchInsideALongerWord() => InEditor(editor =>
    {
        // "fig" as a bare literal is the whole word only — "figure"/"config"/"prefigure" are not it.
        var matches = Found(editor, Matcher("fig"));
        Assert.AreEqual(1, matches.Count, "only the standalone 'fig'");
    });

    [TestMethod]
    public void Substring_MatchesInsideWords_WhenAskedFor() => InEditor(editor =>
    {
        // "*fig*" is the substring escape hatch: figure, fig, config, prefigure — every word containing it.
        var matches = Found(editor, Matcher("*fig*"));
        Assert.AreEqual(4, matches.Count);
    });

    [TestMethod]
    public void FirstMatch_IsScrolledIntoView() =>
        UiThread.Run(() =>
        {
            // A tall document whose only match sits well below the fold — navigating to it must scroll.
            var tall = "top of the document\n\n"
                     + string.Concat(System.Linq.Enumerable.Repeat("filler paragraph line\n\n", 200))
                     + "the unmistakable zebra at the end\n";
            MarkdownEditorHarness.Run(tall, editor =>
            {
                Assert.AreEqual(0d, MarkdownEditorHarness.Scrolled(editor).Offset, "starts at the top");

                var matches = Found(editor, Matcher("zebra"));
                editor.UpdateLayout();

                var scrolled = MarkdownEditorHarness.Scrolled(editor);

                Assert.AreEqual(1, matches.Count);
                Assert.IsTrue(scrolled.Offset > 0,
                    $"offset={scrolled.Offset} extent={scrolled.Extent} viewport={scrolled.Viewport}");
            });
        });

    [TestMethod]
    public void InALongDocument_AMatchNotLaidYet_IsLaidTo_AndScrolledIntoView() =>
        UiThread.Run(() =>
        {
            // Long enough to be laid a stretch at a time, with its only match far past the first stretch.
            var filler = string.Concat(System.Linq.Enumerable.Repeat("filler paragraph line with some words in it\n\n", 4000));
            var tall = "top of the document\n\n" + filler + "the unmistakable zebra far down\n\n" + filler;
            var zebra = tall.IndexOf("zebra", System.StringComparison.Ordinal);

            MarkdownEditorHarness.Run(tall, editor =>
            {
                var matches = Found(editor, Matcher("zebra"));

                // Laying to it is the engine's, a stretch at a time between frames; it arrives once that is done.
                for (var turn = 0; turn < 100 && editor.ShownFrom < zebra / 2; turn++)
                {
                    MarkdownEditorHarness.Pump();
                    editor.UpdateLayout();
                    System.Threading.Thread.Sleep(20);
                }

                Assert.AreEqual(1, matches.Count);
                Assert.IsTrue(editor.ShownFrom > zebra / 2 && editor.ShownFrom <= zebra,
                    $"shown from {editor.ShownFrom}, the match is at {zebra}");
            });
        });

    [TestMethod]
    public void ClearingSearch_RestoresTheDocument() =>
        UiThread.Run(() => MarkdownEditorHarness.Run(Doc, editor =>
        {
            var before = MarkdownEditorHarness.Showing(editor);

            Found(editor, Matcher("fig*"));
            editor.Stop();

            Assert.AreEqual(before, MarkdownEditorHarness.Showing(editor),
                "clearing the search leaves the rendered text unchanged");
        }));

    /// <summary>What a page's search does with the surface: hands it the occurrences its query matches, and lists what it found.</summary>
    private static IReadOnlyList<RenderedMatch> Found(NexaTextSurface editor, TextSearchMatcher matcher)
    {
        editor.Find(matcher.Occurrences);
        return RenderedMatch.All(editor.Found.Count, editor.Preview);
    }
}
