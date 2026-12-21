using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Visuals.Markdown.Docx;
using Nexaflow.Tests.Visuals.Markdown.Odt;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Editing;

/// <summary>
/// Where the caret may rest, found by going down into only the trees standing over an offset (<see cref="PlaceSpans"/>), is what the list of every
/// place a tree holds says (<see cref="LayoutTree.Places"/>): the places at each offset in its order, the place one step either way from each,
/// the nearest offset either side holding one, and the first and last — in every tree laid for every sample, prose, rich text, Word and
/// OpenDocument text alike, and every tree each puts down.
/// </summary>
[TestClass]
[CoversNode("markdown-caret-crossing")]
public class PlacesFoundByDescendingTests
{
    private const double Room = 640;

    [TestMethod]
    public void EveryPlaceFoundByDescending_IsThePlaceTheListHolds() => UiThread.Run(() =>
    {
        var faults = new List<string>();
        var trees = 0;

        foreach (var (name, language, text) in Documents())
        {
            var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, language).Lay(ContentDocument.Of(text), AvaloniaStyles.Light, Room, readOnly: false);
            foreach (var tree in Trees(laid.Tree))
            {
                trees++;
                Compared(name, tree, faults);
            }
        }

        Assert.IsTrue(trees > 100, $"only {trees} tree(s) were laid — are the samples being read?");
        Assert.AreEqual(0, faults.Count, $"{faults.Count} answer(s) differ from the list:\n" + string.Join("\n", faults.Take(30)));
    });

    [TestMethod]
    public void TheFirstPlaceBelowALine_AndTheLastAboveIt_FoundByDescending_AreWhatTheListSays() => UiThread.Run(() =>
    {
        var faults = new List<string>();

        foreach (var (name, language, text) in Documents())
        {
            var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, language).Lay(ContentDocument.Of(text), AvaloniaStyles.Light, Room, readOnly: false);
            foreach (var tree in Trees(laid.Tree))
            {
                var places = tree.Places;
                var tops = places.Select(place => place.Against.Bounds).Where(box => !box.IsEmpty).Select(box => box.Top).Distinct().OrderBy(top => top).ToList();
                var step = Math.Max(1, tops.Count / 20);

                for (var at = 0; at < tops.Count; at += step)
                    foreach (var line in new[] { tops[at] - 0.5, tops[at], tops[at] + 0.5 })
                    {
                        var below = places.FirstOrDefault(place => place.Against.Bounds is { IsEmpty: false } box && box.Top >= line);
                        var above = places.LastOrDefault(place => place.Against.Bounds is { IsEmpty: false } box && box.Top <= line);

                        if (tree.Spans.FirstBelow(line, null)?.Offset != (below.Exists ? below.Offset : null))
                            faults.Add($"{name} ({tree.Root.Kind}): first below {line:0.0} {tree.Spans.FirstBelow(line, null)?.Offset}, the list's {(below.Exists ? below.Offset : null)}");
                        if (tree.Spans.LastAbove(line, null)?.Offset != (above.Exists ? above.Offset : null))
                            faults.Add($"{name} ({tree.Root.Kind}): last above {line:0.0} {tree.Spans.LastAbove(line, null)?.Offset}, the list's {(above.Exists ? above.Offset : null)}");
                    }
            }
        }

        Assert.AreEqual(0, faults.Count, $"{faults.Count} answer(s) differ from the list:\n" + string.Join("\n", faults.Take(30)));
    });

    /// <summary>Every answer the tree's places give by descending, against its list — each that differs told to <paramref name="faults"/>.</summary>
    private static void Compared(string name, LayoutTree tree, List<string> faults)
    {
        var places = tree.Places;
        var spans = tree.Spans;

        void Fault(string said) => faults.Add($"{name} ({tree.Root.Kind}, {tree.Count} pieces): {said}");

        if (spans.First != (places.Count > 0 ? places[0].Offset : null) || spans.Last != (places.Count > 0 ? places[^1].Offset : null))
            Fault($"first and last {spans.First}..{spans.Last}, the list's {(places.Count > 0 ? $"{places[0].Offset}..{places[^1].Offset}" : "none")}");

        var stops = places.Select(place => place.Offset).Distinct().ToList();

        for (var stop = 0; stop < stops.Count; stop++)
        {
            var offset = stops[stop];
            var held = places.Where(place => place.Offset == offset).ToList();
            var found = spans.PlacesStandingAt(offset);

            if (!found.SequenceEqual(held)) Fault($"at {offset}: {Said(found)}, the list {Said(held)}");

            int? after = stop + 1 < stops.Count ? stops[stop + 1] : null;
            int? before = stop > 0 ? stops[stop - 1] : null;
            if (spans.StopPast(offset, forward: true) != after) Fault($"past {offset} forward: {spans.StopPast(offset, true)}, the list {after}");
            if (spans.StopPast(offset, forward: false) != before) Fault($"past {offset} back: {spans.StopPast(offset, false)}, the list {before}");

            // Between two stops, nothing is found, and the nearest either side are the stops round it.
            if (after is { } next && next > offset + 1)
            {
                if (spans.PlacesStandingAt(offset + 1).Count > 0) Fault($"at {offset + 1}, where the list holds nothing: {Said(spans.PlacesStandingAt(offset + 1))}");
                if (spans.StopPast(offset + 1, forward: true) != next) Fault($"past {offset + 1} forward: {spans.StopPast(offset + 1, true)}, the list {next}");
                if (spans.StopPast(offset + 1, forward: false) != offset) Fault($"past {offset + 1} back: {spans.StopPast(offset + 1, false)}, the list {offset}");
            }
        }

        for (var at = 0; at < places.Count; at++)
        {
            CaretPlace? next = at + 1 < places.Count ? places[at + 1] : null;
            CaretPlace? back = at > 0 ? places[at - 1] : null;

            if (spans.Beside(places[at], forward: true) != next) Fault($"one on from place {at} at {places[at].Offset}: {Said(spans.Beside(places[at], true))}, the list {Said(next)}");
            if (spans.Beside(places[at], forward: false) != back) Fault($"one back from place {at} at {places[at].Offset}: {Said(spans.Beside(places[at], false))}, the list {Said(back)}");
        }
    }

    /// <summary><paramref name="tree"/> and every tree put down in it, however deep.</summary>
    private static IEnumerable<LayoutTree> Trees(LayoutTree tree)
    {
        yield return tree;

        foreach (var (_, mount) in tree.Mounts)
            foreach (var within in Trees(mount.Tree))
                yield return within;
    }

    /// <summary>Every prose and rich text sample, a Word document with a header, notes and a table, one whose runs wrap from line to line, and an OpenDocument text.</summary>
    private static IEnumerable<(string Name, string Language, string Text)> Documents()
    {
        foreach (var path in TestSampleData.Files("markdown").OrderBy(path => path, StringComparer.Ordinal))
            yield return (Path.GetFileName(path), ContentLanguages.MarkdownLanguage, File.ReadAllText(path).Replace("\r\n", "\n"));

        foreach (var path in TestSampleData.Files("rtf").OrderBy(path => path, StringComparer.Ordinal))
            yield return (Path.GetFileName(path), RtfParser.Language, File.ReadAllText(path));

        yield return ("a Word document with a header, notes and a table", DocxParser.Language, DocxKeptLayingTests.Sample);
        yield return ("a Word document whose runs wrap", DocxParser.Language, Wrapping());
        yield return ("an OpenDocument text", OdtParser.Language, OdtKeptLayingTests.Sample);
    }

    /// <summary>A Word document of paragraphs each of many runs, long enough that runs break from one line onto the next.</summary>
    private static string Wrapping()
    {
        var body = new StringBuilder();
        for (var paragraph = 0; paragraph < 12; paragraph++)
        {
            body.Append("<w:p>");
            for (var run = 0; run < 12; run++)
                body.Append(run % 3 == 0 ? "<w:r><w:rPr><w:b/></w:rPr>" : "<w:r>").Append($"<w:t xml:space=\"preserve\">words of run {run} said in paragraph {paragraph} </w:t></w:r>");
            body.Append("</w:p>");
        }

        return DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
               + "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>"
               + body
               + "<w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\"/></w:sectPr>"
               + "</w:body></w:document>";
    }

    private static string Said(CaretPlace? place) => place is { } held ? $"{(held.Trailing ? "after" : "before")} {held.Against.Kind}@{held.Against.At} at {held.Offset}" : "none";

    private static string Said(IEnumerable<CaretPlace> places) => "[" + string.Join(", ", places.Select(place => Said(place))) + "]";
}
