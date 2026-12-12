using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// What a piece of a formula is to the room round it (TeX's classes of atom, whose spacing Word's follows): an ordinary piece, a large
/// operator, a binary operator, a relation, an opening or closing delimiter, punctuation, or a piece standing for nothing that takes no
/// part in the spacing — a place the rows of an array align at.
/// </summary>
internal enum MathClass
{
    Ordinary,
    Operator,
    Binary,
    Relation,
    Opening,
    Closing,
    Punctuation,
    Inner,
    None,
}

/// <summary>
/// A piece of a formula as set, before it is put down: how wide it is and how far it reaches above and below its baseline, the italic
/// correction a superscript after it moves by, where an accent over it attaches, and its class at either end — put down where it is told
/// (<see cref="Emit"/>), into the piece of the layout the formula is laid in, its origin on its baseline.
/// </summary>
internal abstract record MathBox
{
    public double Width { get; init; }

    /// <summary>How far it reaches above its baseline.</summary>
    public double Height { get; init; }

    /// <summary>How far it reaches below its baseline.</summary>
    public double Depth { get; init; }

    /// <summary>How far past its width a superscript set after it moves.</summary>
    public double Italic { get; init; }

    /// <summary>Where along it an accent over it attaches, or null for its middle.</summary>
    public double? Accent { get; init; }

    /// <summary>Its class against what comes before it.</summary>
    public MathClass Left { get; init; } = MathClass.Ordinary;

    /// <summary>Its class against what comes after it.</summary>
    public MathClass Right { get; init; } = MathClass.Ordinary;

    /// <summary>Whether it is one character — what scripts are set against without their baselines dropping with it.</summary>
    public bool Single { get; init; }

    /// <summary>Where an accent over it attaches.</summary>
    public double Attachment => Accent ?? Width / 2;

    /// <summary>Puts it down with the left end of its baseline at <paramref name="x"/>, <paramref name="y"/> in the piece open in <paramref name="build"/>.</summary>
    public abstract void Emit(LayoutBuilder build, double x, double y);
}

/// <summary>Room and nothing else: space between pieces, a place an array aligns at, an argument with nothing written in it.</summary>
internal sealed record MathSpace : MathBox
{
    public static MathSpace Of(double width) => new() { Width = width };

    public override void Emit(LayoutBuilder build, double x, double y)
    {
    }
}

/// <summary>
/// Characters set in one face at one size: the text a run writes, standing for the element it was written in (<paramref name="Part"/>) and
/// mapped letter by letter to what each was written as — or, standing for nothing written, a character the formula's structure draws.
/// </summary>
internal sealed record MathWords(IShapedText Glyphs, ContentPart? Part, LayoutLetters? Letters, LayoutInk Ink) : MathBox
{
    public override void Emit(LayoutBuilder build, double x, double y)
    {
        var at = new LayoutPoint(x, y - Glyphs.Baseline);
        if (Part is null)
        {
            build.Draw(new TextMark(Glyphs, at, Ink));
            return;
        }

        build.Open(DocxPieceKinds.Words, Part, at, LayoutStops.Both);
        build.Draw(new TextMark(Glyphs, default, Ink));
        build.Words(new LayoutWords(Glyphs, default, Maps: true, Writes: false, Letters));
        build.Close();
    }
}

/// <summary>One glyph of a maths face, by its index — a larger form of a delimiter, an operator, a radical sign, or a part one is built from.</summary>
internal sealed record MathGlyph(LayoutFace Face, double Size, ushort Index, double Advance, LayoutInk Ink) : MathBox
{
    public override void Emit(LayoutBuilder build, double x, double y) =>
        build.Draw(new GlyphMark(build.Medium.Glyphs(Face, Size, new LayoutPoint(x, y), [Index], [Advance]), Ink));
}

/// <summary>A rule: a fraction's bar, a radical's, a bar over or under — <paramref name="Top"/> how far its top stands above the baseline.</summary>
internal sealed record MathRule(double From, double Top, double Across, double Thickness, LayoutInk Ink) : MathBox
{
    public override void Emit(LayoutBuilder build, double x, double y) =>
        build.Draw(new RuleMark(new LayoutRect(x + From, y - Top, Math.Max(0, Across), Math.Max(0, Thickness)), Ink));
}

/// <summary>A straight stroke from one point to another, each measured from the box's origin with up as less: a skewed fraction's slash, a box's strike.</summary>
internal sealed record MathStroke(LayoutPoint From, LayoutPoint To, double Thickness, LayoutInk Ink) : MathBox
{
    public override void Emit(LayoutBuilder build, double x, double y)
    {
        var medium = build.Medium;
        var line = medium.Line(new LayoutPoint(x + From.X, y + From.Y), new LayoutPoint(x + To.X, y + To.Y));
        build.Draw(new GeometryMark(line, null, medium.Stroke(Ink, Thickness)));
    }
}

/// <summary>Pieces set together, each at its own place from the group's origin — across, and down from its baseline.</summary>
internal sealed record MathGroup(IReadOnlyList<(MathBox Box, double X, double Y)> Items) : MathBox
{
    public override void Emit(LayoutBuilder build, double x, double y)
    {
        foreach (var (box, across, down) in Items) box.Emit(build, x + across, y + down);
    }
}

/// <summary>
/// A formula of its own inside the one being laid — one line of a paragraph of formulas — put down as a piece standing for what it was
/// drawn from, holding what it is set as.
/// </summary>
internal sealed record MathFormula(MathBox Inner, ContentPart Part) : MathBox
{
    public override void Emit(LayoutBuilder build, double x, double y)
    {
        build.Open(DocxMathPieceKinds.Formula, Part, new LayoutPoint(x, y - Inner.Height), LayoutStops.None);
        build.Covers(new LayoutRect(0, 0, Inner.Width, Inner.Height + Inner.Depth));
        Inner.Emit(build, 0, Inner.Height);
        build.Close();
    }
}

/// <summary>What the pieces a formula is laid as are.</summary>
public static class DocxMathPieceKinds
{
    /// <summary>A formula, or a paragraph of them: what holds everything it is set as.</summary>
    public const string Formula = "docx-formula";
}
