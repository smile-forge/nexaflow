using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Media;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Chemistry;
using Nexaflow.Markdown.Latex;
using Nexaflow.Markdown.Mermaid;
using Nexaflow.Markdown.Music.Abc;
using Nexaflow.Markdown.Music.LilyPond;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Prose;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Engine.Mermaid;
using System.Diagnostics.Tracing;
using System.Threading;
using Avalonia;
using Nexaflow.Markdown.Editing;
using System.Text;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Prose;
using Nexaflow.Markdown.Odt;
using Avalonia.Media.Imaging;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// What laying a markdown document costs, step by step — run by hand, over the sample corpus and the largest document
/// in the repository, to see where the time goes and whether a change moved it.
///
/// <para>
/// Opt-in: set <c>NEXAFLOW_MARKDOWN_BENCH</c> to a folder and each run writes one <c>markdown-bench-*.json</c> there.
/// <c>tools/bench/Run-MarkdownBench.ps1</c> builds Release, labels the run with the commit and runs it. A timing is a
/// comparison, not an absolute: runs are only compared on one machine, in one configuration. Every sample is timed from a
/// collected heap, so it pays for the collections its own work makes and none another sample's left due.
/// </para>
/// <para>
/// Per document it times <b>open</b> — a document laid for the first time — and <b>edit</b>, the same document laid again
/// after one character is typed in the middle of it, which is what a keystroke costs and what reusing unchanged layout
/// can win back. Then each step on its own: the reading of its blocks and words, each stage the document is read by, the builder
/// (and within it, what the nested languages cost and what is markdown's own), and painting what was laid. Across the
/// corpus it totals every nested language, every stage of each language's own pipeline, and every kind of block.
/// </para>
/// <para>
/// Rich text and OpenDocument text go through the same steps, each in totals of its own — their samples, and one long document of
/// each written as a word processor writes one — so the markdown totals still compare with every run taken before either was measured.
/// </para>
/// <para>
/// And what reading a long document costs once it is open — scrolling, pointing, dragging and picking everything out, on a
/// surface in a window — over a generated lecture script full of formulas and the largest document in the repository: see
/// <c>MarkdownLayoutBench.Reading.cs</c>.
/// </para>
/// </summary>
[TestClass]
[TestCategory("Bench")]
[DoNotParallelize]
[NoCoverage("a measurement to read, not a check")]
public partial class MarkdownLayoutBench
{
    private const string Folder = "NEXAFLOW_MARKDOWN_BENCH";

    /// <summary>How many times each step is timed; the median is kept.</summary>
    private const int Runs = 5;

    /// <summary>The width every document is laid in — a comfortable reading column.</summary>
    private const double Room = 900;

