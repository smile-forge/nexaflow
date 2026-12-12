using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

using Nexaflow.IO.Common;
using Nexaflow.IO.Documents.Docx;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Features.Writing.Docx;

/// <summary>
/// Every Word document of a corpus saved again as the Writing page saves it — opened into its folder and packed back — and held against the
/// package it was opened from, two ways: <em>unchanged</em>, every entry written back as it was, its parts the same text; and <em>edited</em>,
/// worked over by a reader's hand as the page takes it — words typed, Enter and Tab pressed, letters taken back and forward, stretches picked out
/// with the keys and typed over, set bold or slanted or taken away, the formatting bar's controls used, steps undone and done again — a run of
/// such edits drawn at random but the same run for the same document every time, then saved. An edited save holds every entry it held, each
/// part nobody wrote in the same text and every other entry the same bytes; every part reads as XML and has the content type it had; every
/// relationship a part written in names is still there; its parts read back as what the page held; and no part reads worse than it did.
/// <para>
/// What it finds goes beside the corpus in <c>docx-roundtrip\</c>: <c>documents.csv</c>, every document's trips and the edits made to it, and
/// <c>summary.txt</c>, what was found and where; each edited save is kept in <c>saved\</c>. Anything lost or broken that was not written in fails
/// the sweep; what the original itself broke is only noted.
/// </para>
/// <para>
/// Opt-in, local and long: <c>NEXAFLOW_DOCX_CORPUS</c> names the corpus, its documents in <c>documents\docx\</c>; <c>NEXAFLOW_DOCX_CORPUS_ONLY</c>
/// and <c>NEXAFLOW_DOCX_CORPUS_LIMIT</c> narrow it as the fidelity sweep's do. With <c>NEXAFLOW_DOCX_ROUNDTRIP_WORD</c> set — to <c>all</c>, or to how
/// many to ask — Word itself opens that many edited saves, drawn at random, and must open every one whose original it opens.
/// </para>
/// </summary>
[TestClass]
[NoCoverage("opt-in save round-trip sweep over an external corpus of Word documents")]
public class DocxCorpusRoundTripTests
{
    private const string Header = "id,status,unchanged,edited,word,edits,findings";

    /// <summary>A run of text a reader types — short words, as typing between other words is.</summary>
    private static readonly string[] Typed = ["Zq", "lorem", "the", "42", "café", "naïve", "Ünïcødé", "a b", "x-y", "&<>\"'"];

    /// <summary>A run's words in the package as the page holds it: a <c>w:t</c> and what it says.</summary>
    private static readonly Regex Runs = new("<(\\w+):t(?:\\s[^>]*)?>([^<]+)</\\1:t>", RegexOptions.Compiled);

