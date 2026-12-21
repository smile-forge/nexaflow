using System;
using System.Collections.Generic;

using Nexaflow.Icons;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// A language content can be written in: what parses it, what the parse is worked over by, which builder lays it out, and —
/// where it has any — what an edit means in it.
///
/// <para>
/// Only a description — data, and delegates the engine calls. Nothing here runs anything or makes anything, and a language
/// never asks for another: the engine parses, reads what the parse holds in other languages, works it over, makes the builder
/// and lays it out, in that order, every time (<see cref="ContentEngine"/>).
/// </para>
/// <para>
/// Languages that share a parser, stages or a kit of drawing are still a language each: every Mermaid diagram is one, told
/// apart by the builder that draws it.
/// </para>
/// </summary>
/// <param name="Reads">Whether a fence calling itself a word is written in this language.</param>
/// <param name="Parser">
/// Makes the parse one showing of content keeps, which hands back the tree and every piece in it written in another language.
/// Most languages hand back the same parse every time; one worth reading again and again as it is written hands back a parse
/// that remembers what it read last time.
/// </param>
/// <param name="Stages">What the parse is worked over by, in order, given the tree and what this showing of it is. A null stage is none.</param>
/// <param name="Builder">
/// The <see cref="ContentBuilder"/> that lays the worked-over tree out. The engine makes it, from the five things every builder is
/// made from.
/// </param>
public sealed record ContentLanguage(
    Func<string?, bool> Reads,
    Func<Func<string, ContentParse>> Parser,
    Func<ContentNode, ContentShowing, IEnumerable<IAstStage?>> Stages,
    Type Builder)
{
    /// <summary>
    /// Whether somebody writing in the content writes in what is drawn. Where not, it is drawn read-only however it is shown, and
    /// is written in as its characters.
    /// </summary>
    public bool Writable { get; init; }

    /// <summary>
    /// Whether a page holding it sets it as the page sets what it shows as written — in the same box (<see cref="LayoutHost.BoxedAsWritten"/>)
    /// — rather than leaving it to draw itself, as pictures do: what text and code are, characters as written.
    /// </summary>
    public bool BoxedAsWritten { get; init; }

    /// <summary>
    /// Whether, held inside other content — a fence in a page — a line too long for the room carries on in rows beneath (<see
    /// cref="ContentShowing.WrapsLines"/>), as text's do, rather than being kept whole, as code's are.
    /// </summary>
    public bool WrapsLines { get; init; }

    /// <summary>
    /// Makes a parse that reads a large document a stretch at a time (<see cref="ContentStretch"/>), or null for a language only
    /// ever read whole. Content in a language that has one, past a length, is read and laid only as far as the reader has
    /// looked (<see cref="ContentEngine"/>) — laid by the same builder, which never learns it is laying part of something.
    /// </summary>
    public Func<Func<ContentStretch, ContentParse>>? Windowed { get; init; }

    /// <summary>
    /// Whether content in it, laid whole as it is shown, is laid only where the reader reaches (<see cref="LayoutHost.Reach"/>) — the screen and
    /// a screen either side of it, the caret and what is picked out — by a builder that says what it laid (<see cref="Laid.Reached"/>): a
    /// document's pages, poured from what was kept, put together only where a reader looks. Laid again as the reader moves on to more of it. A
    /// picture of the content — to print, or to keep — is laid whole whatever this says.
    /// </summary>
    public bool LaidWhereSeen { get; init; }

    /// <summary>
    /// A parser for content read whole that reads its characters where they are held (<see cref="ContentStretch.Characters"/>), and, read
    /// again after a change, only what the change reached — told what it was read as and where the change wrote
    /// (<see cref="ContentStretch.ReadBefore"/>, <see cref="ContentStretch.WrittenSince"/>) — rather than handed a copy of every character
    /// each time. Null for a language read from a copy (<see cref="Parser"/>).
    /// </summary>
    public Func<Func<ContentStretch, ContentParse>>? ReadsInPlace { get; init; }

    /// <summary>
    /// Whether every line start of what it reads is somewhere its windowed parse can start, with nothing carried from before — text, code —
    /// so a long document in it is read where the reader is and skipped elsewhere (<see cref="ContentUnits.Skips"/>), rather than read from
    /// the start.
    /// </summary>
    public bool ReadsFromLineStarts { get; init; }

    /// <summary>
    /// How tall one line comes to in a style, for a language whose content is laid a line at a time — what a stretch skipped stands as, its
    /// lines counted from the document without reading them — or null for a language that says nothing.
    /// </summary>
    public Func<LayoutStyle, ILayoutMedium, double>? LineHeight { get; init; }

    /// <summary>
    /// What the language says about a body it holds in another language when something is written inside it — whether the body
    /// still ends where it did (<see cref="IBodyBounds"/>) — or null, for a language that says nothing, whose unit is read again.
    /// </summary>
    public IBodyBounds? Bounds { get; init; }

    /// <summary>
    /// The room between the last block of one unit laid and the first of the next, in the style they are drawn in — what two blocks
    /// laid together would have between them — or null for a language whose units stand flush. Content read a unit at a time is laid
    /// a unit at a time, and put back together with this at each seam. A language with one has a builder that says which of its blocks
    /// it laid (<see cref="Laid.Ends"/>), so a unit that laid none takes no room.
    /// </summary>
    public Func<ContentPart, ContentPart, LayoutStyle, double>? Seam { get; init; }

    /// <summary>
    /// How tall a unit of a reading in this language comes to laid in a style, said from its tree without laying it — and where its
    /// lines wrap (<see cref="LayoutHost.WrapsLines"/>), in what room — or null for a language only laying says, whose units not laid yet
    /// are estimated by what a character of what is laid came to.
    /// </summary>
    public Func<ContentNode, LayoutStyle, ILayoutMedium, double?, double>? UnitHeight { get; init; }

    /// <summary>
    /// Makes what the language keeps of a whole reading of the characters given beside its units (<see cref="ContentUnits.Syntax"/>) —
    /// code's syntax tree, which its stages colour a unit from — or null for a language that keeps nothing.
    /// </summary>
    public Func<IContentCharacters, IReadingSyntax?>? Syntax { get; init; }

    /// <summary>What an edit, a gesture and a block's corner mean in it — what they mean everywhere, unless it says otherwise.</summary>
    public IContentLanguage Editing { get; init; } = Usual.Editing;

    /// <summary>
    /// Reads what each binding standing where content would be (<c>{{Path}}</c>) comes to into its place in a parse, given what
    /// the binding naming a path comes to (null where it comes to nothing) — or null for a language holding no such bindings.
    /// Run by the engine before the stages, so they see what was supplied as they see the rest.
    /// </summary>
    public Func<ContentNode, Func<string, string?>, ContentNode>? Bind { get; init; }

    /// <summary>
    /// Where a link written in the document to a place in it leads — the start of what it names in the source, and how far below the top of
    /// what was laid for that the place stands, in the content's own units — or null where the language does not answer, and a link that
    /// goes nowhere out of the document goes nowhere. A PDF's link to one of its own pages is one (<see cref="Pdf.PdfPageLink"/>).
    /// </summary>
    public Func<string, IContentCharacters, (int Start, double Below)?>? PlaceOf { get; init; }

    /// <summary>
    /// How its reading is pages — what paper takes a sheet of each — or null for content that flows onto paper, cut wherever a sheet fills.
    /// Content in a language whose reading is pages is read a page to a unit for paper, whatever its length, and laid a page at a time; its
    /// builder says which piece is each page (<see cref="LayoutBuilder.PageOn"/>). A PDF's reading is its pages.
    /// </summary>
    public ContentPaging? Paging { get; init; }

    /// <summary>
    /// The ways it is written in, where it is written in more than one — which part of it the reader writes in, the rest drawn as its builder
    /// draws what is not being written (<see cref="LayoutHost.Mode"/>): Word's body, and its pages' headers and footers. The first is where a
    /// reader starts; none, for a language written in one way.
    /// </summary>
    public IReadOnlyList<string> Modes { get; init; } = [];

    /// <summary>
    /// Whether a unit worked over was worked over before what its host was bringing for it had all arrived — a PDF page drawn while a picture
    /// it draws was on its way — so what wants it whole works it over again once more has arrived (<see cref="ContentInputs.SettledAsync"/>);
    /// or null for a language whose stages never wait on its host.
    /// </summary>
    public Func<ContentNode, bool>? Unsettled { get; init; }

    /// <summary>A language whose editing means nothing of its own.</summary>
    private sealed class Usual : IContentLanguage
    {
        public static readonly IContentLanguage Editing = new Usual();
    }

    /// <summary>
    /// Makes the root parser of a source in this language (<see cref="SourceParser"/>) — the one way anything is written to it — or null for a
    /// language read as this description says, which spells nothing of its own: words as the reader means them cannot be written in it.
    /// </summary>
    public Func<ContentDocument, SourceReading, SourceParser>? Source { get; init; }

    /// <summary>
    /// What it is known by among the languages, the same in every language the window speaks: which one a host's replaces, and what
    /// the offer to start a block of it is. Never shown — <see cref="DisplayName"/> is — and null for one never offered.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// What a reader calls it — on a button offering to start a block of it, and read out for one — in the window's language, asked for
    /// each time it is shown: a language is declared once for the whole process, and the window's language is not. Null for one never
    /// offered.
    /// </summary>
    public Func<string>? DisplayName { get; init; }

    /// <summary>What it is drawn as where there is room only for a mark: one of the Fluent UI System Icons, by name.</summary>
    public IconRef Icon { get; init; }

    /// <summary>
    /// A whole block of it, fences and all, that reads without fault and draws something a reader can start from — what is written where
    /// somebody asks for a block of it. Null for a language nobody starts a block of: markdown itself, what nests another, code.
    /// </summary>
    public string? DefaultBlock { get; init; }
}

