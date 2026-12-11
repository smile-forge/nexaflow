using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Odt;

/// <summary>
/// Reads an OpenDocument text — its styles part followed by its content part, as a package is handed to a page, or a flat document whole —
/// into the tree its stages work over: XML as it is written, every element, attribute, run of text, reference, comment and instruction a
/// piece standing where it was read from.
///
/// <para>
/// <strong>The parser only copies, and says nothing of meaning.</strong> What an element is to a document — a paragraph, a style, a frame —
/// which namespace a prefix names, which spaces a paragraph draws: all of it is the stages' (<see cref="Stages.OdtStages"/>). What the
/// parser knows is how XML is spelled: where a tag opens and closes, which characters are an attribute's value, and the character a
/// reference spells, which it hangs beneath the reference as the syntax of the language says it.
/// </para>
/// <para>
/// <strong>Nothing is refused.</strong> A part is read even half-written: an element left open is closed where what holds it closes, a tag
/// closing nothing is itself and says so, and a character that starts nothing is held as written with the reason.
/// </para>
/// </summary>
public static class OdtParser
{
    /// <summary>The word naming what a document is written in — what its root says it is (<see cref="BlockNode"/>).</summary>
    public const string Language = "odt";

    /// <summary>A parse for one document, handing back what it read last time while the document is the same.</summary>
    public static Func<string, ContentParse> Parsing()
    {
        string? last = null;
        ContentParse? read = null;

        return source =>
        {
            if (read is not null && string.Equals(source, last, StringComparison.Ordinal)) return read;

            last = source;
            return read = ContentParse.Of(Parse(source));
        };
    }

    /// <summary><paramref name="source"/> as the XML it is written as.</summary>
    public static ContentNode Parse(string? source) => new OdtReading(source ?? string.Empty).Read();

    /// <summary>
    /// <paramref name="source"/> read and worked over by the stages that say what everything is, how it is set, which spaces it draws and how its
    /// lists are numbered — what an edit, the assistant and a search read it as, with nothing laid out.
    /// </summary>
    internal static ContentNode Worked(string? source) =>
        new AstPipeline([new Stages.ResolveNames(), new Stages.ResolveStyles(), new Stages.ReadSpaces(), new Stages.NumberLists()]).Run(Parse(source));

    /// <summary>
    /// The words an OpenDocument draws as plain text — what a reader of it reads, for whatever wants its words without drawing them: a paragraph
    /// to a line, its references read as what they spell, none of its XML.
    /// </summary>
    public static string Text(string? source) => Nexaflow.Markdown.Engine.DrawnText.Of(Worked(source)).Text;

    /// <summary>
    /// A parse the engine reads the document through as content it lays where the reader is: one unit, the whole of it, since every page stands
    /// where the pages before it end — asking for more until what it is handed reaches the end, and then reading all of it.
    /// </summary>
    public static Func<ContentStretch, ContentParse> Windowed() => static stretch =>
        stretch.Ends && stretch.From == 0
            ? ContentParse.Of(Parse(stretch.Window))
            : new ContentParse(new BlockNode(Language, [])) { NeedsMore = true };
}

/// <summary>What a piece of an OpenDocument's source is, as XML spells it.</summary>
public static class OdtKinds
{
    /// <summary>An element: its opening tag, what it holds, and its closing tag where it has one.</summary>
    public const string Element = "odt-element";

    /// <summary>A tag: <c>&lt;text:p …&gt;</c>, <c>&lt;/text:p&gt;</c> or <c>&lt;text:s/&gt;</c> — <see cref="Roles.Open"/> or <see cref="Roles.Close"/> to its element.</summary>
    public const string Tag = "odt-tag";

    /// <summary>A tag's or an attribute's name, as written, prefix and all.</summary>
    public const string Name = "odt-name";

    /// <summary>An attribute: the space before it, its name, the sign and its quoted value.</summary>
    public const string Attribute = "odt-attribute";

    /// <summary>What an attribute's quotes hold.</summary>
    public const string Value = "odt-value";

    /// <summary>Characters standing for themselves.</summary>
    public const string Text = "odt-text";

    /// <summary><c>&amp;amp;</c>, <c>&amp;#233;</c> — a character spelled by a reference, the character it spells hung beneath it.</summary>
    public const string Reference = "odt-reference";

    /// <summary><c>&lt;![CDATA[ … ]]&gt;</c> — characters standing for themselves, whatever they are.</summary>
    public const string CData = "odt-cdata";

    /// <summary><c>&lt;!-- … --&gt;</c>.</summary>
    public const string Comment = "odt-comment";

    /// <summary><c>&lt;?xml … ?&gt;</c> and any other processing instruction.</summary>
    public const string Instruction = "odt-instruction";

    /// <summary><c>&lt;!DOCTYPE … &gt;</c> and any other declaration.</summary>
    public const string Declaration = "odt-declaration";

    /// <summary>The marks a tag or an attribute is made with: <c>&lt;</c>, <c>&lt;/</c>, <c>&gt;</c>, <c>/&gt;</c>, <c>=</c>, a quote.</summary>
    public const string Mark = "odt-mark";

    /// <summary>A paragraph's characters drawn as they are written — what its spaces stage cut a run into (<see cref="Stages.ReadSpaces"/>).</summary>
    public const string Words = "odt-words";

    /// <summary>
    /// White space in a paragraph, drawn as one space — or, in <see cref="Roles.Silent"/>, as nothing: at its start, after another space or at
    /// its end.
    /// </summary>
    public const string Gap = "odt-gap";
}

/// <summary>The roles an OpenDocument's pieces play that XML has a word for.</summary>
public static class OdtRoles
{
    /// <summary>The character a reference spells, hung beneath it.</summary>
    public const string Spelled = "odt-spelled";
}
