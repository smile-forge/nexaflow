using System;
using System.Collections.Generic;
using System.Linq;

using System.Runtime.CompilerServices;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// What the engine tells the root parser of a source about how it is shown: the language it is read in, the word the content was
/// called by, how long a source is before it is read a stretch at a time, and how far a stretch reads before it looks for
/// somewhere to stop.
/// </summary>
/// <param name="Language">The language the source is read in.</param>
/// <param name="Named">The word the content was called by — a fence's language as written, or empty for content no fence names.</param>
/// <param name="WindowedFrom">How long a source is, in characters, before a language that can read it a stretch at a time does.</param>
/// <param name="StretchLength">How far a stretch is read before it looks for somewhere to stop (<see cref="ContentStretch.SoftMaxLength"/>).</param>
public sealed record SourceReading(ContentLanguage Language, string Named, int WindowedFrom, int StretchLength);

/// <summary>
/// The root parser of one source: it holds the source, reads it, writes every change into it as its language spells it, and reads
/// again only what the change reached (<see cref="ITranspile"/>).
///
/// <para>
/// <strong>The source is the parser's.</strong> The engine loads one for each source it shows and hands it the source; from then on the
/// engine passes the parser's versions through and never writes one itself. Every write — a key typed, a paste, a ribbon command, a
/// page's or an assistant's edit, a step taken back — is a <see cref="ContentChange"/> handed to <see cref="Rewrite"/>, and a source
/// loaded afresh is a parser loaded afresh, reading from nothing.
/// </para>
/// <para>
/// <strong>What it read is its own too</strong> (<see cref="Units"/>): a source long enough, in a language that can, read a stretch at
/// a time and read on as the reader reaches further — and otherwise read whole, as one unit. Read again after a change, every unit
/// the change did not reach is the unit it was.
/// </para>
/// <para>
/// <strong>The caret is the engine's.</strong> The engine says where it stands, and the parser never says where it goes: it writes
/// what it was asked to, spelled as its language spells it, and says what it wrote.
/// </para>
/// <para>
/// A language that spells words the reader means its own way, or that reads its source in its own way, says so by deriving from
/// this; one that does neither is read by this as it stands, with the reading its description gives (<see cref="ContentLanguage"/>).
/// </para>
/// </summary>
public class SourceParser : ITranspile, IWrittenSource
{
    /// <summary>What has been read of the source, or null before anything has.</summary>
    private ContentUnits? _units;

    /// <summary>The parse what is read here is read by — another reads in the background (<see cref="SeparateParse"/>).</summary>
    private Func<ContentStretch, ContentParse>? _parse;

    /// <summary>Whether the source is read a stretch at a time, once that has been decided — null before it is first read.</summary>
    private bool? _stretched;

    /// <summary>The source read whole by a parser of its own, for a picture of all of it at once, once anything asked — kept up with every change.</summary>
    private SourceParser? _allAtOnce;

    /// <summary>The tree <see cref="WholeTree"/> last handed back, and the units and source it was made from.</summary>
    private (ContentUnits Units, ContentDocument Source, ContentNode Tree)? _heldTree;

    /// <summary>A parser of <paramref name="source"/>, shown as <paramref name="reading"/> says; nothing is read until something asks.</summary>
    public SourceParser(ContentDocument source, SourceReading reading)
    {
        this.Source = source;
        this.Shown = reading;
    }

    /// <summary>How the source is shown: its language, the word it was called by, and how long a stretch is.</summary>
    public SourceReading Shown { get; }


    /// <summary>The source as it now stands.</summary>
    public ContentDocument Source { get; private set; }

    /// <summary>
    /// What has been read of the source, a unit at a time: all of it, as one unit, where it is read whole, and where it is read a stretch
    /// at a time as far as anything asked — read from nothing the first time it is asked for.
    /// </summary>
    public ContentUnits Units => _units ??= this.Opened();

    /// <summary>Whether the source is read a stretch at a time (<see cref="ContentStretch"/>) rather than whole.</summary>
    public bool Stretched => _stretched ??= this.Stretches(this.Source);

