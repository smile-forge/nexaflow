using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Features.Writing.Odt;

/// <summary>
/// Every OpenDocument text of a corpus saved again as the Writing page saves it — opened into its folder and packed back — and held against
/// the package it was opened from, three ways: <em>unchanged</em>, every entry it held written back as it was, its parts the same text;
/// <em>edited</em>, a word typed before the first word of its first paragraph as the page types it, everything else as it was and every word it
/// said still said; and
/// <em>flat</em>, written as one flat document and parted again, its words and pictures the same.
/// <para>
/// What it finds goes beside the corpus in <c>odt-roundtrip\</c>: <c>documents.csv</c>, every document's three trips, and
/// <c>summary.txt</c>, what was found and where. Something lost or changed that was not written in — an entry gone, a part's text or a
/// picture's bytes not as they were, a word no longer said, a part that no longer reads as XML — fails the sweep. An empty folder of the
/// package not written back is noted, not failed: a folder holds nothing to lose.
/// </para>
/// <para>
/// Opt-in, local and long: <c>NEXAFLOW_ODT_CORPUS</c> names the corpus, its documents in <c>documents\odt\</c>;
/// <c>NEXAFLOW_ODT_CORPUS_ONLY</c> and <c>NEXAFLOW_ODT_CORPUS_LIMIT</c> narrow it as the fidelity sweep's do. With
/// <c>NEXAFLOW_ODT_ROUNDTRIP_SOFFICE</c> naming LibreOffice's <c>soffice</c>, LibreOffice opens every edited document as well, in a profile
/// of its own that asks for no printer, and must read the word typed into it — skipping a document whose original LibreOffice refused too, as its renders record.
/// </para>
/// </summary>
[TestClass]
[NoCoverage("opt-in save round-trip sweep over an external corpus of OpenDocument text")]
public class OdtCorpusRoundTripTests
{
    /// <summary>What is typed into each document's first paragraph, and read back.</summary>
    private const string Typed = "Zq ";