/// <summary>
/// One showing of some content: what it is drawn in, whether anybody is writing in it, and what the host showing it said.
/// What a language's stages are told, and all they are told.
/// </summary>
/// <param name="Named">The word the content was called by — a fence's language as written, or empty for content no fence names.</param>
/// <param name="Style">What it is drawn in.</param>
/// <param name="Writing">Whether somebody is writing in it, which puts a hole wherever something is still to be written.</param>
/// <param name="Shown">The stretch shown as typed rather than as what it says, counted in the document — or null.</param>
/// <param name="At">Where the content's own source starts in the document holding it.</param>
/// <param name="Inputs">What the host said about the content it shows: pictures, links, what diagrams are bound against.</param>
public sealed record ContentShowing(string Named, LayoutStyle Style, bool Writing, RawZone? Shown, int At, ContentInputs Inputs)
{
    /// <summary>
    /// Whether a word names a language anything reads, for a stage that has to know whether a stretch is another language's
    /// to show. Nothing is laid out by asking.
    /// </summary>
    public required Func<string?, bool> Reads { get; init; }

    /// <summary>
    /// What says which of a document's blocks read as they did last time, for the content the engine was asked to show — null
    /// for content inside it, which is laid again with the block holding it or kept with it.
    /// </summary>
    public IAstStage? Unchanged { get; init; }