    /// <summary>How far a stretch of it is read before looking for somewhere to stop: the whole of it, where it is read whole.</summary>
    public int SoftMaxLength => this.Stretched ? this.Shown.StretchLength : int.MaxValue;

    /// <summary>The parse what is read here is read by.</summary>
    private Func<ContentStretch, ContentParse> Parse => _parse ??= this.SeparateParse();

    // ── Writing ─────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public SourceRewrite? Rewrite(ContentChange change, int caret)
    {
        // What reaches past what is written writes nothing: there is nothing there to write over — a delete at the very end, say.
        if (change.Writes.Count == 0 || change.Writes.Any(write => write.Start < 0 || write.End > this.Source.Length)) return null;
        if (this.Spelled(change) is not { } written) return null;

        var before = this.Source;
        var after = before.Apply(written);
        if (ReferenceEquals(after, before)) return null;

        this.Source = after;
        this.ReadAgain(before, written, written.Carried(caret, leansAfter: true));
        this.CountAlong(before, written);
        _allAtOnce?.ReadAlong(before, written, after);

        return new SourceRewrite(written, after.Inverse!, after);
    }

    /// <summary>
    /// <paramref name="change"/> spelled where each of its writes lands: words as the reader means them, written in a body of another
    /// language this source holds, spelled by that language's parser over the body (<see cref="Within"/>) — this parser writes what it
    /// spelled — and every other write as this parser's own language spells it (<see cref="AsSpelled"/>). Null where any of it cannot be
    /// written where it is going at all. A change holding no words as the reader means them is written as it is given.
    /// </summary>
    private ContentChange? Spelled(ContentChange change)
    {
        if (!change.Writes.Any(write => write.Meant)) return change;

        var own = this.Shown.Language;
        if (change.Writes.All(write => !write.Meant || ReferenceEquals(ContentLanguages.WrittenIn(write.Part!) ?? own, own))) return this.AsSpelled(change);

        var writes = new List<ContentWrite>(change.Writes.Count);

        foreach (var write in change.Writes)
        {
            if (!write.Meant)
            {
                writes.Add(write);
                continue;
            }

            var language = ContentLanguages.WrittenIn(write.Part!) ?? own;
            var spelling = ReferenceEquals(language, own) ? this : this.Within(language, write.Part!);
            if (spelling.AsSpelled(new ContentChange([write], change.Caret)) is not { Writes: [var spelled] }) return null;

            writes.Add(spelled);
        }

        return change with { Writes = writes };
    }

    /// <summary>
    /// The parser of the body in <paramref name="language"/> holding <paramref name="part"/>, started over a view of the body's characters as
    /// the parser holding a body starts one: it spells what is written in the body, and what it spelled is written by the parser holding it.
    /// </summary>
    private SourceParser Within(ContentLanguage language, ContentPart part)
    {
        var body = part.Ancestors().LastOrDefault() ?? part;
        var start = Math.Clamp(body.Start, 0, this.Source.Length);
        var view = this.Source.Stretch(start, Math.Clamp(body.Length, 0, this.Source.Length - start));
        var reading = this.Shown with { Language = language, Named = language.Name ?? string.Empty };

        return language.Source?.Invoke(view, reading) ?? new SourceParser(view, reading);
    }

    /// <summary>
    /// <paramref name="change"/> as this language writes it — every write holding words as the reader means them spelled the way the
    /// language spells them — or null where any of it cannot be written where it is going at all. A write that is already source goes as
    /// it stands. A language that spells nothing of its own has nowhere to put words as the reader means them, and refuses them.
    /// </summary>
    protected virtual ContentChange? AsSpelled(ContentChange change) => change.Writes.Any(write => write.Meant) ? null : change;