    private static readonly Regex Word = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled);

    /// <summary>How many documents LibreOffice is handed at once.</summary>
    private const int Batch = 40;

    private const string Header = "id,status,unchanged,edited,flat,libreoffice,findings";

    [TestMethod]
    public void EveryDocument_IsSavedAgain_LosingNothingNotWrittenIn()
    {
        if (Environment.GetEnvironmentVariable("NEXAFLOW_ODT_CORPUS") is not { Length: > 0 } corpus)
        {
            Assert.Inconclusive("Set NEXAFLOW_ODT_CORPUS to a corpus holding documents\\odt to run this sweep.");
            return;
        }

        var work = Path.Combine(corpus, "odt-roundtrip");
        if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        var saved = Directory.CreateDirectory(Path.Combine(work, "saved")).FullName;
        var scratch = TestTemp.CreateSubdirectory("nexaflow-odt-roundtrip-").FullName;

        var files = Directory.EnumerateFiles(Path.Combine(corpus, "documents", "odt"), "*.odt").Order(StringComparer.Ordinal).ToList();
        if (Environment.GetEnvironmentVariable("NEXAFLOW_ODT_CORPUS_ONLY") is { Length: > 0 } only)
        {
            var ids = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            files = [.. files.Where(file => ids.Contains(Path.GetFileNameWithoutExtension(file)))];
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("NEXAFLOW_ODT_CORPUS_LIMIT"), out var limit) && limit > 0) files = [.. files.Take(limit)];

        var trips = new ConcurrentBag<Trip>();
        var clock = Stopwatch.StartNew();

        try
        {
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) },
                             file => trips.Add(Travelled(file, Path.Combine(scratch, Path.GetFileNameWithoutExtension(file)), saved)));
        }
        finally
        {
            try { Directory.Delete(scratch, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        var all = trips.OrderBy(static trip => trip.Id, StringComparer.Ordinal).ToList();

        if (Environment.GetEnvironmentVariable("NEXAFLOW_ODT_ROUNDTRIP_SOFFICE") is { Length: > 0 } soffice)
            Opened(all, soffice, saved, Refused(Path.Combine(corpus, "renders", "libreoffice", "results.jsonl")), Path.Combine(work, "libreoffice"));

        File.WriteAllLines(Path.Combine(work, "documents.csv"), [Header, .. all.Select(static trip => trip.Csv())]);
        File.WriteAllText(Path.Combine(work, "summary.txt"), Summary(all, clock.Elapsed));

        var lost = all.Where(static trip => trip.Lost).ToList();
        Assert.AreEqual(0, lost.Count,
            $"{lost.Count} of {all.Count} document(s) lost or changed something on saving — {Path.Combine(work, "summary.txt")}:\n  "
            + string.Join("\n  ", lost.Take(20).Select(static trip => $"{trip.Id}: {string.Join("; ", trip.Findings.Where(static found => found.Lost).Select(static found => found.What))}")));
    }

    // ── One document ────────────────────────────────────────────────────────

    /// <summary>What a document's trips found: each a thing lost, or a thing only noted.</summary>
    private sealed record Finding(string Trip, bool Lost, string What);

    private sealed class Trip(string id)
    {
        public string Id { get; } = id;

        public string Status { get; set; } = "ok";

        public List<Finding> Findings { get; } = [];

        /// <summary>The edited document as saved, for LibreOffice to open, or null where it was not saved.</summary>
        public string? Edited { get; set; }

        public string LibreOffice { get; set; } = "";

        public bool Lost => Findings.Exists(static found => found.Lost);

        public void Lose(string trip, string what) => Findings.Add(new Finding(trip, Lost: true, what));

        public void Note(string trip, string what) => Findings.Add(new Finding(trip, Lost: false, what));

        private string Of(string trip) =>
            Findings.Exists(found => found.Trip == trip && found.Lost) ? "lost" : Findings.Exists(found => found.Trip == trip) ? "noted" : "ok";

        public string Csv() =>
            string.Join(',', Id, Status, Of("unchanged"), Of("edited"), Of("flat"), LibreOffice,
                        "\"" + string.Join("; ", Findings.Select(static found => $"{found.Trip}: {found.What}")).Replace("\"", "'", StringComparison.Ordinal) + "\"");
    }

    private static Trip Travelled(string file, string scratch, string saved)
    {
        var trip = new Trip(Path.GetFileNameWithoutExtension(file));
        var vfs = VirtualFileSystem.Instance;

        Dictionary<string, byte[]> original;
        WritingUnpacked opened;
        try
        {
            original = Entries(File.ReadAllBytes(file), out var folders);
            if (!original.ContainsKey(OdtPackage.Content))
            {
                trip.Status = "not text";
                return trip;
            }

            opened = OdtPackage.UnpackAsync(vfs, file, Path.Combine(scratch, "unchanged")).GetAwaiter().GetResult();
            if (folders.Count > 0) trip.Note("unchanged", $"{folders.Count} empty folder(s) not written back");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            // Refused as the Writing page refuses it: a package protected by a password, or no package at all.
            trip.Status = ex.Message.Contains("password", StringComparison.Ordinal) ? "refused: password" : "unreadable";
            return trip;
        }

        var text = opened.Document.ToString();
        var words = Words(OdtParser.Text(text));

        Unchanged(trip, opened, original, scratch);
        Edited(trip, opened, text, words, original, scratch, saved);
        Flat(trip, text, words, original, scratch);

        return trip;
    }

    /// <summary>Saved as opened: every entry back as it was, the parts the same text, the manifest naming every file it named.</summary>
    private static void Unchanged(Trip trip, WritingUnpacked opened, Dictionary<string, byte[]> original, string scratch)
    {
        var package = Path.Combine(scratch, "unchanged.odt");
        if (Packed(trip, "unchanged", opened.Document, opened.Parts, opened.Folder, package, original) is not { } again) return;

        Held(trip, "unchanged", original, again, parts: [OdtPackage.Content, OdtPackage.Styles, OdtPackage.Settings]);
    }

    /// <summary>Saved with a word typed before the first word of its first paragraph: every other entry as it was, and every word it said said still.</summary>
    private static void Edited(Trip trip, WritingUnpacked opened, string text, List<string> words, Dictionary<string, byte[]> original, string scratch, string saved)
    {
        if (FirstWords(text) is not { } at)
        {
            trip.Note("edited", "no paragraph with words to type into");
            return;
        }

        if (TypedAt(text, at) is not { } edited)
        {
            trip.Lose("edited", "the page did not take what was typed before the first word of the first paragraph");
            return;
        }

        var package = Path.Combine(saved, trip.Id + ".odt");
        if (Packed(trip, "edited", ContentDocument.Of(edited), opened.Parts, opened.Folder, package, original) is not { } again) return;

        Held(trip, "edited", original, again, parts: [OdtPackage.Styles, OdtPackage.Settings]);
        trip.Edited = package;

        var read = OdtPackage.Read(File.ReadAllBytes(package));
        if (read is null)
        {
            trip.Lose("edited", "read back as no text");
            return;
        }

        var expected = words.Append(Typed.Trim().ToLowerInvariant()).ToList();
        if (Missing(expected, Words(OdtParser.Text(read))) is { Length: > 0 } missing) trip.Lose("edited", $"words no longer said: {missing}");
    }

    /// <summary>
    /// <paramref name="text"/> with <see cref="Typed"/> typed at <paramref name="at"/> as the Writing page types it — an engine showing the document as
    /// the page does, read to its end, the caret put there and the words sent as keys send them, and everything the engine follows up on run — so what
    /// is saved is what an edit writes, a cell giving up a value it held apart from its words included; or null where the page did not write them.
    /// </summary>
    private static string? TypedAt(string text, int at)
    {
        var turns = new Turns();
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, turns);
        engine.Show(new ShownAs(AvaloniaStyles.Light) { Language = OdtParser.Language });
        engine.EditedDocument = new EditedDocument(text);
        engine.View.Fit(engine.View.RoomOffered(900, unlimited: false));
        if (!turns.Settled(engine)) return null;

        engine.Editor.TakeCaret(at);
        if (!engine.Input(new ContentText(Typed)) || !turns.Settled(engine)) return null;

        var edited = engine.EditedDocument.ToString();
        return edited == text ? null : edited;
    }

    /// <summary>
    /// The turns of the thread a document is typed into, as a window's dispatcher gives the thread it runs on: what the engine posts — a reading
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

    /// <summary>Written as one flat document and parted again: the same words, and every picture it held with the same bytes.</summary>
    private static void Flat(Trip trip, string text, List<string> words, Dictionary<string, byte[]> original, string scratch)
    {
        var vfs = VirtualFileSystem.Instance;
        string flat;

        try
        {
            flat = OdtFlat.FlattenAsync(vfs, text, Path.Combine(scratch, "unchanged")).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException)
        {
            // A document whose own content or styles do not read as XML can be written flat by no one.
            if (new[] { OdtPackage.Content, OdtPackage.Styles }.Any(part => original.TryGetValue(part, out var was) && Unreadable(was) is not null))
                trip.Note("flat", "not written flat: its content or styles did not read as XML as it was opened");
            else
                trip.Lose("flat", $"not written flat: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        if (Missing(words, Words(OdtParser.Text(flat))) is { Length: > 0 } flatMissing) trip.Lose("flat", $"words not said in the flat document: {flatMissing}");

        var parted = Path.Combine(scratch, "parted");
        string again;
        try
        {
            again = OdtFlat.UnflattenAsync(vfs, flat, parted, OdtPackage.TextType).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException)
        {
            trip.Lose("flat", $"not parted again: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        if (Missing(words, Words(OdtParser.Text(again))) is { Length: > 0 } missing) trip.Lose("flat", $"words not said once parted again: {missing}");

        // A picture is parted out under a name its bytes give it, so it is looked for by its bytes; one no part names is not carried, as
        // an office suite carries none into a flat document.
        var pictures = Directory.Exists(Path.Combine(parted, "Pictures"))
            ? Directory.EnumerateFiles(Path.Combine(parted, "Pictures"), "*", SearchOption.AllDirectories).Select(static path => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))).ToHashSet()
            : [];
        var named = string.Concat(original.Where(static entry => entry.Key.EndsWith(".xml", StringComparison.Ordinal) && entry.Key != OdtPackage.Manifest).Select(static entry => Decoded(entry.Value)));

        foreach (var (name, bytes) in original.Where(static entry => entry.Key.StartsWith("Pictures/", StringComparison.Ordinal)))
        {
            if (!named.Contains(name, StringComparison.Ordinal)) trip.Note("flat", $"{name}, which no part names, not carried");
            else if (!pictures.Contains(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)))) trip.Lose("flat", $"{name} not parted out again");
        }

        Packed(trip, "flat", ContentDocument.Of(again), [], parted, Path.Combine(scratch, "parted.odt"), original);
    }

    /// <summary>
    /// The package <paramref name="document"/> packs into — its parts read as <paramref name="read"/>, its files from <paramref name="folder"/> —
    /// read back, or null, the loss said, where it cannot be.
    /// </summary>
    private static Dictionary<string, byte[]>? Packed(Trip trip, string name, ContentDocument document, IReadOnlyList<PackageTextPart> read, string folder,
                                                      string package, Dictionary<string, byte[]> original)
    {
        try
        {
            OdtPackage.PackAsync(VirtualFileSystem.Instance, document, read, folder, package).GetAwaiter().GetResult();
            var again = Entries(File.ReadAllBytes(package), out _);

            using var zip = ZipFile.OpenRead(package);
            if (zip.Entries[0].FullName != OdtPackage.MimeType || zip.Entries[0].CompressedLength != zip.Entries[0].Length)
                trip.Lose(name, "what the package is not first and stored");

            foreach (var part in new[] { OdtPackage.Content, OdtPackage.Styles, OdtPackage.Settings, OdtPackage.Manifest })
            {
                if (!again.TryGetValue(part, out var bytes) || Unreadable(bytes) is not { } why) continue;

                // A part that did not read as XML as it was opened is the original's fault, not the save's.
                if (original.TryGetValue(part, out var was) && Unreadable(was) is not null) trip.Note(name, $"{part} did not read as XML as it was opened either");
                else trip.Lose(name, $"{part} no longer reads as XML: {why}");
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
    /// <paramref name="again"/> held against <paramref name="original"/>: every entry there still, each with its bytes — <paramref name="parts"/>
    /// the same text however encoded, the manifest naming every file it named.
    /// </summary>
    private static void Held(Trip trip, string name, Dictionary<string, byte[]> original, Dictionary<string, byte[]> again, string[] parts)
    {
        foreach (var (entry, bytes) in original)
        {
            if (entry == OdtPackage.MimeType || (entry == OdtPackage.Content && !parts.Contains(entry))) continue;

            if (entry.StartsWith('/') || entry.Split('/').Contains(".."))
            {
                trip.Note(name, $"{entry}, outside the package's folder, not written back");
                continue;
            }

            if (!again.TryGetValue(entry, out var written))
            {
                trip.Lose(name, $"{entry} not written back");
            }
            else if (entry == OdtPackage.Manifest)
            {
                var named = Named(bytes).Except(Named(written)).ToList();
                if (named.Count > 0) trip.Lose(name, $"the manifest no longer names {string.Join(", ", named.Take(3))}");
            }
            else if (parts.Contains(entry))
            {
                if (Decoded(bytes) == Decoded(written)) continue;

                if (Unreadable(bytes) is not null) trip.Note(name, $"{entry}, which did not read as XML as it was opened, written back as other text");
                else trip.Lose(name, $"{entry} written back as other text");
            }
            else if (!bytes.AsSpan().SequenceEqual(written))
            {
                trip.Lose(name, $"{entry} written back changed");
            }
        }
    }

    // ── Reading packages ────────────────────────────────────────────────────

    /// <summary>Every file a package holds, by its path in it, and the folders it holds that hold nothing.</summary>
    private static Dictionary<string, byte[]> Entries(byte[] package, out List<string> folders)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        folders = [];

        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/'))
            {
                folders.Add(entry.FullName);
                continue;
            }

            using var stream = entry.Open();
            using var read = new MemoryStream();
            stream.CopyTo(read);
            entries[entry.FullName] = read.ToArray();
        }

        // A folder written as an entry of its own holds nothing worth noting where a file stands in it.
        folders = [.. folders.Where(folder => !entries.Keys.Any(file => file.StartsWith(folder, StringComparison.Ordinal)))];
        return entries;
    }

    /// <summary>A part's text, read as its byte order mark says, UTF-8 where it has none.</summary>
    private static string Decoded(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>Why <paramref name="bytes"/> no longer read as XML, as its declaration says they are written — or null where they do.</summary>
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

    /// <summary>Every file a manifest names.</summary>
    private static HashSet<string> Named(byte[] manifest) =>
        [.. Regex.Matches(Decoded(manifest), "manifest:full-path=\"([^\"]*)\"").Select(static match => match.Groups[1].Value)];

    /// <summary>Where the first word of the body's first paragraph saying anything starts — where a word typed before it goes.</summary>
    private static int? FirstWords(string text) => Seek(ContentPart.Of(OdtParser.Parse(text)), body: false, paragraph: false);

    private static int? Seek(ContentPart holder, bool body, bool paragraph)
    {
        foreach (var part in holder.Children)
        {
            if (part.Kind != OdtKinds.Element) continue;

            var local = Local(part);
            if (local is "tracked-changes" or "note" or "annotation" or "frame" or "custom-shape" or "forms") continue;

            // The first paragraph saying anything, at its first letter: where a click before its first word puts the caret.
            if (body && local is "p" or "h")
            {
                if (Says(part) && Lettered(part) is { } first) return first;
                continue;
            }

            if (Seek(part, body || local == "body", paragraph) is { } found) return found;
        }

        return null;
    }

    /// <summary>Where the first letter <paramref name="holder"/> draws stands — passing by what a note, a comment or a drawing in it holds — or null.</summary>
    private static int? Lettered(ContentPart holder)
    {
        foreach (var part in holder.Children)
        {
            if (part.Derived) continue;

            if (part.Kind is OdtKinds.Text or OdtKinds.Words && part.Text.Length - part.Text.TrimStart().Length is var blank && blank < part.Text.Length)
                return part.Start + blank;

            if (part.Kind == OdtKinds.Element && Local(part) is not ("note" or "annotation") && !Qualified(part).StartsWith("draw:", StringComparison.Ordinal)
                && Lettered(part) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>An element's name as its tag writes it, prefix and all.</summary>
    private static string Qualified(ContentPart element) =>
        element.Children.FirstOrDefault(static child => child.Kind == OdtKinds.Tag)?.Children.FirstOrDefault(static child => child.Kind == OdtKinds.Name)?.Text ?? string.Empty;

    /// <summary>Whether <paramref name="paragraph"/> holds any words in its own runs.</summary>
    private static bool Says(ContentPart paragraph) =>
        paragraph.Children.Any(child => ((child.Kind == OdtKinds.Text || child.Kind == OdtKinds.Words) && child.Text.Trim().Length > 0)
                                        || (child.Kind == OdtKinds.Element && Local(child) is "span" or "a" && Says(child)));

    private static string? Local(ContentPart element) =>
        element.Children.FirstOrDefault(static child => child.Kind == OdtKinds.Tag)?.Children.FirstOrDefault(static child => child.Kind == OdtKinds.Name)?.Text is { } name
            ? name[(name.IndexOf(':') + 1)..]
            : null;

    private static List<string> Words(string? text) => text is null ? [] : [.. Word.Matches(text).Select(static match => match.Value.ToLowerInvariant())];

    /// <summary>The words of <paramref name="before"/> <paramref name="after"/> no longer says, as many times as it no longer says them — the first few.</summary>
    private static string Missing(List<string> before, List<string> after)
    {
        var said = after.GroupBy(static word => word).ToDictionary(static group => group.Key, static group => group.Count());
        var missing = new List<string>();

        foreach (var word in before)
        {
            if (said.TryGetValue(word, out var left) && left > 0) said[word] = left - 1;
            else missing.Add(word);
        }

        return missing.Count == 0 ? string.Empty : $"{missing.Count} — {string.Join(' ', missing.Take(8))}";
    }

    // ── LibreOffice ─────────────────────────────────────────────────────────

    /// <summary>The documents whose original LibreOffice refused, as its renders record.</summary>
    private static HashSet<string> Refused(string results)
    {
        var refused = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(results)) return refused;

        foreach (var line in File.ReadLines(results))
        {
            using var said = JsonDocument.Parse(line);
            if (said.RootElement.TryGetProperty("status", out var status) && status.GetString() == "error" && said.RootElement.TryGetProperty("id", out var id))
                refused.Add(id.GetString() ?? string.Empty);
        }

        return refused;
    }

    /// <summary>
    /// The settings LibreOffice's profile starts with: no printer a document names is loaded with it. With the default printer left unasked as well
    /// (<c>SAL_DISABLE_DEFAULTPRINTER</c>), LibreOffice lays the text out against no printer at all, so a printer on the network that cannot be
    /// reached — one a document was last printed on, or the machine's own — never has Windows put up its wait for the connection mid-sweep.
    /// </summary>
    private const string Printerless = """
        <?xml version="1.0" encoding="UTF-8"?>
        <oor:items xmlns:oor="http://openoffice.org/2001/registry" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
        <item oor:path="/org.openoffice.Office.Common/Save/Document"><prop oor:name="LoadPrinter" oor:op="fuse"><value>false</value></prop></item>
        </oor:items>
        """;

    /// <summary>
    /// Every edited document opened by LibreOffice — a batch at a time, written out as text in a profile of its own — and the word typed into
    /// it read back: a document it does not open, or opens without the word, has lost something on saving.
    /// </summary>
    private static void Opened(List<Trip> trips, string soffice, string saved, HashSet<string> refused, string into)
    {
        var profile = Directory.CreateDirectory(Path.Combine(into, "profile")).FullName;
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(profile, "user")).FullName, "registrymodifications.xcu"), Printerless);
        var read = Directory.CreateDirectory(Path.Combine(into, "text")).FullName;

        var asked = trips.Where(trip => trip.Edited is not null && !refused.Contains(trip.Id)).ToList();
        foreach (var trip in trips.Where(trip => trip.Edited is not null && refused.Contains(trip.Id))) trip.LibreOffice = "refuses the original";

        foreach (var batch in asked.Chunk(Batch))
        {
            var start = new ProcessStartInfo(soffice) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.Environment["SAL_DISABLE_DEFAULTPRINTER"] = "1";
            foreach (var argument in new[] { $"-env:UserInstallation={new Uri(profile).AbsoluteUri}", "--headless", "--norestore", "--convert-to", "txt:Text (encoded):UTF8", "--outdir", read })
                start.ArgumentList.Add(argument);
            foreach (var trip in batch) start.ArgumentList.Add(trip.Edited!);

            using var process = Process.Start(start)!;
            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromMinutes(10))) process.Kill(entireProcessTree: true);

            foreach (var trip in batch)
            {
                var text = Path.Combine(read, trip.Id + ".txt");
                if (!File.Exists(text))
                {
                    trip.LibreOffice = "not opened";
                    trip.Lose("libreoffice", "LibreOffice did not open the saved document");
                }
                else if (!File.ReadAllText(text).Contains(Typed.Trim(), StringComparison.Ordinal))
                {
                    trip.LibreOffice = "word missing";
                    trip.Lose("libreoffice", "LibreOffice opened the saved document without the word typed into it");
                }
                else
                {
                    trip.LibreOffice = "ok";
                }
            }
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
        foreach (var trip in new[] { "unchanged", "edited", "flat", "libreoffice" })
        {
            var lost = all.Count(each => each.Findings.Exists(found => found.Trip == trip && found.Lost));
            var noted = all.Count(each => each.Findings.Exists(found => found.Trip == trip && !found.Lost));
            text.AppendLine($"  {trip,-12} lost something in {lost}, noted something in {noted}");
        }

        text.AppendLine().AppendLine("== what was found, by kind");
        foreach (var kind in all.SelectMany(static trip => trip.Findings.Select(found => (found.Trip, found.Lost, Kind: Regex.Replace(found.What, @"\d+|[A-Za-z0-9_\-./]+\.(xml|png|jpg|jpeg|svm|wmf|emf|gif|bmp|svg|tif|tiff|bin|odt|ods|odg|odf|odc)", "#"), trip.Id)))
                                .GroupBy(static found => (found.Trip, found.Lost, found.Kind)).OrderByDescending(static group => group.Count()))
            text.AppendLine($"  {kind.Count(),5}  {(kind.Key.Lost ? "LOST " : "noted")}  {kind.Key.Trip}: {kind.Key.Kind}   e.g. {string.Join(", ", kind.Take(4).Select(static found => found.Id))}");

        return text.ToString();
    }
}
