using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;


using System.Reflection;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Prose;
using Nexaflow.Localization;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;

using System.Runtime.CompilerServices;

using Nexaflow.Markdown.Engine.Stages;
using Nexaflow.Markdown.Engine.WordCloud.Stages;
using System.Threading;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// What turns content into a layout, and the only thing that does: the language it is written in parses it, whatever it holds
/// written in another language is parsed by that language, the parse is worked over by the language's stages, and the
/// language's builder lays it out.
///
/// <para>
/// <strong>Every step is the engine's, and each happens once.</strong> A language describes its parser, its stages and its
/// builder and calls none of them (<see cref="ContentLanguage"/>). A builder parses nothing: where it meets content in
/// another language it asks <see cref="Nesting"/> — the engine — to lay that out at the room it is giving it, and sets
/// down what comes back.
/// </para>
/// <para>
/// <strong>What another language wrote is parsed before anything is worked over.</strong> Each piece is read by its own
/// parser and put in the body of the node holding it (<see cref="ContentNested"/>), and so on down, until nothing is left
/// unparsed — so the tree a builder is handed holds every language it contains. Each language's stages see only their own
/// language's nodes: the characters of a piece in another language are what they work over, and the piece's tree goes back
/// in once they are done, where it was written.
/// </para>
/// <para>
/// One per showing of some content, because what it keeps is that content's: the parse of a document read again as it is
/// written, the blocks that read as they did last time, and what was read of every piece in another language, so a keystroke
/// in a paragraph does not read the diagram under it again.
/// </para>
/// </summary>
public sealed partial class ContentEngine
{
    /// <summary>An engine for content something shows, made by whatever shows it.</summary>
    /// <param name="medium">What the content is shaped, measured, inked and pictured in — whatever shows it says, so nothing here names a toolkit.</param>
    /// <param name="style">The look content is laid out in until it is shown in another (<see cref="Show"/>), and what it is read in.</param>
    /// <param name="language">
    /// The name of the language the content is written in (<see cref="WrittenIn"/>) — <see cref="ContentLanguages.MarkdownLanguage"/> for a
    /// markdown document. Nothing is read without one: a null or blank name throws.
    /// </param>
    /// <param name="uiThread">
    /// The thread whatever shows the content runs on, as its toolkit posts work there: what a slower reading, a longer document or bound
    /// content says on a thread of its own is followed up there, never in the middle of what runs there now.
    /// </param>
    public ContentEngine(ILayoutMedium medium, LayoutStyle style, string language, SynchronizationContext uiThread)
        : this(medium, style, language)
    {
        _home = uiThread ?? throw new ArgumentNullException(nameof(uiThread));
    }

    /// <summary>
    /// An engine for content read or laid once where nothing shows it (<see cref="OffScreen"/>): with no thread to follow anything up on, what
    /// a slower reading or a longer document says after the fact waits until it is asked for. <paramref name="language"/> is as for the engine
    /// something shows: a null or blank name throws.
    /// </summary>
    internal ContentEngine(ILayoutMedium medium, LayoutStyle style, string language, ContentInputs? inputs = null)
    {
        _named = PipelineName(language);
        _medium = medium;
        _style = style;
        _inputs = inputs ?? ContentInputs.None;
        _laid = Laid.Nothing(medium);
        PaperStyle = style;
    }
    /// <summary>What a piece of content read to: its language's tree, a block in that language.</summary>
    private sealed record Parsed(ContentLanguage Language, string Named, ContentDocument Document, ContentNode Tree);

    private readonly WithUnchanged _unchanged = new();

    /// <summary>Whether the engine was told that nothing laid is to be set down again as it was, since it last laid anything.</summary>
    private bool _unkept;

    /// <summary>
    /// The places the links of the content being shown can name, as its stages found them (<see cref="LinkTargets"/>) — and, for a
    /// long document laid a stretch at a time, as working all of it over found them past what is laid.
    /// </summary>
    private readonly LinkTargets _targets = new();

    /// <summary>The parse each language keeps for the content asked for, and the one for what is written inside it.</summary>
    private readonly Dictionary<ContentLanguage, Func<string, ContentParse>> _parses = [];
    /// <summary>
    /// What the reader has opened and chosen in each diagram, in the order the diagrams are written — kept for as long as the
    /// engine is, so it outlives every reading of the content an edit or a press causes.
    /// </summary>
    private readonly DiagramViewStates _opened = new();