    /// <summary>
    /// Reads again what <paramref name="written"/> reached, written to <paramref name="before"/> — from each unit a write landed in, the
    /// writes landing in one unit read again together — reading on past the last at least as far as <paramref name="caret"/>, where the
    /// reader now is. A source that became long enough to be read a stretch at a time, or short enough to be read whole, is read afresh
    /// the next time anything asks.
    /// </summary>
    private void ReadAgain(ContentDocument before, ContentChange written, int caret)
    {
        if (_units is not { } units) return;

        if (this.Stretches(this.Source) != this.Stretched)
        {
            (_units, _parse, _stretched, _allAtOnce) = (null, null, null, null);
            return;
        }

        foreach (var (from, to, by, characters) in this.Reached(units, before, written))
        {
            var enough = this.Stretched ? Math.Max(to + by, caret) + this.SoftMaxLength : int.MaxValue;
            (units, _, _) = units.Edited(from, to, by, characters, this.Parse, this.SoftMaxLength, enough, this.Shown.Language.Bounds);
        }

        _units = units;
    }

    /// <summary>
    /// Where <paramref name="written"/> wrote, in what <paramref name="units"/> read of <paramref name="before"/>: the writes landing in one
    /// unit as one stretch, from the first to the end of the last, and how far they moved what follows — each counted in the characters
    /// as every stretch before it left them, and read from those characters.
    /// </summary>
    private IEnumerable<(int From, int To, int By, IContentCharacters Characters)> Reached(ContentUnits units, ContentDocument before, ContentChange written)
    {
        var writes = written.Writes.Count == 1 ? written.Writes : [.. written.Writes.OrderBy(write => write.Start)];
        var (characters, moved, first) = (before, 0, 0);

        while (first < writes.Count)
        {
            // Every write landing in the unit the first of them lands in goes with it.
            var unit = units.IndexAt(writes[first].Start);
            var last = first;
            while (last + 1 < writes.Count && units.IndexAt(writes[last + 1].Start) == unit) last++;

            var by = 0;
            for (var at = first; at <= last; at++) by += writes[at].WrittenLength - writes[at].Length;

            // The characters these writes leave: the source itself, after the last of them.
            characters = last + 1 == writes.Count ? this.Source
                         : characters.Apply(new ContentChange([.. writes.Skip(first).Take(last - first + 1).Select(write => write with { Start = write.Start + moved })], 0));

            yield return (writes[first].Start + moved, writes[last].End + moved, by, characters);

            moved += by;
            first = last + 1;
        }
    }

    // ── Reading ─────────────────────────────────────────────────────────────

    /// <summary>
    /// A parse reading this source as it is read here — another each time it is asked, for a reading of its own somewhere else, such as
    /// the background reading on from what is read here.
    /// </summary>
    public Func<ContentStretch, ContentParse> SeparateParse() => this.Stretched ? this.StretchParse()! : this.WholeParse();

    /// <summary>
    /// A parse reading a whole source as one unit — where the language reads in place, its characters where they are held, and otherwise a
    /// copy of them. As the language's description says, unless the language reads in a way of its own.
    /// </summary>
    protected virtual Func<ContentStretch, ContentParse> WholeParse()
    {
        if (this.Shown.Language.ReadsInPlace is { } inPlace) return inPlace();

        var parse = this.Shown.Language.Parser();
        return stretch => parse(stretch.Window);
    }

    /// <summary>A parse reading the source a stretch at a time, or null for a language only ever read whole.</summary>
    protected virtual Func<ContentStretch, ContentParse>? StretchParse() => this.Shown.Language.Windowed?.Invoke();

    /// <summary>
    /// How a body <paramref name="length"/> characters long, shown as <paramref name="reading"/> says, is read by the source holding it: by a
    /// parser of the body's own language — a stretch at a time, where the body is long enough and its language reads that way, and otherwise
    /// whole — reading again from what a change reached (<see cref="ContentStretch.WrittenSince"/>) as its own source is read again.
    /// </summary>
    public static ContentReader ReaderFor(SourceReading reading, int length)
    {
        var language = reading.Language;
        var parser = language.Source?.Invoke(ContentDocument.Empty, reading) ?? new SourceParser(ContentDocument.Empty, reading);
        var stretched = length >= reading.WindowedFrom && language.Windowed is not null;

        return new ContentReader(stretched ? parser.StretchParse()! : parser.WholeParse(), stretched ? reading.StretchLength : int.MaxValue,
                                 language.Bounds, language.Syntax);
    }

