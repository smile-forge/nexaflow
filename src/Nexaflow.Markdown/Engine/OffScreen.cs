using System;
using System.Collections.Generic;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// Content read or laid where nothing shows it — a formula checked before it is solved, a reply's diagram tried, a picture made of one, a
/// document set on sheets of paper or written out — once, by an engine made for the asking and let go; or, for a document on paper, by one
/// kept as long as the printable that asked for it (<see cref="ForPaper"/>), so another sheet size lays it again without reading it again.
/// Never one a control keeps: content that is shown is the text control's, which makes and keeps its own.
/// </summary>
public static class OffScreen
{
    /// <summary>
    /// What <paramref name="source"/> reads as in <paramref name="language"/> — <see cref="ContentLanguages.MarkdownLanguage"/> for a markdown
    /// document — its stages told the style it would be drawn in and, where <paramref name="writing"/> says so, that it is being written: so an
    /// argument left empty reads as a hole.
    /// </summary>
    public static ContentReading Read(ILayoutMedium medium, LayoutStyle style, string language, string source, bool writing = false) =>
        new ContentEngine(medium, style, language).Read(source, writing);

    /// <summary>
    /// Everything that could not be read in <paramref name="source"/>, written in <paramref name="language"/> — and in every block of another
    /// language inside it — said as the reading says it; nothing, where all of it reads.
    /// </summary>
    public static IReadOnlyList<string> Troubles(ILayoutMedium medium, LayoutStyle style, string language, string source) =>
        new ContentEngine(medium, style, language).Troubles(source);

    /// <summary>
    /// <paramref name="source"/>, written in <paramref name="language"/>, laid in <paramref name="room"/> as nobody writes in it, every line it
    /// holds shown — nothing slides on a picture, a sheet of paper or a page written out — told what the host says about what it holds by
    /// <paramref name="inputs"/>.
    /// </summary>
    public static Laid Lay(ILayoutMedium medium, LayoutStyle style, string language, string source, double room, ContentInputs? inputs = null) =>
        Engine(medium, style, language, inputs).Lay(ContentDocument.Of(source), style, room, readOnly: true);

    /// <summary>A document laid as <see cref="Lay"/> lays it, with what each of its headings is named, as a link to it names it.</summary>
    internal static (Laid Laid, Func<ContentPart, string?> NameOf) LayNamed(ILayoutMedium medium, LayoutStyle style, string source, double room)
    {
        var engine = Engine(medium, style, ContentLanguages.MarkdownLanguage, inputs: null);
        return (engine.Lay(ContentDocument.Of(source), style, room, readOnly: true), engine.NameOf);
    }

    /// <summary>
    /// The engine a printable lays its content, written in <paramref name="language"/>, on paper with, in <paramref name="medium"/>: made as every
    /// engine away from the screen is, nothing slid, keeping the last <paramref name="pagesKept"/> pages asked of content whose reading is pages
    /// (<see cref="ContentEngine.PagesKept"/>).
    /// </summary>
    internal static ContentEngine ForPaper(ILayoutMedium medium, LayoutStyle style, string language, ContentInputs? inputs, int pagesKept) =>
        new(medium, style, language, inputs ?? ContentInputs.None) { Slides = false, PagesKept = pagesKept };

    private static ContentEngine Engine(ILayoutMedium medium, LayoutStyle style, string language, ContentInputs? inputs) =>
        new(medium, style, language, inputs ?? ContentInputs.None) { Slides = false };
}