    /// <summary>
    /// Where the places the content's links can name are said and asked after (<see cref="LinkTargets"/>) — the engine's, kept for
    /// the content it was asked to show; a list of the content's own for content inside it, and wherever nothing keeps one.
    /// </summary>
    public LinkTargets Targets { get; init; } = new();

    /// <summary>
    /// What the reading the content is a stretch of keeps of all of it (<see cref="ContentUnits.Syntax"/>), and where among the
    /// reading's own characters the content starts — null where it keeps nothing.
    /// </summary>
    public (IReadingSyntax Syntax, int At)? Syntax { get; init; }

    /// <summary>
    /// Whether a line too long for the room carries on in rows beneath (<see cref="LayoutHost.WrapsLines"/>) — what the engine was asked of
    /// the content it shows, shown as typed, and of content inside it, what its language says (<see cref="ContentLanguage.WrapsLines"/>).
    /// </summary>
    public bool WrapsLines { get; init; }

    /// <summary>
    /// What the stages of the document the content is in keep of their own work from one reading to the next (<see cref="StageMemory"/>) —
    /// null where nothing keeps it, as for a document worked over in the background with nothing a host said.
    /// </summary>
    public StageMemory? Memory { get; init; }

    /// <summary><see cref="Shown"/> counted in this content's own source, or null where it is not inside it.</summary>
    public RawZone? Own(int length) =>
        Shown is { } zone && zone.Start >= At && zone.End <= At + length ? zone with { Start = zone.Start - At, End = zone.End - At } : null;
}