    /// <summary>Whether <paramref name="source"/> is long enough, in a language that can, to be read a stretch at a time.</summary>
    private bool Stretches(ContentDocument source) => source.Length >= this.Shown.WindowedFrom && this.Shown.Language.Windowed is not null;

    /// <summary>The source read from nothing: whole, as one unit, or its first stretch — and, in a language read from any line start, the rest skipped.</summary>
    private ContentUnits Opened()
    {
        var syntax = ContentEngine.SyntaxFor(this.Shown.Language, this.Source);

        if (!this.Stretched) return new ContentUnits(this.Shown.Named).WithSyntax(syntax).ReadOn(this.Parse, this.Source, int.MaxValue);

        var first = ContentUnit.Read(this.Parse, this.Source, 0, this.SoftMaxLength, null);
        var named = (first.Tree as BlockNode)?.Language ?? this.Shown.Named;

        return this.Shown.Language.ReadsFromLineStarts
            ? ContentUnits.Skipping(named, first, this.Source.Length, syntax)
            : new ContentUnits(named).WithSyntax(syntax).Added(first);
    }

    /// <summary>
    /// A parser of its own over the source as it stands here, reading what this one has read: a move shown before it is let go is written
    /// through one, and letting it go makes that one the source's parser; let go of instead, it is forgotten, and nothing here moved.
    /// </summary>
    public SourceParser Forked()
    {
        var fork = (SourceParser)this.MemberwiseClone();
        fork._allAtOnce = _allAtOnce?.Forked();

        return fork;
    }

    /// <summary>
    /// The source read whole, as one unit however long it is — what a picture of all of it laid at once reads — kept up with every change
    /// written here: this parser itself where it reads the source whole, and otherwise one of its own, made the first time it is asked for.
    /// </summary>
    public SourceParser AllAtOnce
    {
        get
        {
            if (!this.Stretched) return this;
            if (_allAtOnce is { } read) return read;

            var reading = this.Shown with { WindowedFrom = int.MaxValue };
            return _allAtOnce = this.Shown.Language.Source?.Invoke(this.Source, reading) ?? new SourceParser(this.Source, reading);
        }
    }

    /// <summary>
    /// The whole source as one tree, as this parser holds it: every unit read, as it was read, and every stretch not read yet as the characters it
    /// stands for — so printing any stretch of it prints the source, and answering asks for nothing to be read, here or by a reading of it whole.
    /// The same tree is handed back until what is held changes.
    /// </summary>
    public ContentNode WholeTree()
    {
        var units = this.Units;
        if (_heldTree is { } held && ReferenceEquals(held.Units, units) && ReferenceEquals(held.Source, this.Source)) return held.Tree;

        var tree = units.Tree(this.Source);
        _heldTree = (units, this.Source, tree);
        return tree;
    }

    /// <summary>Whether <paramref name="parser"/> reads what this one holds: this one, or its reading of all of it at once.</summary>
    public bool Keeps(SourceParser parser) => ReferenceEquals(parser, this) || ReferenceEquals(parser, _allAtOnce);

    /// <summary>
    /// Follows this parser's source on to <paramref name="source"/>, written to <paramref name="before"/> by <paramref name="written"/>: for its
    /// reading of all of it at once, which reads again what the change reached as this one does.
    /// </summary>
    private void ReadAlong(ContentDocument before, ContentChange written, ContentDocument source)
    {
        this.Source = source;
        this.ReadAgain(before, written, 0);
    }

