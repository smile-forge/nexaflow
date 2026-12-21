using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

using Avalonia.Media;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using System.Text.RegularExpressions;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// What writing in a document costs as a reader pays for it — the baseline an engine that owns its document is measured against.
///
/// <para>
/// Every step goes in as the window's keys and commands go in, to a surface in a window, and is timed until the window has nothing left
/// to do: the edit made, what is kept so it can be taken back, the host told, laying out and painting. Carrying a word, which the
/// engine alone answers, is timed on an engine of the bench's own holding the same document. An edit laid as a changed string, as <see cref="WhereLayingADocumentSpendsItsTime"/> times one, pays only the last two.
/// </para>
/// <para>
/// Over generated documents — prose, code, rich text, OpenDocument text and Word at every size, and prose holding a large code fence — it times a keystroke at
/// each of a few places, taking back the last step, taking back fifty steps one at a time, pasting a megabyte and carrying a
/// word down the screen, and says how much fifty steps of history hold.
/// </para>
/// <para>
/// <strong>Bounded, because today's costs are what it measures.</strong> A size whose opening, scaled from the size before it,
/// would take longer than <see cref="OpenBudget"/> is skipped; a step whose repeats have taken longer than <see cref="StepBudget"/>
/// is not repeated; fifty steps that would hold more than <see cref="HistoryBudget"/> are not written. Each goes into the run with
/// why, rather than being left out. The run is written again after every document, and every step is said in a log beside it as
/// it starts, so a run stopped part-way keeps what it finished and a long one says where it is.
/// </para>
/// </summary>
public partial class MarkdownLayoutBench
{
    /// <summary>The sizes prose and code are generated at, in characters.</summary>
    private static readonly int[] WritingSizes = [30 * 1024, 50 * 1024, 1024 * 1024, 50 * 1024 * 1024];

    /// <summary>The sizes of the code fence the nested documents hold, in characters.</summary>
    private static readonly int[] FenceSizes = [1024 * 1024, 5 * 1024 * 1024];

    /// <summary>How many keystrokes are timed at each place.</summary>
    private const int KeysPerPlace = 10;

    /// <summary>How many steps are written, one at a time, and then taken back one at a time.</summary>
    private const int UndoSteps = 50;

    /// <summary>How many pastes are timed, each taken back before the next.</summary>
    private const int Pastes = 3;

    /// <summary>What a paste brings in, in characters.</summary>
    private const int PasteSize = 1024 * 1024;

    /// <summary>How many lines the page is sent to, spread down the document, each somewhere nothing is laid yet.</summary>
    private const int LineJumps = 4;

    /// <summary>How many steps the scrollbar is dragged past a fence in, each landing somewhere nothing is laid yet.</summary>
    private const int ScrollSteps = 200;

    /// <summary>How long opening a size, or laying a document down to a place in it, may take before it is skipped.</summary>
    private static readonly TimeSpan OpenBudget = TimeSpan.FromSeconds(60);

    /// <summary>How long the rest of a long document is waited for, read in the background, before writing in it starts anyway.</summary>
    private static readonly TimeSpan ReadBudget = TimeSpan.FromMinutes(5);

    /// <summary>The most fifty steps of history may hold, kept as whole documents, before taking fifty steps back is skipped.</summary>
    private const long HistoryBudget = 2L * 1024 * 1024 * 1024;

    /// <summary>How long a step's repeats may take, all told, before it is repeated no more.</summary>
    private static readonly TimeSpan StepBudget = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long the window's thread may go without coming back to its dispatcher before the run is stopped: one call that has run this long — a
    /// paste, an undo, a layout — is a call that ran away, and the budgets above are only asked between calls.
    /// </summary>
    private static readonly TimeSpan RunawayAfter = TimeSpan.FromMinutes(2);

    /// <summary>Names part of a document's name, to measure only the documents whose names hold it.</summary>
    private const string WritingOnly = "NEXAFLOW_WRITING_BENCH_ONLY";