    /// <summary>What the reader has opened in the content itself, where it is a diagram rather than a document holding some.</summary>
    private DiagramViewState? _top;

    /// <summary>For each style laid in and what the reader opened, by what was opened, that style with it — see <see cref="OpenedIn"/>.</summary>
    private readonly ConditionalWeakTable<Dictionary<string, bool>, StrongBox<(LayoutStyle From, LayoutStyle Opened)>> _openedStyles = new();

    /// <summary>
    /// Which of a markdown document's sections the reader has folded away, by the name each heading answers to — kept for as long
    /// as the engine is, so a section stays folded through every edit and every reading, and handed to the document's builder the
    /// way a diagram's openings are handed to its own.
    /// </summary>
    private readonly DiagramViewState _sections = new();

    private ContentInputs _inputs;

    /// <summary>
    /// <paramref name="source"/> laid out once, in the language the engine reads, the reader standing at <paramref name="state"/> — at its end
    /// where nothing says — for a picture or a printed page: nothing written and nothing kept for a next time.
    /// </summary>
    public Laid Lay(ContentDocument source, LayoutStyle style, double room, bool readOnly, EditState? state = null)
    {
        return this.LayWhole(_named, state ?? new EditState(source.Length), style, room, readOnly, this.Rooted(Language(_named), _named, source));
    }

    /// <summary>What <paramref name="parser"/> reads, laid whole as <paramref name="state"/> stands in it.</summary>
    private Laid LayWhole(string? named, EditState state, LayoutStyle style, double room, bool readOnly, SourceParser parser)
    {
        var language = Language(named);
        var whole = _shown = ReadAgain(language, parser);

        return LaidFrom(language, named, whole, state, style, room, readOnly, new KeptInContent(whole), static tops => [.. Enumerable.Range(0, tops.Length - 1)]);
    }

    /// <summary>
    /// What <paramref name="window"/> has read, laid out: every unit standing on the page at a height (<see cref="Placed"/>), and the units
    /// <paramref name="wanted"/> picks out at those places worked over and laid on their own where what they were worked over and laid
    /// with no longer stands (<see cref="Stage"/>, <see cref="Composed"/>), what every unit read says brought into the outline, and what
    /// the reader folded away of it worked out — the whole put together as one layout.
    /// </summary>
    private Laid LaidFrom(ContentLanguage language, string? named, ContentWindow window, EditState state, LayoutStyle style, double room,
                          bool readOnly, Keeping holding, Func<double[], IReadOnlyCollection<int>> wanted) =>
        this.Laying(window, language, this.ShowingFor(language, named, window, state.Raw, style, readOnly), room, readOnly, holding,
                    LayoutStanding.Alone, wanted, window.Units.Done ? 0 : window.Parser.LengthWritten - window.Units.Reached);

    /// <summary>
    /// What <paramref name="window"/> has read, taken in to be worked over (<see cref="Listing"/>) with what the reader opened in each diagram, or in
    /// the content itself where it is a diagram — and the showing its units are worked over and laid for.
    /// </summary>
    private ContentShowing ShowingFor(ContentLanguage language, string? named, ContentWindow window, RawZone? raw, LayoutStyle style, bool readOnly)
    {
        Listing(window);

        Views(window, language);
        if (_top is { } opened) style = this.OpenedIn(style, opened);

        return Showing(named ?? string.Empty, style, !readOnly, raw, 0) with
        {
            Unchanged = _unchanged,
            Targets = window.Targets,
            Syntax = window.LaidSyntax is { } syntax ? (syntax, 0) : null,
            WrapsLines = _wrapsLines,
        };
    }

    /// <summary>
    /// <paramref name="style"/> with what the reader opened (<paramref name="opened"/>) — in the content itself, or in a diagram or body it
    /// holds — the same style while both stand, since what is kept by the style it was laid in (a unit's height, said once) is kept only
    /// while that is the same style.
    /// </summary>
    private LayoutStyle OpenedIn(LayoutStyle style, DiagramViewState opened)
    {
        var kept = _openedStyles.GetValue(opened.Expansion, static _ => new StrongBox<(LayoutStyle From, LayoutStyle Opened)>());
        if (ReferenceEquals(kept.Value.From, style)) return kept.Value.Opened;

        kept.Value = (style, style with { Expansion = opened.Expansion });

        return kept.Value.Opened;
    }