    [TestMethod]
    public void WhereLayingADocumentSpendsItsTime() => UiThread.Run(() =>
    {
        var folder = Environment.GetEnvironmentVariable(Folder);
        if (string.IsNullOrWhiteSpace(folder)) { Assert.Inconclusive($"set {Folder} to a folder to write the run to"); return; }

        var docs = TestSampleData.Files("markdown").OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
        docs.Add(Path.GetFullPath(Path.Combine(TestSampleData.Root, "..", "docs", "MarkdownSupport.md")));

        var style = AvaloniaStyles.Dark;
        var inputs = ContentInputs.None;

        var rows = new List<Dictionary<string, object>>();
        var languages = new Dictionary<string, (int Count, double Ms, double Kb)>();
        var stages = new Dictionary<string, (int Count, double Ms, double Kb)>();
        var kinds = new Dictionary<string, (int Count, double Ms, double Kb)>();

        foreach (var path in docs)
        {
            var text = File.ReadAllText(path);
        rows.Add(Document(Path.GetFileName(path), text, ContentLanguages.MarkdownLanguage, style, inputs, languages, stages, kinds));
        }

        // Rich text, through the same steps: the samples, and one long document written as a word processor writes one. Kept
        // apart in its own totals, so the corpus totals still compare with every run taken before rich text was measured.
        var rich = new List<Dictionary<string, object>>();

        foreach (var path in TestSampleData.Files("rtf").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            rich.Add(Document(Path.GetFileName(path), File.ReadAllText(path, Encoding.Latin1), RtfParser.Language, style, inputs, languages, stages, kinds));

        rich.Add(Document($"generated-{LongRichText}-paragraphs.rtf", RichText(LongRichText), RtfParser.Language, style, inputs, languages, stages, kinds));

        // OpenDocument text, through the same steps and in totals of its own: the sample document, and one as long as the long rich
        // text, written as a word processor writes one — laid as the pages it prints on.
        var odt = new List<Dictionary<string, object>>
        {
            Document("sample.odt", OdtTexts.Document, OdtParser.Language, style, inputs, languages, stages, kinds),
            Document($"generated-{LongRichText}-paragraphs.odt", OpenText(LongRichText), OdtParser.Language, style, inputs, languages, stages, kinds),
        };

        var run = new Dictionary<string, object>
        {
            ["label"] = Environment.GetEnvironmentVariable("NEXAFLOW_BENCH_LABEL") ?? "",
            ["commit"] = Environment.GetEnvironmentVariable("NEXAFLOW_BENCH_COMMIT") ?? "",
#if DEBUG
            ["configuration"] = "Debug",
#else
            ["configuration"] = "Release",
#endif
            ["machine"] = Environment.MachineName,
            ["pace"] = Pace(),
            ["when"] = DateTimeOffset.Now.ToString("o"),
            ["runs"] = Runs,
            ["room"] = Room,
            ["documents"] = (List<Dictionary<string, object>>)[.. rows, .. rich, .. odt],
            ["totals"] = Totals(rows),
            ["rtfTotals"] = Totals(rich),
            ["odtTotals"] = Totals(odt),
            ["languages"] = Listed(languages),
            ["languageStages"] = Listed(stages),
            ["blockKinds"] = Listed(kinds),
            ["memory"] = Memory(File.ReadAllText(Profiled(docs)), style, inputs),
            // Read on a surface in a window, which only the UI thread may make.
            ["reading"] = VisualsSession.OnUi(() => Readings(docs[^1])),
        };

        Directory.CreateDirectory(folder!);
        var file = Path.Combine(folder!, $"markdown-bench-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        File.WriteAllText(file, JsonSerializer.Serialize(run, new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine(file);
    });

    /// <summary>One document, step by step.</summary>
    private static Dictionary<string, object> Document(string name, string text, string language, LayoutStyle style, ContentInputs inputs,
                                                       Dictionary<string, (int Count, double Ms, double Kb)> languages,
                                                       Dictionary<string, (int Count, double Ms, double Kb)> stages,
                                                       Dictionary<string, (int Count, double Ms, double Kb)> kinds)
    {
        var (open, openKb) = Cost(() => new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, language, inputs).Lay(ContentDocument.Of(text), style, Room, false));

        // Opening it as a page does: shown at the room with a screen of it on screen, which for a document long enough to be
        // shown a stretch at a time lays only as far as that — and what the page holds once the rest has been read behind it.
        var (opened, openedKb) = Opening(text, language, style, inputs);
        var openedPieces = Opened(text, language, style, inputs).Laid.Tree.Count;
        var retainedOpened = Retained(() => Opened(text, language, style, inputs));

        // A keystroke: the same content, laid again with one more character in the middle — a different one each time,
        // so nothing laid before is the answer.
        var content = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, language, inputs);
        content.Lay(ContentDocument.Of(text), style, Room, false);
        var middle = Middle(text, language);
        var typed = 0;
        var (edit, editKb) = Cost(() => content.Lay(ContentDocument.Of(text.Insert(middle, new string('x', ++typed))), style, Room, false));

        // A language other than markdown is read by its own parser and stages, as the engine reads it.
        var spoken = language == ContentLanguages.MarkdownLanguage ? null : ContentLanguages.For(language) ?? throw new InvalidOperationException($"no language {language}");

        ContentNode read = null!;
        var tRead = Median(() => read = spoken is null ? MarkdownParser.Parsing()(text).Tree : spoken.Parser()(text).Tree);

        IAstStage[] pipeline = spoken is not null
            ? [.. spoken.Stages(read, new ContentShowing(language, style, false, null, 0, inputs) { Reads = ContentLanguages.Reads }).OfType<IAstStage>()]
            :
        [
            new Nexaflow.Markdown.Engine.Stages.WithImages(inputs.Pictures),
            new Nexaflow.Markdown.Engine.Stages.WithLinks(inputs.Links),

            // Timed against itself: from the second run every block is the one it was, so every block is compared whole.
            new Nexaflow.Markdown.Layout.Prose.WithUnchanged(),
        ];

        var tree = read;
        var staged = new Dictionary<string, object>();

        foreach (var stage in pipeline)
        {
            var input = tree;
            staged[stage.Name] = Round(Median(() => stage.Run(input)));

            // What is built from below is built from nothing: a reading saying which blocks are unchanged would hand the
            // second build what the first one laid.
            if (stage is not Nexaflow.Markdown.Layout.Prose.WithUnchanged) tree = stage.Run(input);
        }

        var reading = ContentReading.Of(tree);

        // Laying out is the engine's, parse and all: what building costs is what is left of laying it out once reading it and
        // working it over are taken away.
        Laid laid = null!;
        var whole = Median(() => laid = Laying.Lay(language, text, Room, style, writing: true, inputs: inputs));
        var build = Math.Max(0, whole - tRead - staged.Values.Sum(Convert.ToDouble));

        var nested = 0.0;
        var count = 0;

        foreach (var part in language == ContentLanguages.MarkdownLanguage ? reading.Root.SelfAndDescendants() : [])
        {
            if (ContentLanguages.Held(part) is null || part.Part(Roles.Body) is not { } body) continue;

            count++;
            var named = ContentNested.Language(part)!.ToLowerInvariant();
            var (start, length) = ContentNested.Own(body);
            var own = text.Substring(start, length);

            var (laying, laidKb) = Cost(() => Laying.Lay(named, own, Room, style, writing: true, inputs: inputs));
            nested += laying;
            Add(languages, named, laying, laidKb);

            Language(named, own, style, inputs, stages);
        }

        foreach (var block in language == ContentLanguages.MarkdownLanguage ? reading.Root.Children.Where(part => part.Role != Roles.Trivia && !part.Derived) : [])
        {
            var source = block.Print();
            var (blockMs, blockKb) = Cost(() => Laying.Lay(ContentLanguages.MarkdownLanguage, source, Room, style, writing: true));
            Add(kinds, block.Kind, blockMs, blockKb);
        }

        // Painting what was just laid, as a keystroke does; and painting the same tree again, as a caret blink or a
        // change of selection does — the two differ by whatever painting keeps from one time to the next.
        var (paint, paintKb) = Timed(() => Laying.Lay(language, text, Room, style, writing: true, inputs: inputs),
                          fresh => Painted(fresh, style));
        var repaint = Median(() => Painted(laid, style));

        // The same, as a window showing a screen of it paints it: only what is near the screen.
        var (paintShown, paintShownKb) = Timed(() => Laying.Lay(language, text, Room, style, writing: true, inputs: inputs),
                                               fresh => Painted(fresh, style, Screen));

        // Painting what a keystroke laid, where the page was painted before it: what was kept of the blocks nobody typed in
        // is drawn as it was, and only the block typed in is painted.
        var painter = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, language, inputs);
        Painted(painter.Lay(ContentDocument.Of(text), style, Room, false), style);
        var retyped = 0;
        var (editPaint, editPaintKb) = Timed(() => painter.Lay(ContentDocument.Of(text.Insert(middle, new string('x', ++retyped))), style, Room, false),
                                             typedIn => Painted(typedIn, style));