    /// <summary>
    /// Takes <paramref name="written"/> as the source from now on, reading again only what differs from what is held: the change it was made by,
    /// where it was made from what is held, and otherwise the stretch between the first character that differs and the last — so a copy of the
    /// source with a word changed in it reads again around the word, as a change written here would.
    /// </summary>
    public void Adopted(ContentDocument written)
    {
        if (ReferenceEquals(written, this.Source)) return;

        // The same characters, held over what they were saved to: the same version of the source.
        if (written.Version == this.Source.Version)
        {
            this.Source = written;
            _allAtOnce?.Adopted(written);
            return;
        }

        var (change, _) = written.ChangesFrom(this.Source);
        var before = this.Source;

        this.Source = written;
        this.ReadAgain(before, change, 0);
        this.CountAlong(before, change);
        _allAtOnce?.ReadAlong(before, change, written);
    }

    /// <summary>Reads on, a stretch, from where reading stopped.</summary>
    public void ReadOn() => _units = this.Units.ReadOn(this.Parse, this.Source, this.SoftMaxLength);

    /// <summary>Reads into the stretch skipped at <paramref name="index"/>, from the line <paramref name="place"/> stands on — <paramref name="most"/> units at most.</summary>
    public void ReadInto(int index, int place, int most) => _units = this.Units.ReadInto(index, place, this.Parse, this.Source, this.SoftMaxLength, most);

    /// <summary>Reads every stretch a reading that skips skipped.</summary>
    public void ReadSkipped() => _units = this.Units.ReadAllSkipped(this.Parse, this.Source, this.SoftMaxLength);

    /// <summary>
    /// Says the source is now <paramref name="source"/>, read by another into <paramref name="units"/> — a stretch at a time where
    /// <paramref name="stretched"/> says — for a parser over a body its holder reads.
    /// </summary>
    private protected void Held(ContentDocument source, ContentUnits units, bool stretched) =>
        (this.Source, _units, _stretched, _allAtOnce) = (source, units, stretched, null);

    /// <summary>Lets go of the unit read at <paramref name="index"/>, of a reading that skips: it stands skipped again.</summary>
    public void LetGo(int index) => _units = this.Units.LetGo(index);

    /// <summary>
    /// Takes in <paramref name="unit"/>, read elsewhere from <paramref name="start"/> of this version of the source, where reading here
    /// stopped there — false where it did not, and the unit is not taken.
    /// </summary>
    public bool Took(int start, ContentUnit unit)
    {
        if (start != this.Units.Reached || this.Units.Done) return false;

        _units = this.Units.Added(unit);
        return true;
    }

    /// <summary>Keeps <paramref name="body"/>, read in another language, with the holder starting at <paramref name="at"/>.</summary>
    public void Hold(int at, ContentBody body) => _units = this.Units.Holding(at, body);

    /// <summary>
    /// The body held by the holder starting at <paramref name="at"/>, written in <paramref name="named"/>, read by <paramref name="reader"/>
    /// and kept with its holder — or null where nothing there holds one.
    /// </summary>
    public ContentBody? HeldBody(int at, string named, ContentReader reader)
    {
        if (this.Units.Reading(at, named, reader, this.Source) is not var (units, body)) return null;

        _units = units;
        return body;
    }

    /// <summary>Each body's own characters, by the reading of it: made the first time the body is laid, and kept as long as the reading is.</summary>
    private readonly ConditionalWeakTable<ContentBody, ContentDocument> _bodyCharacters = new();

    /// <summary>The parser of each body read a stretch at a time, kept against the body through every version of it (<see cref="ContentBody.Continuity"/>).</summary>
    private readonly ConditionalWeakTable<object, HeldParser> _bodyParsers = new();

    /// <summary>
    /// The characters of <paramref name="body"/>, a body this source holds that <paramref name="reading"/> reads — its own, as many as it has —
    /// as a document of their own: what is laid of it, and what its parser reads. Content a binding supplied, written nowhere in the source, is
    /// the characters it prints. Made once for each reading.
    /// </summary>
    internal ContentDocument BodyCharacters(ContentBody reading, ContentPart body) =>
        _bodyCharacters.GetValue(reading, _ => body.Supplied ? ContentDocument.Of(body.Node.Print()[..ContentNested.Own(body).Length])
                                                             : this.Source.Stretch(body.Start, ContentNested.Own(body).Length));