    /// <summary>Whether a reader reads the content as what is drawn rather than as its source (<see cref="IContentLanguage.ReadsAsDrawn"/>).</summary>
    internal bool ReadsAsDrawn => Language(_named).Editing.ReadsAsDrawn;

    /// <summary>
    /// <paramref name="source"/> read and worked over as the language the engine reads works it over — with nothing laid out, for whatever
    /// wants to know what content says rather than to draw it.
    /// </summary>
    public ContentReading Read(string source, bool writing = false) => ReadAs(_named, source, writing);

    /// <summary><paramref name="source"/> read and worked over as the language the pipeline calls <paramref name="named"/> works it over.</summary>
    private ContentReading ReadAs(string? named, string source, bool writing = false)
    {
        var top = Parse(Language(named), named, ContentDocument.Of(source));

        return ContentReading.Of(Staged(top, Showing(named ?? string.Empty, _style, writing, null, 0)), 0, top.Document);
    }

    /// <summary>
    /// What is wrong with <paramref name="source"/>, written in the language the engine reads, read and worked over as <see cref="Read"/>
    /// reads it — and what is written inside it in another language read the same way by that language, all the way down. Every trouble is
    /// said; a word no language reads is wrong in itself.
    /// </summary>
    public IReadOnlyList<string> Troubles(string source) => TroublesIn(_named, source);

    /// <summary>What is wrong with <paramref name="source"/> written in the language the pipeline calls <paramref name="named"/>, as <see cref="Troubles"/> says it.</summary>
    private IReadOnlyList<string> TroublesIn(string? named, string source)
    {
        if (named is not null && !ContentLanguages.Reads(named)) return [$"'{named}' is not a language Nexaflow reads."];

        var read = ReadAs(named, source).Root;

        return
        [
            .. read.SelfAndDescendants().Select(part => part.Node.Trouble).OfType<string>(),
            .. read.SelfAndDescendants()
                   .Where(part => ContentNested.Language(part) is not null)
                   .SelectMany(part => part.Children.Where(child => child.Kind == Kinds.Nested)
                                                    .SelectMany(nested => TroublesIn(ContentNested.Language(part)!, nested.Text))),
        ];
    }

    /// <summary>
    /// Forgets what was laid, so the next layout works over and lays everything again — for content shown against something else.
    /// </summary>
    public void Forget()
    {
        _unchanged.Forget();
        _unkept = true;
        _forgotten++;
    }

    /// <summary>
    /// What the host now says about the content (<see cref="ContentInputs"/>). Nothing laid by what it said before is set down again
    /// as it was.
    /// </summary>
    private void Heard(ContentInputs inputs)
    {
        if (_inputs == inputs) return;

        if (_inputs.Data != inputs.Data) Unbind();

        _inputs = inputs;
        Forget();
    }

    /// <summary>Forgets what the reader opened and chose in every diagram, so each is drawn — and, where it is laid, laid again — as its source says.</summary>
    public void CloseDiagrams()
    {
        _opened.Clear();
        Refresh();
    }

    /// <summary>What language content called <paramref name="named"/> is written in: markdown where nothing names one, and plain code where nothing reads what does.</summary>
    internal static ContentLanguage Language(string? named) =>
        named is null ? ContentLanguages.Markdown : ContentLanguages.For(named) ?? ContentLanguages.Code;

    /// <summary>
    /// What the pipeline calls the language named <paramref name="language"/>: markdown is no name at all there — a document, whose blocks each
    /// name their own language — and every other language its own name. A null or blank name throws: content is never read in a language
    /// nobody named.
    /// </summary>
    private static string? PipelineName(string language)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(language);