    [TestMethod]
    public void WhatWritingInADocumentCosts() => VisualsSession.OnUi(() =>
    {
        var folder = Environment.GetEnvironmentVariable(Folder);
        if (string.IsNullOrWhiteSpace(folder)) { Assert.Inconclusive($"set {Folder} to a folder to write the run to"); return; }

        Directory.CreateDirectory(folder!);
        var file = Path.Combine(folder!, $"markdown-writing-bench-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        var log = Path.ChangeExtension(file, ".log");

        var documents = new List<Dictionary<string, object>>();
        var skipped = new List<Dictionary<string, object>>();
        var pace = Pace();

        // Part of a name, to measure only the documents whose names hold it — for following one cost up without the rest of the run.
        var only = Environment.GetEnvironmentVariable(WritingOnly);
        bool Asked(string name) => string.IsNullOrEmpty(only) || name.Contains(only, StringComparison.OrdinalIgnoreCase);

        var step = "starting";
        (string Step, double Seconds)? stopped = null;

        // A call that never comes back stops the run, written as far as it got with the step it stopped in, rather than holding it up for good.
        using var watch = new RunawayWatch(Avalonia.Threading.Dispatcher.UIThread, RunawayAfter, silent =>
        {
            stopped = (step, Math.Round(silent.TotalSeconds));
            Said($"stopped: {step} did not come back in {silent.TotalSeconds:0} s");
            Written();
            Environment.Exit(3);
        });

        Sized("markdown", ContentLanguages.MarkdownLanguage, GeneratedProse, Asked, Said, Kept, Skipped);
        Sized("code", "csharp", GeneratedCode, Asked, Said, Kept, Skipped);
        Sized("rtf", RtfParser.Language, GeneratedRtf, Asked, Said, Kept, Skipped, (text, at) => WordNear(text, at, RichTextWordRuns, @"\pard"));
        Sized("odt", OdtParser.Language, GeneratedOdt, Asked, Said, Kept, Skipped, (text, at) => WordNear(text, at, OpenTextWordRuns, "<office:text>"));
        Sized("docx", DocxParser.Language, GeneratedDocx, Asked, Said, Kept, Skipped, (text, at) => WordNear(text, at, WordRuns, "<w:body>"));

        foreach (var fence in FenceSizes)
        {
            if (!Asked($"prose-with-{fence / (1024 * 1024)}-mb-fence")) continue;

            var (text, start, end) = FencedCode(fence);

            Kept(WritingIn($"prose-with-{fence / (1024 * 1024)}-mb-fence", "nested", text, ContentLanguages.MarkdownLanguage,
                           [("in the fence", WordStartNear(text, (start + end) / 2)), ("after the fence", WordStartNear(text, (end + text.Length) / 2))],
                           null, Said, out _, out _, past: (start, end)));
        }

        Said("done");
        Console.WriteLine(file);

        void Said(string what)
        {
            step = what;
            File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss}  {what}{Environment.NewLine}");
        }

        void Kept(Dictionary<string, object> row)
        {
            documents.Add(row);
            Written();
        }

        void Skipped(string name, string why)
        {
            skipped.Add(new() { ["name"] = name, ["why"] = why });
            Said($"{name}: skipped - {why}");
            Written();
        }

        void Written() => File.WriteAllText(file, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["label"] = Environment.GetEnvironmentVariable("NEXAFLOW_BENCH_LABEL") ?? "",
            ["commit"] = Environment.GetEnvironmentVariable("NEXAFLOW_BENCH_COMMIT") ?? "",
    #if DEBUG
            ["configuration"] = "Debug",
    #else
            ["configuration"] = "Release",
    #endif
            ["machine"] = Environment.MachineName,
            ["pace"] = pace,
            ["when"] = DateTimeOffset.Now.ToString("o"),
            ["keysPerPlace"] = KeysPerPlace,
            ["undoSteps"] = UndoSteps,
    ["pasteKb"] = PasteSize / 1024,
            ["only"] = only ?? "",
            ["documents"] = documents,
            ["skipped"] = skipped,
            ["stopped"] = stopped is { } ranAway ? new Dictionary<string, object> { ["step"] = ranAway.Step, ["seconds"] = ranAway.Seconds } : null!,
            }, new JsonSerializerOptions { WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }));
    });

    /// <summary>
    /// <paramref name="kind"/> made at every size by <paramref name="make"/> and written in at its top, middle and end — each place where
    /// <paramref name="placed"/> finds a word near it, or the start of the word there where nothing says.
    /// </summary>
    private static void Sized(string kind, string writtenIn, Func<int, string> make, Func<string, bool> asked, Action<string> said,
                              Action<Dictionary<string, object>> kept, Action<string, string> skipped, Func<string, int, int>? placed = null)
    {
        (int Size, TimeSpan Opened)? last = null;
        (int Offset, double Ms)? reached = null;
        var place = placed ?? WordStartNear;

        foreach (var size in WritingSizes)
        {
            var name = $"generated-{kind}-{size / 1024}-kb";
            if (!asked(name)) continue;

            if (last is { } before && before.Opened * ((double)size / before.Size) is var expected && expected > OpenBudget)
            {
                skipped(name, $"opening it would take about {expected.TotalSeconds:0} s, scaled from {before.Opened.TotalSeconds:0.0} s for "
                              + $"{before.Size / 1024} KB, past the {OpenBudget.TotalSeconds:0} s budget");
                continue;
            }

            var text = make(size);
            kept(WritingIn(name, kind, text, writtenIn,
                           [("top", place(text, text.Length / 50)), ("middle", place(text, text.Length / 2)),
                            ("end", place(text, text.Length - (text.Length / 50)))],
                           reached, said, out var opened, out var farthest));

            last = (size, opened);
            reached = farthest ?? reached;
        }
    }

    /// <summary>
    /// One document, opened on a surface in a window and written in: each step timed until the window has nothing left to do, with
    /// what it allocated. <paramref name="places"/> are where keystrokes are timed, in the order they come in the document.
    /// </summary>
    private static Dictionary<string, object> WritingIn(string name, string kind, string text, string writtenIn,
                                                        IReadOnlyList<(string Name, int At)> places, (int Offset, double Ms)? reached,
                                                                                                                                                                Action<string> said, out TimeSpan opened, out (int Offset, double Ms)? farthest,
                                                                                                            (int Start, int End)? past = null)
    {
        var surface = new NexaTextSurface
        {
            IsReadOnly = false,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Palette = AvaloniaStyles.Dark,
            WrittenIn = writtenIn,
        };

        var window = Hosted(surface);
        window.Show();

        try
        {
            Settle();
            said($"{name}: opening {text.Length / 1024} KB");

            var clock = Stopwatch.StartNew();
            surface.Document.Load(text);
            Settle();
            opened = clock.Elapsed;

            said($"{name}: opened in {opened.TotalSeconds:0.0} s; reading the rest");

            object readAll = PageSettled(surface) is { } grew
                ? Round((opened + grew).TotalMilliseconds)
                : $"still growing after {ReadBudget.TotalMinutes:0} min";

            Settle();

            var row = new Dictionary<string, object>
            {
                ["name"] = name,
                ["kind"] = kind,
                ["kb"] = Math.Round(text.Length / 1024.0, 1),
                ["opened"] = Round(opened.TotalMilliseconds),
                ["readAll"] = readAll,
            };

// A letter at a time at each place, the caret put there first — the content laid out down to it first, as a search finding
// something further down lays it, since a caret is not put past what is laid. Getting there is timed on its own (reachMs),
// and a place is skipped where getting there, scaled from the farthest place reached so far — in the size before, or
// earlier in this one, which is all there is when only this size is measured — would take longer than the budget: scaled
// in proportion to the distance, since getting there lays the unit there and reads to it where nothing has yet. What was
// typed at one place moves every place after it along.
var keystrokes = new Dictionary<string, object>();
var typed = 0;
farthest = null;

foreach (var (place, at) in places)
{
    var wanted = at + typed;

    if (reached is { Offset: > 0 } before && before.Ms * ((double)wanted / before.Offset) is var expected
        && expected > OpenBudget.TotalMilliseconds)
    {
        keystrokes[place] = $"skipped: getting to offset {wanted} would take about {expected / 1000:0} s, scaled in proportion to "
                            + $"the distance from {before.Ms / 1000:0.0} s to reach {before.Offset}, past the {OpenBudget.TotalSeconds:0} s budget";
        said($"{name}: keystrokes - {place}: skipped");
        continue;
    }

    said($"{name}: keystrokes - {place}");

    var getting = Stopwatch.StartNew();
    surface.ShowFrom(wanted);
    Settle();
    surface.Editor.MoveCaretTo(wanted);
    Settle();
    var reach = getting.Elapsed.TotalMilliseconds;

    if (wanted > (farthest?.Offset ?? 0)) farthest = (wanted, reach);
    if (wanted > (reached?.Offset ?? 0)) reached = (wanted, reach);

    // Where the caret was put and where it went, and what typing there laid: a caret that went somewhere else times a
    // keystroke somewhere else.
    var landed = surface.Editor.Caret;
    var timed = Taken(KeysPerPlace, null, () => MarkdownEditorHarness.RaiseTextInput(surface, "x"), Source);

    timed["reachMs"] = Round(reach);
    timed["wanted"] = wanted;
    timed["caret"] = landed;
    
    keystrokes[place] = timed;
    typed += KeysPerPlace;
}

            row["keystroke"] = keystrokes;

            // The page sent to a line a few times, spread down the document — where the line starts asked of the document, and what
            // stands there laid and brought onto the page.
            said($"{name}: going to lines");
            var document = surface.Document.Current;
            var lines = Enumerable.Range(0, LineJumps).Select(jump => document.LineOf(document.Length * (2 * jump + 1) / (2 * LineJumps)) + 1).ToList();
            var jumped = 0;

            row["line"] = Taken(LineJumps, null, () => surface.GoTo(lines[jumped++]));
            row["lines"] = lines;

            // Dragged past what the fence stands for, the scrollbar's thumb a step at a time from where it starts to where it ends.
            if (past is var (from, to))
            {
                said($"{name}: scrolling past");
                var scroller = surface;

                Assert.IsTrue(surface.ShowFrom(to), "There is nowhere on the page past it.");
                Settle();
                var bottom = scroller.VerticalOffset;

                Assert.IsTrue(surface.ShowFrom(from), "There is nowhere on the page for it to start.");
                Settle();
                var top = scroller.VerticalOffset;
                var stepped = 0;

                row["scrollPast"] = Taken(ScrollSteps, null, () => scroller.ScrollToVerticalOffset(top + ((bottom - top) * ++stepped / ScrollSteps)));
                row["scrollPx"] = Round(bottom - top);
            }

    // The last step taken back: a letter typed as a step of its own, untimed, then Ctrl+Z.
            said($"{name}: taking back the last step");
            row["undoLatest"] = Taken(5, () => { surface.Document.History.Break(); MarkdownEditorHarness.RaiseTextInput(surface, "x"); }, Undo, Source);

            // Fifty steps, each a letter of its own, then taken back one at a time — and what keeping them held.
            var historyBytes = (long)surface.Document.Current.ToString().Length * sizeof(char) * UndoSteps;

            if (historyBytes > HistoryBudget)
            {
                row["undoSteps"] = $"skipped: {UndoSteps} steps of a {text.Length / 1024} KB document hold {historyBytes / (1024.0 * 1024 * 1024):0.0} GB "
                                   + $"as whole documents, past the {HistoryBudget / (1024 * 1024 * 1024)} GB budget";
            }
            else
            {
    said($"{name}: writing {UndoSteps} steps and taking them back");
                var before = GC.GetTotalMemory(forceFullCollection: true);

                for (var step = 0; step < UndoSteps; step++)
                {
                    surface.Document.History.Break();
                    MarkdownEditorHarness.RaiseTextInput(surface, "x");
                    Settle();
                }

                row["historyKb"] = Math.Round(Math.Max(0, GC.GetTotalMemory(forceFullCollection: true) - before) / 1024.0, 1);
                row["undoSteps"] = Taken(UndoSteps, null, Undo, Source);
            }

            // A megabyte pasted where the caret is, from the clipboard as the page hands it over, and taken back after each.
            var pasted = GeneratedProse(PasteSize);
    void Supplied(object? sender, ContentPastingEventArgs args)
            {
                args.Pasted = Task.FromResult<ContentPaste?>(new ContentPaste(pasted, pasted));
                args.Handled = true;
            }

    said($"{name}: pasting {PasteSize / 1024} KB");
            surface.Pasting += Supplied;
            row["paste"] = Taken(Pastes, () => surface.Document.History.Break(), () => surface.Pressed(Key.V, KeyModifiers.Control), Source, Undo);
            surface.Pasting -= Supplied;

            said($"{name}: carrying a word");
            row["drag"] = Carried(OnItsOwn(text, writtenIn));
            said($"{name}: done");

            return row;

    void Undo() => surface.Undo();

            // The version written to: every change makes another, so a step changed the document where the version is another one —
            // asked without building the characters, which for a long document would be what the steps were timed paying for.
            object Source() => surface.Document.Current;
        }
        finally
        {
            window.Close();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    /// <summary>
    /// A word on the first screen carried down it and let go: each move timed, since each lays the content out as it would read with
    /// the word let go there — then taken back. On the first screen because that is laid from opening, so what is timed is carrying,
    /// not laying the document down to wherever the word is; a jump down a long document is the reading bench's to time. Says whether
    /// the press picked the word up, since a press that does not drags out a selection instead, and what that costs is not this.
    /// Carried on <paramref name="shown"/>, an engine of the bench's own, since what a carry lays and shows is the engine's to answer.
    /// </summary>
    private static object Carried(ShownEngine shown)
    {
        var engine = shown.Engine;

        var source = shown.Engine.WrittenSource.ToString();
        var middle = shown.Laid.Root.OffsetAt(new LayoutPoint(120, Screen.Height / 3));

        var start = middle;
        while (start > 0 && !char.IsWhiteSpace(source[start - 1])) start--;

        var end = middle;
        while (end < source.Length && !char.IsWhiteSpace(source[end])) end++;

        if (end <= start) return "nothing to carry on the first screen";

        shown.Select(start, end - start);
        Settle();

        if (shown.Laid.Root.RangeRects(start, end - start) is not [var word, ..]) return "the word on the first screen was not laid";

        var from = new LayoutPoint(word.X + (word.Size.Width / 2), word.Y + (word.Size.Height / 2));
        engine.Input(new ContentPress(from));
        Settle();

        var moved = 0;
        var carrying = Taken(Moves, null, () =>
        {
            moved++;
            engine.Input(new ContentDrag(new LayoutPoint(from.X + (moved * 13 % 300), from.Y + (moved * 18))));
        }, () => shown.Engine.WrittenSource.ToString());

        engine.Input(new ContentRelease());
        Settle();

        var picked = !ReferenceEquals(shown.Engine.WrittenSource.ToString(), source);
        if (picked) shown.Undo();

        Settle();

        carrying["picked"] = picked;
        return carrying;
    }

    /// <summary>
    /// <paramref name="step"/> taken up to <paramref name="count"/> times, each timed until the window has nothing left to do, with
    /// <paramref name="prepare"/> before it and <paramref name="after"/> after it untimed — the median, the step nine in ten come
    /// under, the worst, and the median allocated. Repeated no more once the steps timed have taken <see cref="StepBudget"/>, and
    /// then says how many were. Where <paramref name="source"/> says what is written, it also says how many steps changed it, so a
    /// step that did nothing is never read as a step that was quick.
    /// </summary>
    private static Dictionary<string, object> Taken(int count, Action? prepare, Action step, Func<object>? source = null, Action? after = null)
    {
        var times = new List<double>(count);
        var allocated = new List<double>(count);
        var changed = 0;

        for (var at = 0; at < count && times.Sum() < StepBudget.TotalMilliseconds; at++)
        {
            prepare?.Invoke();
            Settle();

            var was = source?.Invoke();
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();

            step();
            Settle();

            times.Add(clock.Elapsed.TotalMilliseconds);
            allocated.Add((GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024.0);
            if (source is not null && !ReferenceEquals(was, source())) changed++;

            after?.Invoke();
            Settle();
        }

        var summary = Summary(times);
        summary["kb"] = Math.Round(allocated.Order().ElementAt(allocated.Count / 2), 1);
        if (source is not null) summary["changed"] = changed;
        if (times.Count < count) summary["taken"] = $"{times.Count} of {count}, past the {StepBudget.TotalSeconds:0} s budget";

        return summary;
    }

    /// <summary>Where the word nearest <paramref name="at"/> starts, so a letter typed there lands at the front of a word.</summary>
    private static int WordStartNear(string text, int at)
    {
        at = Math.Clamp(at, 0, text.Length);
        while (at > 0 && !char.IsWhiteSpace(text[at - 1])) at--;

        return at;
    }

    /// <summary>A word of a rich text document's paragraphs, as <see cref="RichText"/> writes them: letters after a space or a group's close, before a space.</summary>
    private static readonly Regex RichTextWordRuns = new(@"(?<=[ }])([a-z]{3,})(?= )", RegexOptions.Compiled);

    /// <summary>A word of an OpenDocument text's paragraphs, as <see cref="OpenText"/> writes them: letters after a space or a tag, before a space or a tag.</summary>
    private static readonly Regex OpenTextWordRuns = new("(?<=[ >])([a-z]{3,})(?=[ <])", RegexOptions.Compiled);

    /// <summary>
    /// Where to type in a word drawn on the page, near <paramref name="at"/>: one letter into the first of <paramref name="words"/> from there on —
    /// never before <paramref name="body"/>, where the document's text begins, so nothing in its styles or tables of fonts is taken for a word —
    /// or the last of them before it, as a click puts the caret.
    /// </summary>
    private static int WordNear(string text, int at, Regex words, string body)
    {
        var from = Math.Max(Math.Clamp(at, 0, text.Length), Math.Max(text.IndexOf(body, StringComparison.Ordinal), 0));
        var found = words.Match(text, from);
        if (!found.Success) found = words.Match(text, Math.Max(text.IndexOf(body, StringComparison.Ordinal), 0));

        return found.Success ? found.Groups[1].Index + 1 : WordStartNear(text, at);
    }

    /// <summary>A rich text document of about <paramref name="size"/> characters, its paragraphs written as <see cref="RichText"/> writes them.</summary>
    internal static string GeneratedRtf(int size) => RichText(ParagraphsFor(size, RichText));

    /// <summary>An OpenDocument text of about <paramref name="size"/> characters, its paragraphs written as <see cref="OpenText"/> writes them.</summary>
    internal static string GeneratedOdt(int size) => OpenText(ParagraphsFor(size, OpenText));

    /// <summary>The namespace a Word document's main part writes its words in.</summary>
    private const string WordNamespaces = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";

    /// <summary>
    /// A Word document of about <paramref name="size"/> characters, as the Writing page holds one once its package is unpacked: the parts Word
    /// writes — what each part is, the main document and its styles — the main part a heading in the style for one every ninth paragraph, kept
    /// with the paragraph after it, and paragraphs of words in runs, some of them bold, italic or coloured, on letter-sized pages.
    /// </summary>
    internal static string GeneratedDocx(int size)
    {
        return Written(ParagraphsFor(size, Written));

        static string Written(int paragraphs)
        {
            string[] words = ["lorem", "ipsum", "dolor", "sit", "amet", "consectetur", "adipiscing", "elit", "sed", "do", "eiusmod",
                              "tempor", "incididunt", "labore", "magna", "aliqua"];

            var text = new StringBuilder(DocxPackageText.Header("/[Content_Types].xml", DocxPartBytes.Utf8, first: true))
                .Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">")
                .Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>")
                .Append("<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>")
                .Append("<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>")
                .Append("</Types>")
                .Append(DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false))
                .Append("<w:document ").Append(WordNamespaces).Append("><w:body>");
            var next = 0;

            for (var at = 1; at <= paragraphs; at++)
            {
                if (at % 9 == 1)
                    text.Append("<w:p><w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr><w:r><w:t>Heading ").Append(at).Append("</w:t></w:r></w:p>");

                text.Append("<w:p>");
                for (var run = 0; run < 12; run++)
                {
                    var look = run % 11 == 3 ? "<w:rPr><w:i/></w:rPr>" : run % 7 == 5 ? "<w:rPr><w:b/></w:rPr>" : run % 5 == 2 ? "<w:rPr><w:color w:val=\"000080\"/></w:rPr>" : "";
                    text.Append("<w:r>").Append(look).Append("<w:t xml:space=\"preserve\">");
                    for (var word = 0; word < 5; word++) text.Append(words[next++ % words.Length]).Append(' ');
                    text.Append("</w:t></w:r>");
                }

                text.Append("</w:p>");
            }

            return text.Append("<w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\"/></w:sectPr>")
                .Append("</w:body></w:document>")
                .Append(DocxPackageText.Header("/word/styles.xml", DocxPartBytes.Utf8, first: false))
                .Append("<w:styles ").Append(WordNamespaces).Append('>')
                .Append("<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\"/><w:sz w:val=\"22\"/></w:rPr></w:rPrDefault>")
                .Append("<w:pPrDefault><w:pPr><w:spacing w:after=\"160\" w:line=\"259\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>")
                .Append("<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>")
                .Append("<w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"heading 1\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/>")
                .Append("<w:pPr><w:keepNext/><w:spacing w:before=\"240\"/><w:outlineLvl w:val=\"0\"/></w:pPr><w:rPr><w:b/><w:sz w:val=\"32\"/></w:rPr></w:style>")
                .Append("</w:styles>").ToString();
        }
    }

    /// <summary>How many paragraphs <paramref name="written"/> writes to come to about <paramref name="size"/> characters.</summary>
    private static int ParagraphsFor(int size, Func<int, string> written)
    {
        var (none, one) = (written(0).Length, written(1).Length);
        return Math.Max(1, ((size - none) / Math.Max(one - none, 1)) + 1);
    }

    /// <summary>The words generated prose is written in.</summary>
    private static readonly string[] Vocabulary =
    [
        "the", "engine", "reads", "every", "block", "once", "and", "lays", "what", "changed", "while", "a", "reader", "scrolls",
        "through", "notes", "written", "over", "several", "terms", "with", "lists", "tables", "and", "examples",
    ];

    /// <summary>
    /// Prose about <paramref name="size"/> characters long, written as long notes are: numbered sections of paragraphs with a word
    /// stressed or set as code here and there, a list every fifth section and a short code fence every seventh. The same every run.
    /// </summary>
    internal static string GeneratedProse(int size)
    {
        var text = new StringBuilder(size + 4096).Append("# Generated notes\n\n");
        var next = 0;

        for (var section = 1; text.Length < size; section++)
        {
            text.Append("## Section ").Append(section).Append("\n\n");

            for (var paragraph = 0; paragraph < 3; paragraph++)
            {
                for (var word = 0; word < 80; word++)
                {
                    var said = Vocabulary[next++ % Vocabulary.Length];

                    text.Append(word % 19 == 4 ? $"*{said}*" : word % 23 == 9 ? $"`{said}`" : said).Append(word == 79 ? ".\n\n" : " ");
                }
            }

            if (section % 5 == 0)
            {
                for (var item = 1; item <= 4; item++) text.Append("- item ").Append(item).Append(" of section ").Append(section).Append('\n');
                text.Append('\n');
            }

            if (section % 7 == 0) text.Append("```csharp\nvar total = 0;\nfor (var at = 0; at < ").Append(section).Append("; at++) total += at;\n```\n\n");
        }

        return text.ToString();
    }

    /// <summary>C# about <paramref name="size"/> characters long: classes of eight small methods each. The same every run.</summary>
    internal static string GeneratedCode(int size)
    {
        var text = new StringBuilder(size + 4096).Append("namespace Generated;\n\n");

        for (var type = 1; text.Length < size; type++)
        {
            text.Append("public sealed class Type").Append(type).Append("\n{\n    private int _value").Append(type).Append(";\n\n");

            for (var method = 1; method <= 8; method++)
            {
                text.Append("    public int Method").Append(method).Append("(int input)\n    {\n")
                    .Append("        var total = input * ").Append(method).Append(";\n")
                    .Append("        for (var at = 0; at < ").Append((type % 7) + 3).Append("; at++) total += at;\n")
                    .Append("        return total + _value").Append(type).Append(";\n    }\n\n");
            }

            text.Append("}\n\n");
        }

        return text.ToString();
    }

    /// <summary>
    /// A short document of prose with a C# fence about <paramref name="fence"/> characters long halfway down it, and where the
    /// fence's code starts and ends — the prose has short fences of its own, so the long one is said rather than searched for.
    /// </summary>
    internal static (string Text, int Start, int End) FencedCode(int fence)
    {
        var prose = GeneratedProse(128 * 1024);
        var half = prose.IndexOf("\n## ", prose.Length / 2, StringComparison.Ordinal) + 1;
        var code = GeneratedCode(fence);
        var start = half + "```csharp\n".Length;

        return (string.Concat(prose.AsSpan(0, half), "```csharp\n".AsSpan(), (code + "```\n\n").AsSpan(), prose.AsSpan(half)), start, start + code.Length);
    }

    /// <summary>
    /// Watches a dispatcher's thread from one of its own: posts it nothing to do every second, and when what it posted has gone undone for
    /// longer than it was told to wait, says how long the thread has been away — once — and watches no more.
    /// </summary>
    private sealed class RunawayWatch : IDisposable
    {
        private long _answered = Stopwatch.GetTimestamp();
        private volatile bool _done;

        public RunawayWatch(Avalonia.Threading.Dispatcher dispatcher, TimeSpan after, Action<TimeSpan> ranAway)
        {
            new Thread(() =>
            {
                while (!_done)
                {
                    dispatcher.Post(() => Interlocked.Exchange(ref _answered, Stopwatch.GetTimestamp()), Avalonia.Threading.DispatcherPriority.Send);
                    Thread.Sleep(TimeSpan.FromSeconds(1));

                    if (Stopwatch.GetElapsedTime(Interlocked.Read(ref _answered)) is var silent && silent > after && !_done)
                    {
                        ranAway(silent);
                        return;
                    }
                }
            }) { IsBackground = true, Name = "bench runaway watch" }.Start();
        }

        public void Dispose() => _done = true;
    }
}