    /// <summary>Where <paramref name="body"/>'s own characters stand in this source: past the marks of every container they are written in, at every level up.</summary>
    internal ContentSpace BodySpace(ContentPart body) =>
        body.Supplied ? ContentSpace.Of(ContentDocument.Of(body.Node.Print()), 0, body.Node) : ContentSpace.Of(this.Source, body.Start, body.Node);

    /// <summary>
    /// The parser of <paramref name="body"/>, in <paramref name="language"/>, read as <paramref name="reading"/> says: made by this parser — the one
    /// holding the source the body is written in — the first time the body is read a stretch at a time, kept through every version of the body,
    /// and told what it now reads whenever its reading changes. Nothing writes to it: what is written in the body is written here.
    /// </summary>
    internal HeldParser BodyParser(ContentBody reading, ContentLanguage language, string named, ContentPart body)
    {
        var characters = this.BodyCharacters(reading, body);

        if (!_bodyParsers.TryGetValue(reading.Continuity, out var parser) || !ReferenceEquals(parser.Shown.Language, language))
        {
            parser = new HeldParser(characters, language, named, reading.Reader, reading.Units);
            _bodyParsers.AddOrUpdate(reading.Continuity, parser);
        }
        else if (!ReferenceEquals(parser.Units, reading.Units))
        {
            parser.Became(characters, reading.Units);
        }

        return parser;
    }

    // ── What it says of itself ──────────────────────────────────────────────

    /// <summary>
    /// What the source comes to, as its language counts it, with the caret at <paramref name="caret"/> — what an editor's footer shows: the
    /// characters and lines of it, unless the language counts something of its own.
    /// </summary>
    public virtual SourceStats Stats(int caret) => SourceStats.OfCharacters(this.Source, caret);

    // ── What is written, asked ──────────────────────────────────────────────

    /// <summary>How long what is written is: the bound a caret, a pick or a write stands within.</summary>
    public int LengthWritten => this.Source.Length;

    /// <summary>How many lines are written: one more than the line breaks, so nothing written is one line.</summary>
    public int LinesWritten => this.Source.LineCount;

    /// <summary>The line, counting from nought, holding <paramref name="offset"/>.</summary>
    public int LineOfWritten(int offset) => this.Source.LineOf(Math.Clamp(offset, 0, this.Source.Length));

    /// <summary>Where line <paramref name="line"/>, counting from nought, starts.</summary>
    public int LineWrittenAt(int line) => this.Source.OffsetOf(line);

    /// <summary>Where the line holding <paramref name="offset"/> starts, and where it ends before its line ending.</summary>
    public (int Start, int End) LineAroundWritten(int offset) => this.Source.LineAt(Math.Clamp(offset, 0, this.Source.Length));

    /// <summary>What is written from <paramref name="start"/> for <paramref name="length"/> — what a copy, or something picked out, carries.</summary>
    public string WrittenBetween(int start, int length)
    {
        var from = Math.Clamp(start, 0, this.Source.Length);
        return this.Source.Slice(from, Math.Clamp(length, 0, this.Source.Length - from));
    }

    /// <summary>All that is written — what a copy of everything carries.</summary>
    public string AllWritten() => this.Source.ToString();

    /// <summary>What a block of columns picks out, a line of it a line, as what is written ends its lines.</summary>
    public string ColumnsWritten(ColumnRanges block) => ColumnSelection.Text(this.Source, block);

    /// <inheritdoc/>
    public int WordEdgeWritten(int at, bool forward) => ContentWordEdges.Next(this.Source, at, forward);

    /// <inheritdoc/>
    public object VersionWritten => this.Source;

    /// <inheritdoc/>
    public virtual IReadOnlyList<(int Start, int Length)> FoundWritten(Func<string, IReadOnlyList<(int Index, int Length)>> occurrences) =>
        MarkdownFind.Every(this.Source.ToString(), occurrences);