        var named = language.Trim();
        return string.Equals(named, ContentLanguages.MarkdownLanguage, StringComparison.OrdinalIgnoreCase) ? null : named;
    }

    /// <summary>The language the content is written in, as the engine reads it.</summary>
    internal ContentLanguage LanguageRead => Language(_named);

    /// <summary>
    /// Whether the content is a markdown document: read as its blocks, each in the language it names — so a press finds the block it lands in, a
    /// copy carries a block's body in that block's language, reading starts at the top, and an edit's language is the block's. Content in any
    /// other language is read by that language, a unit at a time, and what it holds in other languages is read by each of those where it is nested.
    /// </summary>
    private bool WrittenInMarkdown => _named is null;

    /// <summary>
    /// The content asked for, parsed whole by its language — and nothing written in another language in it, which is read when a
    /// builder asks for it. A parse reads one string, so a document held as a rope is made one here: content laid whole costs what
    /// it holds to read anyway.
    /// </summary>
    private Parsed Parse(ContentLanguage language, string? named, ContentDocument document)
    {
        if (!_parses.TryGetValue(language, out var parse)) _parses[language] = parse = language.Parser();

        return new Parsed(language, named ?? string.Empty, document, parse(document.ToString()).Tree);
    }

    private ContentShowing Showing(string named, LayoutStyle style, bool writing, RawZone? shown, int at) =>
        new(named, style, writing, shown, at, _inputs) { Reads = ContentLanguages.Reads };

    /// <summary>
    /// The builder <paramref name="language"/> is laid out by, made for this showing — here, and nowhere else. A language only names
    /// its builder, and every builder is made from the same six things: what was read, what is being written, what it is drawn in,
    /// whether it is only looked at, what it is laid out in, and what hosts it.
    /// </summary>
    private ContentBuilder Builder(ContentLanguage language, ContentReading reading, ContentShowing showing, LayoutStanding standing,
                                   Keeping holding, Func<ContentPart, LayoutFold>? folds = null, LayoutReach? reach = null)
    {
        var readOnly = !(language.Writable && showing.Writing);

        return Makers.GetOrAdd(language.Builder, Maker)(
            reading, new EditState(reading.Document.Length, Raw: showing.Shown), showing.Style, readOnly, _medium,
            Hosting(showing, standing, writing: !readOnly, holding, folds) with { Reach = reach, WrapsLines = showing.WrapsLines, Mode = this.ModeOf(language, readOnly) });
    }

    /// <summary>
    /// Which way of writing the reader went into last (<see cref="LayoutVerbs.Enter"/>) — null until they go into one, when each language is
    /// written in the first of its ways. The reader's, as what is folded is, kept for as long as the engine shows the content.
    /// </summary>
    private string? _mode;

    /// <summary>
    /// Which way <paramref name="language"/> is written in, as its builder is told (<see cref="LayoutHost.Mode"/>): none where it is only read —
    /// on paper among it — or is written in one way only; the way the reader went into where it is one of its own, else its first.
    /// </summary>
    private string? ModeOf(ContentLanguage language, bool readOnly) =>
        readOnly || language.Modes.Count == 0 ? null
        : _mode is { } entered && language.Modes.Contains(entered) ? entered
        : language.Modes[0];

    /// <summary>Which way of writing the content's own language is written in now — null where it is written in one way only.</summary>
    internal string? Mode => _named is null ? null : ModeOf(Language(_named), _readOnly);

    /// <summary>
    /// What hosts content laid for <paramref name="showing"/>: where it stands, the engine laying out whatever it holds in another
    /// language — found in <paramref name="holding"/>, shown as written where this showing is, and written in where it is — and what the
    /// stages found its parts to name.
    /// </summary>
    private LayoutHost Hosting(ContentShowing showing, LayoutStanding standing, bool writing, Keeping holding,
                               Func<ContentPart, LayoutFold>? folds = null)
    {
        var host = new LayoutHost(standing, (holder, room, asked, writtenIn) => Nested(holder, room, asked, writtenIn, showing.Style, showing.Shown, writing, holding))
        {
            Pictures = part => this.Pictured(part, showing.Style.TextSize),
            Links = Linked,
            ShownBefore = ShownBefore,
            BoxedAsWritten = static holder => ContentNested.Language(holder) is { } named && ContentLanguages.For(named) is { BoxedAsWritten: true },
            SlideOf = holder => SlideOf(holding, holder),
            Slid = Slid,
            Memory = showing.Memory,
        };

        return folds is null ? host : host with { Folds = folds, FoldsReach = this.FoldsReaching };
    }

    /// <summary>
    /// The picture a part was found to name — an image, a diagram node's, a cloud's mask — as the medium draws it; or, for one written into the
    /// source as its bytes, what the medium decodes them to at the size asked for, measured in <paramref name="textSize"/>.
    /// </summary>
    private LayoutPicture? Pictured(ContentPart part, double textSize) =>
        WithImages.Of(part) ?? WithDiagramPictures.Of(part) ?? part.Node.HeldAs(WithPictures.Picture) as LayoutPicture
        ?? (Embedded(part) is { } written ? _medium.Decoded(written, textSize) : null);

    /// <summary>The picture an image holds as its own bytes, written into the source — or null, for one only named.</summary>
    private static EmbeddedPicture? Embedded(ContentPart part) =>
        part.Node.Kind == MarkdownKinds.Image ? part.Node.Children.Select(child => child.Held).OfType<EmbeddedPicture>().FirstOrDefault() : null;

    /// <summary>How the host wants a link to look, as its stage settled it, in the medium's inks.</summary>
    private LayoutLinkLook? Linked(ContentPart part) =>
        WithLinks.Of(part) is { } look ? _looks.GetValue(look, this.Look) : null;

    /// <summary>Each look a host gave, said in the medium's terms once.</summary>
    private readonly ConditionalWeakTable<LinkLook, LayoutLinkLook> _looks = new();

    private LayoutLinkLook Look(LinkLook look) =>
        new(look.Ink is { } ink ? _medium.Ink(ink) : null, look.Underline, look.Before, look.After, look.Says)
        {
            MarkFont = look.MarkFont,
        };

    /// <summary>
    /// <paramref name="source"/> laid out as content nothing could read: shown as it is written, with <paramref name="why"/>
    /// said beneath it. The stopgap the pipeline's promise rests on.
    ///
    /// <para>
    /// Made through <see cref="Maker"/> like any other builder, and deliberately not through <see cref="ContentLanguages"/>:
    /// a language whose builder is not one is among the things that land here, so this must not need the table to be right.
    /// </para>
    /// </summary>
    /// <param name="at">Where <paramref name="source"/> begins in the document holding it, so what is said of it is said where it is.</param>
    private Laid Unreadable(string source, int at, string why, LayoutStyle style, bool readOnly, double room) =>
        Makers.GetOrAdd(typeof(UnreadBuilder), Maker)(
            ContentReading.Of(ContentNode.Shown(source, why), at, ContentDocument.Of(source)), new EditState(source.Length), style, readOnly, _medium,
            new LayoutHost(LayoutStanding.Alone, static (_, _, _, _) => null)).Lay(room);

    /// <summary>Makes a builder from the six things every builder is made from.</summary>
    private delegate ContentBuilder Make(ContentReading reading, EditState state, LayoutStyle style, bool isReadOnly,
                                                 ILayoutMedium medium, LayoutHost host);

    /// <summary>What makes each builder a language names, found once.</summary>
    private static readonly ConcurrentDictionary<Type, Make> Makers = new();

    /// <summary>
    /// What makes a <paramref name="builder"/>: its one constructor, taking the six things every builder is made from, called through an invoker
    /// .NET makes for it — no expression tree compiled, so laying content out loads no compiler of them.
    /// </summary>
    private static Make Maker(Type builder)
    {
        Type[] shape = [typeof(ContentReading), typeof(EditState), typeof(LayoutStyle), typeof(bool), typeof(ILayoutMedium), typeof(LayoutHost)];

        if (builder.IsAbstract || !typeof(ContentBuilder).IsAssignableFrom(builder)
            || builder.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, shape) is not { } made)
            throw new InvalidOperationException(
                $"{builder.FullName} is not a builder made from ({string.Join(", ", shape.Select(type => type.Name))}).");

        var invoker = ConstructorInvoker.Create(made);

        return (reading, state, style, isReadOnly, medium, host) =>
            (ContentBuilder)invoker.Invoke([reading, state, style, isReadOnly, medium, host]);
    }

    /// <summary>
    /// A read worked over by its language's stages. What is written in another language in it is its characters, which no stage
    /// reads: that language's stages work it over when a builder asks for it.
    /// </summary>
    private ContentNode Staged(Parsed read, ContentShowing showing)
    {
        var tree = Bound(read.Language, read.Tree);
        var stages = read.Language.Stages(tree, showing).OfType<IAstStage>()
                         .Select(stage => stage is ISlowStage slow ? Staging(read.Language, read.Document, slow) : stage)
                         .ToList();

        return stages.Count == 0 ? tree : new AstPipeline(stages).Run(tree);
    }

    /// <summary>
    /// What the reader has opened in the diagram <paramref name="holder"/> holds — or in the content itself, where
    /// <paramref name="holder"/> is the whole of it and it is a diagram — or null where nothing says.
    /// </summary>
    public DiagramViewState? Opened(ContentPart holder) =>
        holder.Parent is null ? _top
        : holder.Part(Roles.Body) is { } body ? Diagram(body.Start) : null;

    /// <summary>
    /// What <paramref name="holder"/> holds in another language, read by that language, worked over and laid out at
    /// <paramref name="room"/> — or null where nothing reads the language it names. The builder asking is handed the layout; the
    /// tree it was drawn from is that language's own, and its root says so.
    ///
    /// <para>
    /// The body's reading is the one kept where its holder was read (<paramref name="holding"/>), read the first time it is asked for;
    /// what it holds in turn is kept in it, so a builder laying the body asks of it as this one asked of the content.
    /// </para>
    /// <para>
    /// A failure here is the block's, not the document's. Reading or working over nested content happens while the builder
    /// asking is part-way through laying its own, so letting a throw out would blame a whole document for one block of it.
    /// What could not be read comes back as that block shown as it is written, with why — which is what the builder asking
    /// already does with a block it cannot draw. Null keeps its own meaning: nothing is nested here.
    /// </para>
    /// </summary>
    private LayoutInset? Nested(ContentPart holder, double room, LayoutStanding standing, string? writtenIn, LayoutStyle style, RawZone? shown,
                                bool writing, Keeping holding)
    {
        if ((ContentNested.Language(holder) ?? writtenIn) is not { } named || holder.Part(Roles.Body) is not { } body
            || ContentLanguages.For(named) is not { } language) return null;

        try
        {
            // Found where its holder was read; content a binding supplied was read nowhere, and is read here, for this laying out — and so is a
            // body in a language its holder never named, the document's own code, which nothing read as a language of its own.
            var at = holding.At(holder.Start);
            var readHere = body.Supplied || writtenIn is not null && ContentNested.Language(holder) is null;
            var reading = (readHere ? null : Body(holding, at, named, language, body.Length)) ?? Unheld(named, language, body);

            // Where its own characters stand in the document: past the marks of every container they are written in, at every level up.
            var placed = holding.Parser.BodySpace(body);
            Keeping within = holding.Held(at) == reading ? new KeptInBody(holding, at, body.Start, placed) : new KeptNowhere(holding.Parser);

            // Its own openings, or those of the diagram holding it.
            if (Opened(holder) is { } view) style = this.OpenedIn(style, view);

            // Read a stretch at a time, it is laid so too: its units put together, each the tree it was laid as, put down where it stands.
            if (!readHere && reading.Reader.SoftMaxLength != int.MaxValue)
                return new LayoutInset(this.BodyLaid(reading, language, named, holder, body, placed, within, holding, style, shown, writing, standing, room));

            // What is shown as written is where it is among the characters the language was handed, which a container's marks
            // between its lines are not among.
            var showing = Showing(named, style, writing,
                                  shown is { } zone && ContentNested.Holds(body, zone.Start, zone.End)
                                      ? zone with { Start = body.Start + placed.OwnAt(zone.Start - body.Start), End = body.Start + placed.OwnAt(zone.End - body.Start) }
                                      : null,
                                  body.Start) with
                                  {
                                      Syntax = reading.Units.Syntax is { } syntax ? (syntax, 0) : null,
                                      WrapsLines = WrapsInside(language),
                                  };

            // What it read is given those marks back where they stand, so every part names its characters in the document.
            var read = new Parsed(language, named, holding.Parser.BodyCharacters(reading, body), reading.Tree);
            var root = ContentNested.Spliced(Staged(read, showing), placed);
            _readings.AddOrUpdate(root, new RootLaid(within.Address, null));

            return new LayoutInset(Builder(language, ContentReading.Of(root, body.Start, read.Document), showing, standing, within).Lay(room));
        }
        catch (Exception error)
        {
            var written = body.Node.Print()[..ContentNested.Own(body).Length];

            return new LayoutInset(Unreadable(written, body.Start, Str.Format("Markdown.Content.CouldNotRead", error.Message),
                                               style, !(language.Writable && writing), room));
        }
    }
}