        // What a document open for writing holds on to once it is on the page: its tree, the pictures its blocks keep,
        // and the reading kept so the next keystroke knows which blocks it has not touched.
        var retained = Retained(() =>
        {
            var held = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, language, inputs);
            var shown = held.Lay(ContentDocument.Of(text), style, Room, false);
            Painted(shown, style);

            return (held, shown);
        });

        var retainedShown = Retained(() =>
        {
            var held = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, language, inputs);
            var shown = held.Lay(ContentDocument.Of(text), style, Room, false);
            Painted(shown, style, Screen);

            return (held, shown);
        });

        return new Dictionary<string, object>
        {
            ["name"] = name,
            ["language"] = language,
            ["kb"] = Math.Round(text.Length / 1024.0, 1),
            ["lines"] = text.Count(c => c == '\n'),
            ["blocks"] = read.Children.Count(child => child.Role != Roles.Trivia && !child.IsDerived),
            ["nestedCount"] = count,
            ["pieces"] = laid.Root.SelfAndDescendants().Count(),
            ["open"] = Round(open),
            ["opened"] = Round(opened),
            ["openedKb"] = Math.Round(openedKb, 1),
            ["openedPieces"] = openedPieces,
            ["retainedOpenedKb"] = Math.Round(retainedOpened, 1),
            ["edit"] = Round(edit),
            ["read"] = Round(tRead),
            ["stages"] = staged,
            
            ["build"] = Round(build),
            ["nested"] = Round(nested),
            ["buildOwn"] = Round(Math.Max(0, build - nested)),
            ["paint"] = Round(paint),
            ["repaint"] = Round(repaint),
            ["editPaint"] = Round(editPaint),
            ["openKb"] = Math.Round(openKb, 1),
            ["editKb"] = Math.Round(editKb, 1),
            ["paintKb"] = Math.Round(paintKb, 1),
            ["editPaintKb"] = Math.Round(editPaintKb, 1),
            ["retainedKb"] = Math.Round(retained, 1),
            ["paintShown"] = Round(paintShown),
            ["paintShownKb"] = Math.Round(paintShownKb, 1),
            ["retainedShownKb"] = Math.Round(retainedShown, 1),
        };
    }

    /// <summary>A nested language's own parse and each of its stages, and what laying it out costs whole.</summary>
    private static void Language(string language, string source, LayoutStyle style, ContentInputs inputs,
                                 Dictionary<string, (int Count, double Ms, double Kb)> stages)
    {
        try
        {
            if (ContentLanguages.For(language) is not { } read) return;

            var parse = read.Parser();
            var tree = Time(stages, $"{language}: parse", () => parse(source).Tree);

            var showing = new ContentShowing(language, style, false, null, 0, inputs) { Reads = ContentLanguages.Reads };

            Staged(stages, language, tree, read.Stages(tree, showing).OfType<IAstStage>());
            Time(stages, $"{language}: lay", () => Laying.Lay(language, source, Room, style, inputs: inputs));
        }
        catch (Exception ex)
        {
            Add(stages, $"{language}: threw {ex.GetType().Name}", 0, 0);
        }
    }

    private static ContentNode Staged(Dictionary<string, (int Count, double Ms, double Kb)> into, string language, ContentNode tree,
                                      IEnumerable<IAstStage> pipeline)
    {
        foreach (var stage in pipeline)
        {
            var input = tree;
            tree = Time(into, $"{language}: {stage.Name}", () => stage.Run(input));
        }

        return tree;
    }

    /// <summary>
    /// Where a character typed into the middle of <paramref name="text"/> goes: the start of the word nearest before its middle — in a document
    /// written as XML, a word of its text, never a place inside a tag.
    /// </summary>
    private static int Middle(string text, string language = ContentLanguages.MarkdownLanguage)
    {
        var xml = language == OdtParser.Language;
        var at = text.Length / 2;

        while (at > 0 && (!char.IsWhiteSpace(text[at - 1]) || (xml && text.LastIndexOf('<', at - 1) > text.LastIndexOf('>', at - 1)))) at--;
        return at;
    }

    /// <summary>
    /// <paramref name="text"/> opened as a page opens it: an engine showing it, a screen of it on screen, laid at the room — with
    /// whatever it reads in the background read, so what it holds is what an open page holds once that is done.
    /// </summary>
    private static ContentEngine Opened(string text, string language, LayoutStyle style, ContentInputs inputs)
    {
        var engine = Shown(text, language, style, inputs);
        engine.ReadingRest.Wait();

        return engine;
    }

    private static ContentEngine Shown(string text, string language, LayoutStyle style, ContentInputs inputs)
    {
        // In the order a surface does it: told how to show it, given its room as the window lays it out, and then handed the document.
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, language);
        engine.View.OnScreen = Screen.ToLayout();
        engine.Show(new ShownAs(style) { Inputs = inputs });
        engine.Fit(Room);
        engine.EditedDocument = new EditedDocument(text);

        return engine;
    }

    /// <summary>
    /// The medians of <see cref="Runs"/> openings, after one to warm up: how long the page took to show, and how much that
    /// allocated — the reading of the rest behind it waited for between runs, untimed, and each run from a collected heap
    /// (<see cref="FromACollectedHeap"/>), so no run is slowed by the last.
    /// </summary>
    private static (double Ms, double Kb) Opening(string text, string language, LayoutStyle style, ContentInputs inputs)
    {
        Opened(text, language, style, inputs);

        var times = new double[Runs];
        var bytes = new double[Runs];

        for (var at = 0; at < Runs; at++)
        {
        FromACollectedHeap();
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();

            var engine = Shown(text, language, style, inputs);

            times[at] = clock.Elapsed.TotalMilliseconds;
            bytes[at] = (GC.GetAllocatedBytesForCurrentThread() - allocated) / 1024.0;

            engine.ReadingRest.Wait();
        }

        Array.Sort(times);
        Array.Sort(bytes);
        return (times[Runs / 2], bytes[Runs / 2]);
    }

    /// <summary>How many paragraphs the long rich-text document has: enough that laying all of it is what opening it costs.</summary>
    private const int LongRichText = 2000;

    /// <summary>
    /// A long document in RTF, written as a word processor writes one: a bold heading before every paragraph, and words in the
    /// paragraph set italic, bold or in a colour. The same every run, so runs compare.
    /// </summary>
    private static string RichText(int paragraphs)
    {
        string[] words = ["lorem", "ipsum", "dolor", "sit", "amet", "consectetur", "adipiscing", "elit", "sed", "do", "eiusmod",
                          "tempor", "incididunt", "labore", "magna", "aliqua"];

        var text = new StringBuilder(@"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fswiss Arial;}}{\colortbl ;\red0\green0\blue128;}\f0\fs24");
        text.Append('\n');
        var next = 0;

        for (var at = 1; at <= paragraphs; at++)
        {
            text.Append(@"\pard\sa120{\b Paragraph ").Append(at).Append(@"}\par").Append('\n').Append(@"\pard\sa120 ");

            for (var word = 0; word < 60; word++)
            {
                var said = words[next++ % words.Length];

                text.Append(word % 11 == 3 ? @"{\i " + said + "}"
                          : word % 13 == 5 ? @"{\b " + said + "}"
                          : word % 17 == 7 ? @"{\cf1 " + said + "}"
                          : said).Append(' ');
            }

            text.Append(@"\par").Append('\n');
        }

        return text.Append('}').ToString();
    }

    /// <summary>
    /// The long rich text's twin in OpenDocument: the sample's styles, and the same paragraphs — a bold heading before each, and words in it set
    /// italic, bold or in a colour by spans — in a content part, as a word processor writes one. The same every run, so runs compare.
    /// </summary>
    private static string OpenText(int paragraphs)
    {
        string[] words = ["lorem", "ipsum", "dolor", "sit", "amet", "consectetur", "adipiscing", "elit", "sed", "do", "eiusmod",
                          "tempor", "incididunt", "labore", "magna", "aliqua"];

        var text = new StringBuilder(OdtTexts.Styles).Append('\n')
            .Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-content xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" ")
            .Append("xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" ")
            .Append("xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\" office:version=\"1.3\"><office:automatic-styles>")
            .Append("<style:style style:name=\"T1\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style>")
            .Append("<style:style style:name=\"T2\" style:family=\"text\"><style:text-properties fo:color=\"#000080\"/></style:style>")
            .Append("</office:automatic-styles><office:body><office:text>\n");
        var next = 0;

        for (var at = 1; at <= paragraphs; at++)
        {
            text.Append("<text:p text:style-name=\"Text_20_body\"><text:span text:style-name=\"T1\">Paragraph ").Append(at).Append("</text:span></text:p>\n")
                .Append("<text:p text:style-name=\"Text_20_body\">");

            for (var word = 0; word < 60; word++)
            {
                var said = words[next++ % words.Length];

                text.Append(word % 11 == 3 ? "<text:span text:style-name=\"Emphasis\">" + said + "</text:span>"
                          : word % 13 == 5 ? "<text:span text:style-name=\"T1\">" + said + "</text:span>"
                          : word % 17 == 7 ? "<text:span text:style-name=\"T2\">" + said + "</text:span>"
                          : said).Append(' ');
            }

            text.Append("</text:p>\n");
        }

        return text.Append("</office:text></office:body></office:document-content>").ToString();
    }

    private static Dictionary<string, object> Totals(List<Dictionary<string, object>> rows)
    {
        double Sum(string key) => Round(rows.Sum(row => Convert.ToDouble(row[key])));

        return new Dictionary<string, object>
        {
            ["open"] = Sum("open"),
            ["opened"] = Sum("opened"),
            ["openedKb"] = Sum("openedKb"),
            ["retainedOpenedKb"] = Sum("retainedOpenedKb"),
            ["edit"] = Sum("edit"),
            ["read"] = Sum("read"),
            ["stages"] = Round(rows.Sum(row => ((Dictionary<string, object>)row["stages"]).Values.Sum(Convert.ToDouble))),
            ["build"] = Sum("build"),
            ["nested"] = Sum("nested"),
            ["buildOwn"] = Sum("buildOwn"),
            ["paint"] = Sum("paint"),
            ["repaint"] = Sum("repaint"),
            ["editPaint"] = Sum("editPaint"),
            ["openKb"] = Sum("openKb"),
            ["editKb"] = Sum("editKb"),
            ["paintKb"] = Sum("paintKb"),
            ["editPaintKb"] = Sum("editPaintKb"),
            ["retainedKb"] = Sum("retainedKb"),
            ["paintShown"] = Sum("paintShown"),
            ["paintShownKb"] = Sum("paintShownKb"),
            ["retainedShownKb"] = Sum("retainedShownKb"),
        };
    }

    private static List<Dictionary<string, object>> Listed(Dictionary<string, (int Count, double Ms, double Kb)> totals) =>
        [.. totals.OrderByDescending(entry => entry.Value.Ms).Select(entry => new Dictionary<string, object>
        {
            ["name"] = entry.Key,
            ["count"] = entry.Value.Count,
            ["ms"] = Round(entry.Value.Ms),
            ["kb"] = Round(entry.Value.Kb),
        })];

    /// <summary>
    /// <paramref name="run"/>, with what it costs told to <paramref name="into"/> under <paramref name="name"/>.
    ///
    /// <para>
    /// Both what it takes and what it allocates, because the two answer different questions and only one of them is
    /// trustworthy on a machine doing anything else: a time is worth comparing only with one taken minutes earlier,
    /// where an allocation is the same on any machine on any day.
    /// </para>
    /// </summary>
    private static T Time<T>(Dictionary<string, (int Count, double Ms, double Kb)> into, string name, Func<T> run)
    {
        var result = run();
        var (ms, kb) = Cost(() => result = run());

        Add(into, name, ms, kb);
        return result;
    }

    private static void Add(Dictionary<string, (int Count, double Ms, double Kb)> into, string name, double ms, double kb)
    {
        var (count, ran, allocated) = into.GetValueOrDefault(name);
        into[name] = (count + 1, ran + ms, allocated + kb);
    }

    private static double Round(double ms) => Math.Round(ms, 3);

    /// <summary>Paints a laid tree as the element does, and says how long that took — all of it, or what is near <paramref name="showing"/>.</summary>
    private static double Painted(Laid laid, LayoutStyle style, Rect? showing = null)
    {
        var clock = Stopwatch.StartNew();
        using var target = new RenderTargetBitmap(new PixelSize(1, 1));

        using (var dc = target.CreateDrawingContext()) AvaloniaPainter.Paint(dc, laid.Root, style.Text.Brush(), showing?.ToLayout());

        return clock.Elapsed.TotalMilliseconds;
    }

    /// <summary>A screen's worth of the document, at the top — what a window opening it shows.</summary>
    private static readonly Rect Screen = new(0, 0, Room, 1000);

    /// <summary>
    /// The medians of <see cref="Runs"/> runs of <paramref name="timed"/>, each on something <paramref name="make"/> made afresh,
    /// untimed, and from a collected heap (<see cref="FromACollectedHeap"/>): how long it said it took, and how much it allocated.
    /// </summary>
    private static (double Ms, double Kb) Timed<T>(Func<T> make, Func<T, double> timed)
    {
        timed(make());
        var times = new double[Runs];
        var bytes = new double[Runs];

        for (var at = 0; at < Runs; at++)
        {
            var made = make();
            FromACollectedHeap();
            var allocated = GC.GetAllocatedBytesForCurrentThread();

            times[at] = timed(made);
            bytes[at] = (GC.GetAllocatedBytesForCurrentThread() - allocated) / 1024.0;
        }

        Array.Sort(times);
        Array.Sort(bytes);
        return (times[Runs / 2], bytes[Runs / 2]);
    }

    /// <summary>The median of <see cref="Runs"/> timings, after one run to warm up.</summary>
    private static double Median(Action run) => Cost(run).Ms;

    /// <summary>
    /// The medians of <see cref="Runs"/> runs, after one to warm up, each from a collected heap (<see cref="FromACollectedHeap"/>): how
    /// long each took, and how much it allocated — which is what the collector is left to clear up after every keystroke, whatever it
    /// cost at the time.
    /// </summary>
    private static (double Ms, double Kb) Cost(Action run)
    {
        run();
        var times = new double[Runs];
        var bytes = new double[Runs];

        for (var at = 0; at < Runs; at++)
        {
        FromACollectedHeap();
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();

            run();

            times[at] = clock.Elapsed.TotalMilliseconds;
            bytes[at] = (GC.GetAllocatedBytesForCurrentThread() - allocated) / 1024.0;
        }

        Array.Sort(times);
        Array.Sort(bytes);
        return (times[Runs / 2], bytes[Runs / 2]);
    }

    /// <summary>
    /// Collects the youngest generation before a sample is timed — so a sample starts with the allowance that sets off a collection spent on
    /// nothing, and pays for the collections its own work makes and none that work before it left due. Only the youngest: the older ones seldom
    /// fill in one sample, and collecting them, with the bench's process holding hundreds of megabytes, costs far more than the work measured.
    /// </summary>
    private static void FromACollectedHeap() => GC.Collect(0, GCCollectionMode.Forced, blocking: true);

    /// <summary>How much more the heap holds, collected, while what <paramref name="make"/> made is still held — in KB.</summary>
    private static double Retained<T>(Func<T> make)
    {
        make();
        var before = GC.GetTotalMemory(forceFullCollection: true);

        var held = make();
        var after = GC.GetTotalMemory(forceFullCollection: true);

        GC.KeepAlive(held);
        return Math.Max(0, after - before) / 1024.0;
    }

    private static double Median<T>(Func<T> run) => Cost(() => { run(); }).Ms;

    /// <summary>
    /// Where the memory of the largest document goes: what each layer of it holds once laid and painted — the syntax tree, its
    /// reading, the laid tree, the pictures kept of its blocks, and all of it as an open document holds it — and what opening
    /// it and typing in it allocate, by type, sampled by the runtime about every hundred KB.
    /// </summary>
    private static Dictionary<string, object> Memory(string text, LayoutStyle style, ContentInputs inputs)
    {
        void Paint(Laid laid)
        {
            using var target = new RenderTargetBitmap(new PixelSize(1, 1));
            using var dc = target.CreateDrawingContext();
            AvaloniaPainter.Paint(dc, laid.Root, style.Text.Brush());
        }

        // Every cache warmed first, so what is held is what the document holds.
        Paint(new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, ContentLanguages.MarkdownLanguage, inputs).Lay(ContentDocument.Of(text), style, Room, false));

        static long Heap() => GC.GetTotalMemory(forceFullCollection: true);

        var nothing = Heap();
        var tree = Laying.Read(ContentLanguages.MarkdownLanguage, text).Root.Node;
        var read = Heap();
        var reading = ContentReading.Of(tree, 0, ContentDocument.Of(text));
        var positioned = Heap();
        var laid = Laying.Lay(ContentLanguages.MarkdownLanguage, text, Room, style, writing: true, inputs: inputs);
        var built = Heap();
        Paint(laid);
        var painted = Heap();

        GC.KeepAlive(tree);
        GC.KeepAlive(reading);
        GC.KeepAlive(laid);

        var held = new Dictionary<string, object>
        {
            ["syntaxKb"] = Math.Round((read - nothing) / 1024.0, 1),
            ["readingKb"] = Math.Round((positioned - read) / 1024.0, 1),
            ["laidKb"] = Math.Round((built - positioned) / 1024.0, 1),
            ["picturesKb"] = Math.Round((painted - built) / 1024.0, 1),
        };

        using var allocations = new Allocations();
        Thread.Sleep(500);

        var middle = Middle(text);
        var typing = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, ContentLanguages.MarkdownLanguage, inputs);
        typing.Lay(ContentDocument.Of(text), style, Room, false);
        var typed = 0;

        return new Dictionary<string, object>
        {
            ["held"] = held,
            ["openByType"] = allocations.Sampled(() => new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, ContentLanguages.MarkdownLanguage, inputs).Lay(ContentDocument.Of(text), style, Room, false), 5),
            ["editByType"] = allocations.Sampled(() => typing.Lay(ContentDocument.Of(text.Insert(middle, new string('x', ++typed))), style, Room, false), 10),
        };
    }

    /// <summary>
    /// What is allocated, by type — the runtime's own sampling, which names the type of whatever was being allocated each time
    /// about a hundred KB more had been, heard in this process.
    /// </summary>
    private sealed class Allocations : EventListener
    {
        private readonly Dictionary<string, long> _byType = [];
        private volatile bool _hearing;

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, EventLevel.Verbose, (EventKeywords)0x1);
        }

        protected override void OnEventWritten(EventWrittenEventArgs heard)
        {
            if (!_hearing || heard.EventName?.StartsWith("GCAllocationTick", StringComparison.Ordinal) != true || heard.Payload is null) return;

            var names = heard.PayloadNames!;
            var type = names.IndexOf("TypeName") is var t and >= 0 ? heard.Payload[t] as string ?? "?" : "?";
            var amount = names.IndexOf("AllocationAmount64") is var a and >= 0 ? Convert.ToInt64(heard.Payload[a]) : 100_000;

            lock (_byType) _byType[type] = _byType.GetValueOrDefault(type) + amount;
        }

        /// <summary>What <paramref name="run"/> allocates each time, by type, the most first — as KB and as a share.</summary>
        public List<Dictionary<string, object>> Sampled(Action run, int times)
        {
            lock (_byType) _byType.Clear();

            _hearing = true;
            for (var at = 0; at < times; at++) run();

            // The runtime hands its events over on a thread of its own, a little after they happen.
            Thread.Sleep(1500);
            _hearing = false;

            List<KeyValuePair<string, long>> heard;
            lock (_byType) heard = [.. _byType.OrderByDescending(type => type.Value)];

            var total = Math.Max(1, heard.Sum(type => type.Value));

            return [.. heard.Take(25).Select(type => new Dictionary<string, object>
            {
                ["name"] = type.Key,
                ["kb"] = Math.Round(type.Value / (double)times / 1024.0, 1),
                ["share"] = Math.Round(type.Value * 100.0 / total, 1),
            })];
        }
    }

    /// <summary>
    /// How fast this machine is going right now, as a number every run carries.
    ///
    /// <para>
    /// A time is only worth comparing with one taken on the same machine in the same state, and no label can promise the
    /// state: something updating in the background puts every figure in a run up by more than a tenth, and nothing in
    /// the run itself says so. This is a fixed amount of arithmetic that allocates nothing, so two runs whose pace
    /// agrees are worth comparing and one whose pace is high was measured on a machine that was busy.
    /// </para>
    /// </summary>
    private static double Pace()
    {
        var times = new double[3];

        for (var at = 0; at < times.Length; at++)
        {
            var clock = Stopwatch.StartNew();

            var sum = 0L;
            for (var spin = 0; spin < 30_000_000; spin++) sum += spin & 15;

            times[at] = sum == 0 ? 0 : clock.Elapsed.TotalMilliseconds;
        }

        Array.Sort(times);
        return Round(times[1]);
    }

    /// <summary>
    /// The document the type profile is taken from: the one holding a bit of every language.
    ///
    /// <para>
    /// Which matters more than it sounds. A profile is a list of what was allocated by type, and taken from a document
    /// of prose alone it names the types prose allocates and no others — so it says nothing about what laying a formula
    /// or a cloud costs, which is most of what a corpus of documents costs. Reading one of those as though it spoke for
    /// everything is how an afternoon gets spent in the wrong file.
    /// </para>
    /// </summary>
    private static string Profiled(IReadOnlyList<string> docs) =>
        docs.FirstOrDefault(path => Path.GetFileName(path) == "mixed-content.md") ?? docs[^1];
}