    /// <inheritdoc/>
    public List<(int Start, int Length)> FoundOnLines(Func<string, IReadOnlyList<(int Index, int Length)>> occurrences) =>
        ContentSearch.Lines(this.Source, occurrences);

    /// <inheritdoc/>
    public List<(int Start, int Length)> FoundAgain(object version, IReadOnlyList<(int Start, int Length)> found,
                                                    Func<string, IReadOnlyList<(int Index, int Length)>> occurrences) =>
        version is ContentDocument before ? ContentSearch.Again(before, this.Source, found, occurrences) : ContentSearch.Lines(this.Source, occurrences);

    /// <inheritdoc/>
    public ContentChange? ChangeWrittenSince(object version) => version is ContentDocument before ? ContentDocument.Between(before, this.Source) : null;

    /// <inheritdoc/>
    public int CarriedSince(object version, int offset)
    {
        if (version is not ContentDocument before || ContentDocument.Between(before, this.Source) is not { } change) return offset;
        if (!change.Writes.Any(write => write.Start <= offset && offset < write.End)) return change.Carried(offset);

        var writes = change.Writes.Select(write => write.Start <= offset && offset < write.End ? Narrowed(write, before) : write).ToList();
        return new ContentChange(writes, change.Caret).Carried(offset);
    }

    /// <summary><paramref name="write"/> over <paramref name="before"/> without what it writes again as it was, at either end.</summary>
    private static ContentWrite Narrowed(ContentWrite write, ContentDocument before)
    {
        var (was, text) = (before.Slice(write.Start, write.Length), write.Text);
        var start = was.AsSpan().CommonPrefixLength(text);
        var room = Math.Min(was.Length, text.Length) - start;

        var same = 0;
        while (same < room && was[was.Length - 1 - same] == text[text.Length - 1 - same]) same++;

        return new ContentWrite(write.Start + start, write.Length - start - same, text[start..(text.Length - same)]);
    }

    /// <summary>
    /// A parser of <paramref name="source"/> read as plain text, read only when something asks — what is written in a document nothing shows,
    /// asked as a view of it asks the parser of what shows it.
    /// </summary>
    public static SourceParser Plain(ContentDocument source) =>
        new(source, new SourceReading(Languages.Shipped.Text, string.Empty, int.MaxValue, int.MaxValue));

    /// <summary>
    /// Told that <paramref name="change"/> wrote <paramref name="before"/> into the source this now holds — for what a parser carries through each
    /// change, such as what it counts (<see cref="Stats"/>).
    /// </summary>
    protected virtual void CountAlong(ContentDocument before, ContentChange change)
    {
    }
}

/// <summary>
/// A parser over the characters of a body another reading holds — a view the holder's parser starts and keeps reading, and the only
/// way into the body. Nothing is written to it: the parser holding it writes, and reads the body again from what it wrote.
/// </summary>
internal sealed class HeldParser : SourceParser
{
    private readonly ContentReader _reader;

    /// <summary>
    /// A parser over <paramref name="characters"/>, the body's own in <paramref name="language"/>, read by <paramref name="reader"/> into
    /// <paramref name="units"/> — a stretch at a time exactly where the reader reads one, which is the holder's to decide.
    /// </summary>
    public HeldParser(ContentDocument characters, ContentLanguage language, string named, ContentReader reader, ContentUnits units)
        : base(characters, new SourceReading(language, named, reader.SoftMaxLength, reader.SoftMaxLength))
    {
        _reader = reader;
        this.Became(characters, units);
    }

    /// <summary>Says the body's characters are now <paramref name="characters"/>, read by its holder into <paramref name="units"/>.</summary>
    public void Became(ContentDocument characters, ContentUnits units) => this.Held(characters, units, _reader.SoftMaxLength != int.MaxValue);

    protected override ContentChange? AsSpelled(ContentChange change) => null;

    protected override Func<ContentStretch, ContentParse> WholeParse() => _reader.Parse;

    protected override Func<ContentStretch, ContentParse>? StretchParse() => _reader.Parse;
}