    [TestMethod]
    public void EveryDocument_IsSavedAgain_AfterARunOfEdits_LosingNothingNotWrittenIn()
    {
        if (Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_CORPUS") is not { Length: > 0 } corpus)
        {
            Assert.Inconclusive("Set NEXAFLOW_DOCX_CORPUS to a corpus holding documents\\docx to run this sweep.");
            return;
        }

        var work = Path.Combine(corpus, "docx-roundtrip");
        if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        var saved = Directory.CreateDirectory(Path.Combine(work, "saved")).FullName;
        var scratch = TestTemp.CreateSubdirectory("nexaflow-docx-roundtrip-").FullName;

        var files = Directory.EnumerateFiles(Path.Combine(corpus, "documents", "docx"), "*.docx").Order(StringComparer.Ordinal).ToList();
        if (Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_CORPUS_ONLY") is { Length: > 0 } only)
        {
            var ids = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            files = [.. files.Where(file => ids.Contains(Path.GetFileNameWithoutExtension(file)))];
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_CORPUS_LIMIT"), out var limit) && limit > 0) files = [.. files.Take(limit)];

        var trips = new ConcurrentBag<Trip>();
        var clock = Stopwatch.StartNew();

        try
        {
            // The largest first, so the run does not end on one long document while every other core is idle.
            Parallel.ForEach(Partitioner.Create(files.OrderByDescending(static file => new FileInfo(file).Length), EnumerablePartitionerOptions.NoBuffering),
                             new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) },
                             file => trips.Add(Travelled(file, Path.Combine(scratch, Path.GetFileNameWithoutExtension(file)), saved)));
        }
        finally
        {
            try { Directory.Delete(scratch, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        var all = trips.OrderBy(static trip => trip.Id, StringComparer.Ordinal).ToList();

        if (Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_ROUNDTRIP_WORD") is { Length: > 0 } asked)
            OpenedInWord(all, asked.Equals("all", StringComparison.OrdinalIgnoreCase) ? int.MaxValue : int.TryParse(asked, out var many) ? many : 0, corpus);

        File.WriteAllLines(Path.Combine(work, "documents.csv"), [Header, .. all.Select(static trip => trip.Csv())]);
        foreach (var trip in all.Where(static trip => trip.Broken is not null))
        {
            var broken = Directory.CreateDirectory(Path.Combine(work, "broken")).FullName;
            File.WriteAllText(Path.Combine(broken, trip.Id + ".before.txt"), trip.Broken!.Value.Before);
            File.WriteAllText(Path.Combine(broken, trip.Id + ".after.txt"), trip.Broken!.Value.After);
        }
        File.WriteAllText(Path.Combine(work, "summary.txt"), Summary(all, clock.Elapsed));

        var lost = all.Where(static trip => trip.Lost).ToList();
        Assert.AreEqual(0, lost.Count,
            $"{lost.Count} of {all.Count} document(s) lost or broke something on saving — {Path.Combine(work, "summary.txt")}:\n  "
            + string.Join("\n  ", lost.Take(20).Select(static trip => $"{trip.Id}: {string.Join("; ", trip.Findings.Where(static found => found.Lost).Select(static found => found.What))}")));
    }

    // ── One document ────────────────────────────────────────────────────────

    /// <summary>What a document's trips found: each a thing lost or broken, or a thing only noted.</summary>
    private sealed record Finding(string Trip, bool Lost, string What);

    private sealed class Trip(string id)
    {
        public string Id { get; } = id;

        public string Status { get; set; } = "ok";

        public List<Finding> Findings { get; } = [];

        /// <summary>The edits made to it, in order, said in words — what reproduces a finding.</summary>
        public List<string> Edits { get; } = [];

        /// <summary>The edited document as saved, for Word to open, or null where it was not saved.</summary>
        public string? Saved { get; set; }

        public string Word { get; set; } = "";

        /// <summary>The document just before the edit that first broke a part, and just after — written out beside the sweep to be read.</summary>
        public (string Before, string After)? Broken { get; set; }

        public bool Lost => Findings.Exists(static found => found.Lost);

        public void Lose(string trip, string what)
        {
            lock (Findings) Findings.Add(new Finding(trip, Lost: true, what));
        }

        public void Note(string trip, string what)
        {
            lock (Findings) Findings.Add(new Finding(trip, Lost: false, what));
        }

        private string Of(string trip) =>
            Findings.Exists(found => found.Trip == trip && found.Lost) ? "lost" : Findings.Exists(found => found.Trip == trip) ? "noted" : "ok";

        public string Csv() =>
            string.Join(',', Id, Status, Of("unchanged"), Of("edited"), Word, Quoted(string.Join(" | ", Edits)),
                        Quoted(string.Join("; ", Findings.Select(static found => $"{found.Trip}: {found.What}"))));

        private static string Quoted(string text) => "\"" + text.Replace("\"", "'", StringComparison.Ordinal).Replace('\n', ' ') + "\"";
    }

    private static Trip Travelled(string file, string scratch, string saved)
    {
        var trip = new Trip(Path.GetFileNameWithoutExtension(file));
        var vfs = VirtualFileSystem.Instance;

        Dictionary<string, byte[]> original;
        string text;
        try
        {
            original = Entries(File.ReadAllBytes(file));
            text = DocxPackage.UnpackAsync(vfs, file, Path.Combine(scratch, "unchanged")).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            // Refused as the Writing page refuses it: a package protected by a password, or no package at all.
            trip.Status = "unreadable";
            return trip;
        }

        Unchanged(trip, text, original, scratch);
        Edited(trip, file, text, original, scratch, saved);
        return trip;
    }

    /// <summary>Saved as opened: every entry back, the parts the same text, everything else the same bytes.</summary>
    private static void Unchanged(Trip trip, string text, Dictionary<string, byte[]> original, string scratch)
    {
        var package = Path.Combine(scratch, "unchanged.docx");
        if (Packed(trip, "unchanged", text, Path.Combine(scratch, "unchanged"), package, original) is not { } again) return;

        Held(trip, "unchanged", original, again, written: new HashSet<string>());
    }

    /// <summary>
    /// Saved after a run of a reader's edits: every entry back, each part nobody wrote in the same text and every other entry the same bytes; the
    /// parts written in reading as XML, naming only relationships there are, reading no worse than they did; and read back as the page held them.
    /// </summary>
    private static void Edited(Trip trip, string file, string text, Dictionary<string, byte[]> original, string scratch, string saved)
    {
        string edited;
        try
        {
            if (WorkedOver(trip, text) is not { } made)
            {
                trip.Note("edited", "nothing the edits did changed the document");
                return;
            }

            edited = made;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            trip.Lose("edited", $"an edit threw: {ex.GetType().Name}: {ex.Message} {ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
            return;
        }

        var folder = Path.Combine(scratch, "edited");
        try
        {
            DocxPackage.UnpackAsync(VirtualFileSystem.Instance, file, folder).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            trip.Lose("edited", $"not opened again: {ex.Message}");
            return;
        }

        var package = Path.Combine(saved, trip.Id + ".docx");
        if (Packed(trip, "edited", edited, folder, package, original) is not { } again) return;
        trip.Saved = package;

        var before = DocxPackage.Parts(text).ToDictionary(static part => Entry(part.Name), static part => part.Content, StringComparer.Ordinal);
        var after = DocxPackage.Parts(edited).ToDictionary(static part => Entry(part.Name), static part => part.Content, StringComparer.Ordinal);
        var written = after.Where(part => !before.TryGetValue(part.Key, out var was) || was != part.Value).Select(static part => part.Key).ToHashSet(StringComparer.Ordinal);

        Held(trip, "edited", original, again, written);
        EveryPartTyped(trip, original, again);
        Related(trip, original, again, written);
        ReadNoWorse(trip, before, after, written);

        // What was saved is what the page held: unpacked again, every part says what it said when it was saved.
        try
        {
            var back = DocxPackage.UnpackAsync(VirtualFileSystem.Instance, package, Path.Combine(scratch, "back")).GetAwaiter().GetResult();
            var read = DocxPackage.Parts(back).ToDictionary(static part => Entry(part.Name), static part => part.Content, StringComparer.Ordinal);
            foreach (var (name, content) in after)
                if (!read.TryGetValue(name, out var said)) trip.Lose("edited", $"{name} not read back");
                else if (said != content) trip.Lose("edited", $"{name} read back as other than the page held");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            trip.Lose("edited", $"the saved document did not open again: {ex.Message}");
        }
    }

    // ── A reader's hand ─────────────────────────────────────────────────────

    /// <summary>
    /// <paramref name="text"/> worked over by a run of edits, drawn from the document's own name so the same run is made every time — each made
    /// as the page makes it, through an engine showing the document as the page does, with everything it follows up on run — or null where the
    /// document came out as it went in.
    /// </summary>
    private static string? WorkedOver(Trip trip, string text)
    {
        var random = new Random(StableSeed(trip.Id));
        var turns = new Turns();
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, turns);
        engine.Show(new ShownAs(AvaloniaStyles.Light) { Language = "docx" });
        engine.EditedDocument = new EditedDocument(text);
        engine.View.Fit(engine.View.RoomOffered(900, unlimited: false));
        if (!turns.Settled(engine)) throw new TimeoutException("the document was not read in time");
        engine.KeyboardHeld(true);

        var edits = random.Next(6, 14);
        var broken = false;
        for (var made = 0; made < edits; made++)
        {
            // Somewhere words are written — where a reader clicks — as the document now stands.
            var now = engine.EditedDocument.ToString();
            var places = Runs.Matches(now);
            if (places.Count == 0) break;

            // Only where words are drawn: a reader clicks on what is shown, never on a copy kept for an older reader or a part not laid out.
            if (Drawn(engine, turns, places, random) is not { } at)
            {
                trip.Note("edited", $"after {made} edit(s), no drawn words found to edit");
                break;
            }

            trip.Edits.Add(Edit(engine, random, at));
            if (!turns.Settled(engine)) throw new TimeoutException($"edit {made + 1} did not settle in time");

            // The edit that first leaves a part not reading as XML is named, so what broke it can be made again from the edits before it.
            if (!broken && BrokenBy(now, engine.EditedDocument.ToString()) is { } why)
            {
                trip.Lose("edited", $"edit {made + 1} ({trip.Edits[^1]}) left {why}");
                trip.Broken = (now, engine.EditedDocument.ToString());
                broken = true;
            }
        }

        var edited = engine.EditedDocument.ToString();
        return edited == text ? null : edited;
    }

    /// <summary>
    /// A place between the letters of words the page draws, drawn at random from <paramref name="places"/> and the caret put there — or null where
    /// none of a score of tries stood among drawn words, the caret going somewhere else or nowhere words are laid.
    /// </summary>
    private static int? Drawn(ContentEngine engine, Turns turns, MatchCollection places, Random random)
    {
        for (var tried = 0; tried < 20; tried++)
        {
            var between = Between(places[random.Next(places.Count)].Groups[2]);
            var at = between[random.Next(between.Count)];
            engine.Editor.TakeCaret(at);
            turns.Settled(engine);

            if (engine.Editor.Caret == at && engine.Frame.Laid.Root.WordsAt(at) is { Words: not null, Part: not null }) return at;
        }

        return null;
    }

    /// <summary>The first part an edit changed from <paramref name="before"/> that no longer reads as XML, and why — or null where none.</summary>
    private static string? BrokenBy(string before, string after)
    {
        var was = DocxPackage.Parts(before).ToDictionary(static part => part.Name, static part => part.Content, StringComparer.Ordinal);
        foreach (var part in DocxPackage.Parts(after))
        {
            if (!IsXml(part.Name) || (was.TryGetValue(part.Name, out var then) && then == part.Content)) continue;
            if (Unreadable(Encoding.UTF8.GetBytes(part.Content)) is { } why && (then is null || Unreadable(Encoding.UTF8.GetBytes(then)) is null))
                return $"{Entry(part.Name)} not reading as XML: {why}";
        }

        return null;
    }

    /// <summary>
    /// The places between the letters of a run's words, as offsets into the package — where a click puts the caret: never inside a character
    /// reference, nor between the halves of a letter written as two.
    /// </summary>
    private static List<int> Between(Group run)
    {
        var places = new List<int>();
        var text = run.Value;
        var at = 0;
        while (true)
        {
            places.Add(run.Index + at);
            if (at >= text.Length) return places;

            var end = text[at] == '&' ? text.IndexOf(';', at) : -1;
            at = end > at ? end + 1 : char.IsHighSurrogate(text[at]) && at + 1 < text.Length ? at + 2 : at + 1;
        }
    }

    /// <summary>One edit at the caret, drawn at random, made — and said, so the run can be read back.</summary>
    private static string Edit(ContentEngine engine, Random random, int at)
    {
        void Key(EditingKey key, HeldKeys held = HeldKeys.None) => engine.Input(new ContentKey(key, held));

        void Pick(int letters, EditingKey along = EditingKey.Right, HeldKeys more = HeldKeys.None)
        {
            for (var step = 0; step < letters; step++) Key(along, HeldKeys.Shift | more);
        }

        switch (random.Next(13))
        {
            case 0 or 1 or 2:
                var typed = Typed[random.Next(Typed.Length)];
                engine.Input(new ContentText(typed));
                return $"@{at} type '{typed}'";

            case 3:
                Key(EditingKey.Enter);
                return $"@{at} Enter";

            case 4:
                Key(EditingKey.Tab);
                return $"@{at} Tab";

            case 5:
                var back = random.Next(1, 6);
                for (var step = 0; step < back; step++) Key(EditingKey.Back);
                return $"@{at} Backspace x{back}";

            case 6:
                var forward = random.Next(1, 6);
                for (var step = 0; step < forward; step++) Key(EditingKey.Delete);
                return $"@{at} Delete x{forward}";

            case 7:
                var letters = random.Next(1, 20);
                Pick(letters);
                var over = Typed[random.Next(Typed.Length)];
                engine.Input(new ContentText(over));
                return $"@{at} pick {letters} letters, type '{over}' over them";

            case 8:
                var words = random.Next(1, 4);
                Pick(words, more: HeldKeys.Control);
                var styled = random.Next(2) == 0 ? EditingKey.B : EditingKey.I;
                Key(styled, HeldKeys.Control);
                return $"@{at} pick {words} words, Ctrl+{styled}";

            case 9:
                var lines = random.Next(1, 4);
                Pick(lines, EditingKey.Down);
                var across = random.Next(3);
                if (across == 0) Key(EditingKey.Delete);
                else if (across == 1) Key(EditingKey.B, HeldKeys.Control);
                else engine.Input(new ContentText("Zq"));
                return $"@{at} pick {lines} lines down, then {(across == 0 ? "Delete" : across == 1 ? "Ctrl+B" : "type 'Zq'")}";

            case 10:
                Key(EditingKey.Z, HeldKeys.Control);
                if (random.Next(2) == 0)
                {
                    Key(EditingKey.Y, HeldKeys.Control);
                    return $"@{at} Ctrl+Z, Ctrl+Y";
                }

                return $"@{at} Ctrl+Z";

            default:
                return Bar(engine, random, at);
        }
    }

    /// <summary>A control of the formatting bar where the caret stands — perhaps over words picked out first — used as a reader uses it.</summary>
    private static string Bar(ContentEngine engine, Random random, int at)
    {
        var picked = random.Next(3) == 0 ? 0 : random.Next(1, 12);
        for (var step = 0; step < picked; step++) engine.Input(new ContentKey(EditingKey.Right, HeldKeys.Shift));

        if (engine.RibbonAtCaret() is not { } ribbon || ribbon.Controls.Count == 0) return $"@{at} the bar offered nothing";

        // The clipboard's are the window's, which a sweep has none of.
        var usable = ribbon.Controls.Where(static control => control.Group != "clipboard").ToList();
        if (usable.Count == 0) return $"@{at} the bar offered only the clipboard";

        var control = usable[random.Next(usable.Count)];
        switch (control)
        {
            case MiniRibbonButton { Disabled: false } button:
                ribbon.Use(button.Pressed);
                return $"@{at} over {picked} letters, pressed {button.Id}";

            case MiniRibbonChoice choice when choice.Options.Count > 0:
                var option = choice.Options[random.Next(choice.Options.Count)];
                ribbon.Use(edit => choice.Chosen(edit, option));
                return $"@{at} over {picked} letters, chose {choice.Id}.{option.Id}";

            case MiniRibbonEntry entry when entry.Listed.Count > 0:
                var value = entry.Listed[random.Next(entry.Listed.Count)];
                ribbon.Use(edit => entry.Entered(edit, value));
                return $"@{at} over {picked} letters, entered {entry.Id} = {value}";

            default:
                return $"@{at} over {picked} letters, {control.Id} could do nothing";
        }
    }

    /// <summary>A seed the same on every machine and every run for the same document: its name's characters folded together.</summary>
    private static int StableSeed(string id)
    {
        var seed = 17;
        foreach (var character in id) seed = unchecked((seed * 31) + character);
        return seed;
    }

    /// <summary>
    /// The turns of the thread a document is edited on, as a window's dispatcher gives the thread it runs on: what the engine posts — a reading
    /// finished on another thread, an edit waiting for it — waits in order until <see cref="Settled"/> runs it.
    /// </summary>
    private sealed class Turns : SynchronizationContext
    {
        /// <summary>How long the largest document of a corpus may take to be read before it is given up on.</summary>
        private static readonly TimeSpan Patience = TimeSpan.FromMinutes(2);

        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _waiting = new();

        public override void Post(SendOrPostCallback d, object? state) => _waiting.Enqueue((d, state));

        public override SynchronizationContext CreateCopy() => this;

        /// <summary>Runs what waits until <paramref name="engine"/> has nothing left to read and nothing waits — false where that took too long.</summary>
        public bool Settled(ContentEngine engine)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < Patience)
            {
                while (_waiting.TryDequeue(out var next)) next.Callback(next.State);
                if (!engine.Rereading && _waiting.IsEmpty) return true;

                Thread.Sleep(1);
            }

            return false;
        }
    }

    // ── What a save is held to ──────────────────────────────────────────────

    /// <summary>The package <paramref name="text"/> packs into from <paramref name="folder"/>, read back — or null, the loss said, where it cannot be.</summary>
    private static Dictionary<string, byte[]>? Packed(Trip trip, string name, string text, string folder, string package, Dictionary<string, byte[]> original)
    {
        try
        {
            DocxPackage.PackAsync(VirtualFileSystem.Instance, text, folder, package).GetAwaiter().GetResult();
            var again = Entries(File.ReadAllBytes(package));

            // Every part that is XML reads as XML — unless it did not as it was opened, which is the original's fault, not the save's.
            foreach (var (entry, bytes) in again)
            {
                if (!IsXml(entry) || Unreadable(bytes) is not { } why) continue;

                if (original.TryGetValue(entry, out var was) && Unreadable(was) is not null) trip.Note(name, $"{entry} did not read as XML as it was opened either");
                else trip.Lose(name, $"{entry} no longer reads as XML: {why}");
            }

            return again;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            trip.Lose(name, $"not packed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// <paramref name="again"/> held against <paramref name="original"/>: every entry there still — the parts nobody wrote in, the same text however
    /// encoded; everything else, the same bytes — and none <paramref name="written"/> lost.
    /// </summary>
    private static void Held(Trip trip, string name, Dictionary<string, byte[]> original, Dictionary<string, byte[]> again, IReadOnlySet<string> written)
    {
        foreach (var (entry, bytes) in original)
        {
            if (!again.TryGetValue(entry, out var saved))
            {
                trip.Lose(name, $"{entry} not written back");
                continue;
            }

            if (written.Contains(entry) || bytes.AsSpan().SequenceEqual(saved)) continue;

            if (!IsXml(entry)) trip.Lose(name, $"{entry} written back changed");
            else if (Decoded(bytes) != Decoded(saved)) trip.Lose(name, $"{entry}, which nobody wrote in, written back as other text");
        }

        foreach (var entry in again.Keys.Where(entry => !original.ContainsKey(entry))) trip.Note(name, $"{entry} written that was not there");
    }

    /// <summary>Every entry has a content type in the saved package, wherever it had one in the original — Word opens no package with a part it cannot type.</summary>
    private static void EveryPartTyped(Trip trip, Dictionary<string, byte[]> original, Dictionary<string, byte[]> again)
    {
        if (!again.TryGetValue("[Content_Types].xml", out var types) || !original.TryGetValue("[Content_Types].xml", out var wereTypes)) return;

        var (now, then) = (Kinds(types), Kinds(wereTypes));
        foreach (var entry in again.Keys.Where(static entry => entry != "[Content_Types].xml"))
            if (then(entry) is not null && now(entry) is null) trip.Lose("edited", $"{entry} has no content type");
    }

    /// <summary>What type a content-types part gives each entry: its own override, else its extension's default.</summary>
    private static Func<string, string?> Kinds(byte[] types)
    {
        var said = Decoded(types);
        var overrides = Regex.Matches(said, "<Override[^>]*PartName=\"([^\"]+)\"[^>]*ContentType=\"([^\"]+)\"")
            .ToDictionary(static match => Uri.UnescapeDataString(match.Groups[1].Value).TrimStart('/'), static match => match.Groups[2].Value, StringComparer.OrdinalIgnoreCase);
        var defaults = Regex.Matches(said, "<Default[^>]*Extension=\"([^\"]+)\"[^>]*ContentType=\"([^\"]+)\"")
            .ToDictionary(static match => match.Groups[1].Value, static match => match.Groups[2].Value, StringComparer.OrdinalIgnoreCase);

        return entry => overrides.TryGetValue(entry, out var own) ? own : defaults.TryGetValue(Path.GetExtension(entry).TrimStart('.'), out var kind) ? kind : null;
    }

    /// <summary>Every relationship a part written in names — <c>r:id</c>, <c>r:embed</c>, <c>r:link</c> — is one its relationships part holds, where it was in the original.</summary>
    private static void Related(Trip trip, Dictionary<string, byte[]> original, Dictionary<string, byte[]> again, IReadOnlySet<string> written)
    {
        foreach (var entry in written)
        {
            if (!again.TryGetValue(entry, out var bytes) || !IsXml(entry)) continue;

            var rels = Path.Combine(Path.GetDirectoryName(entry) ?? string.Empty, "_rels", Path.GetFileName(entry) + ".rels").Replace('\\', '/');
            var held = again.TryGetValue(rels, out var relsBytes) ? Ids(Decoded(relsBytes)) : [];
            var wasNamed = original.TryGetValue(entry, out var was) ? Named(Decoded(was)) : [];

            foreach (var id in Named(Decoded(bytes)).Where(id => !held.Contains(id) && !wasNamed.Contains(id)))
                trip.Lose("edited", $"{entry} names relationship {id}, which {rels} does not hold");
        }
    }

    private static HashSet<string> Ids(string rels) => [.. Regex.Matches(rels, "<Relationship[^>]*\\bId=\"([^\"]+)\"").Select(static match => match.Groups[1].Value)];

    private static HashSet<string> Named(string part) => [.. Regex.Matches(part, "\\br:(?:id|embed|link|pict|dm|lo|qs|cs)=\"([^\"]+)\"").Select(static match => match.Groups[1].Value)];

    /// <summary>No part written in reads worse than it did: as many of its nodes troubled as before, or fewer.</summary>
    private static void ReadNoWorse(Trip trip, Dictionary<string, string> before, Dictionary<string, string> after, IReadOnlySet<string> written)
    {
        foreach (var entry in written)
        {
            if (!after.TryGetValue(entry, out var now) || !IsXml(entry)) continue;

            var troubledNow = Troubled(now);
            var troubledThen = before.TryGetValue(entry, out var then) ? Troubled(then) : 0;
            if (troubledNow > troubledThen) trip.Lose("edited", $"{entry} reads worse than it did: {troubledNow} troubled node(s), {troubledThen} before");
        }
    }

    private static int Troubled(string part) =>
        DocxParser.Parse(DocxPackageText.Header("/part.xml", DocxPartBytes.Utf8, first: true) + part).SelfAndDescendants().Count(static node => node.Trouble is not null);

    // ── Word ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Up to <paramref name="many"/> edited saves, drawn at random, opened by Word — one at a time on a thread of its own, as Word's automation asks
    /// — a save it does not open, where it opens the original, has been broken by saving. Word is started again every so often, as a long run of
    /// documents wears on it.
    /// </summary>
    private static void OpenedInWord(List<Trip> trips, int many, string corpus)
    {
        var asked = trips.Where(static trip => trip.Saved is not null).OrderBy(static trip => StableSeed(trip.Id)).Take(many).ToList();
        var documents = Path.Combine(corpus, "documents", "docx");

        var thread = new Thread(() =>
        {
            dynamic? word = null;
            var opened = 0;
            try
            {
                foreach (var trip in asked)
                {
                    if (word is null || opened++ % 200 == 0)
                    {
                        Quit(word);
                        word = Activator.CreateInstance(Type.GetTypeFromProgID("Word.Application") ?? throw new InvalidOperationException("Word is not installed"))!;
                        word.Visible = false;
                        word.DisplayAlerts = 0;
                    }

                    if (!Opens(word, Path.Combine(documents, trip.Id + ".docx")))
                    {
                        trip.Word = "refuses the original";
                        continue;
                    }

                    if (Opens(word, trip.Saved!)) trip.Word = "ok";
                    else
                    {
                        trip.Word = "not opened";
                        trip.Lose("word", "Word does not open the saved document, though it opens the original");
                    }
                }
            }
            finally
            {
                Quit(word);
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        static bool Opens(dynamic word, string path)
        {
            try
            {
                var document = word.Documents.Open(FileName: path, ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false, Visible: false,
                                                   OpenAndRepair: false, NoEncodingDialog: true);
                document.Close(0);
                return true;
            }
            catch (COMException)
            {
                return false;
            }
        }

        static void Quit(dynamic? word)
        {
            if (word is null) return;

            try { word.Quit(0); } catch (COMException) { }
            Marshal.FinalReleaseComObject(word);
        }
    }

    // ── Reading packages ────────────────────────────────────────────────────

    /// <summary>Every file a package holds, by its path in it.</summary>
    private static Dictionary<string, byte[]> Entries(byte[] package)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/')) continue;

            using var stream = entry.Open();
            using var read = new MemoryStream();
            stream.CopyTo(read);
            entries[entry.FullName] = read.ToArray();
        }

        return entries;
    }

    /// <summary>A part's name as the page's text writes it, as the package holds it: no leading slash.</summary>
    private static string Entry(string name) => name.TrimStart('/');

    private static bool IsXml(string entry) => entry.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || entry.EndsWith(".rels", StringComparison.OrdinalIgnoreCase);

    /// <summary>A part's text, read as its byte order mark says, UTF-8 where it has none.</summary>
    private static string Decoded(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>Why <paramref name="bytes"/> do not read as XML — or null where they do.</summary>
    private static string? Unreadable(byte[] bytes)
    {
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            while (reader.Read()) { }
            return null;
        }
        catch (XmlException ex)
        {
            return ex.Message;
        }
    }

    // ── Reporting ───────────────────────────────────────────────────────────

    private static string Summary(List<Trip> all, TimeSpan took)
    {
        var text = new StringBuilder();
        text.AppendLine($"{all.Count} document(s) in {took:hh\\:mm\\:ss}").AppendLine();

        foreach (var group in all.GroupBy(static trip => trip.Status).OrderByDescending(static group => group.Count()))
            text.AppendLine($"  {group.Count(),5}  {group.Key}");

        text.AppendLine();
        foreach (var trip in new[] { "unchanged", "edited", "word" })
        {
            var lost = all.Count(each => each.Findings.Exists(found => found.Trip == trip && found.Lost));
            var noted = all.Count(each => each.Findings.Exists(found => found.Trip == trip && !found.Lost));
            text.AppendLine($"  {trip,-10} lost or broke something in {lost}, noted something in {noted}");
        }

        foreach (var group in all.Where(static trip => trip.Word.Length > 0).GroupBy(static trip => trip.Word).OrderByDescending(static group => group.Count()))
            text.AppendLine($"  Word: {group.Count(),5}  {group.Key}");

        text.AppendLine().AppendLine("== what was found, by kind");
        foreach (var kind in all.SelectMany(static trip => trip.Findings.Select(found => (found.Trip, found.Lost, Kind: Regex.Replace(found.What, @"\d+|[A-Za-z0-9_\-./\[\]]+\.(xml|rels|png|jpg|jpeg|emf|wmf|gif|bmp|bin|docx)", "#"), trip.Id)))
                                .GroupBy(static found => (found.Trip, found.Lost, found.Kind)).OrderByDescending(static group => group.Count()))
            text.AppendLine($"  {kind.Count(),5}  {(kind.Key.Lost ? "LOST " : "noted")}  {kind.Key.Trip}: {kind.Key.Kind}   e.g. {string.Join(", ", kind.Take(4).Select(static found => found.Id))}");

        return text.ToString();
    }
}
