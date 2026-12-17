using Nexaflow.Markdown.Layout.Maths;
using Nexaflow.Fonts;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>The characters a formula's structure draws — operators, delimiters, a radical's sign, accents, braces — each grown as the face grows it.</summary>
internal sealed partial class DocxMathSetter
{
    /// <summary>
    /// <paramref name="codepoint"/> drawn as the structure draws it — in the formula's maths face, at the size its marks are set at, in their
    /// ink — standing for nothing written: as the face's glyph for it, where its tables are read.
    /// </summary>
    private MathBox Character(int codepoint, Setting s, MathClass kind)
    {
        var size = Size(s);
        var glyph = s.Font.Glyph(codepoint);
        if (glyph != 0) return Glyph(glyph, size, s, kind);

        var ink = Ink(s.Look);
        var text = char.ConvertFromUtf32(codepoint);
        var glyphs = Medium.Shape(text, s.Font.Face, size, ink);
        var (height, depth) = Reach(s.Font, s.Font.Face, text, size, glyphs);

        return new MathWords(glyphs, null, null, ink)
        {
            Width = glyphs.WidthWithSpace, Height = height, Depth = depth, Left = kind, Right = kind, Single = true,
        };
    }

    /// <summary>One glyph of the formula's face: as wide as it advances, as tall and deep as its ink, with its italic correction and where an accent over it attaches.</summary>
    private MathGlyph Glyph(ushort glyph, double size, Setting s, MathClass kind)
    {
        var ink = s.Font.Ink(glyph, size);
        return new MathGlyph(s.Font.Face, size, glyph, ink.Advance, Ink(s.Look))
        {
            Width = ink.Advance,
            Height = ink.Height,
            Depth = ink.Depth,
            Italic = s.Font.ItalicCorrection(glyph, size),
            Accent = s.Font.TopAccent(glyph, size) ?? (ink.Left + ink.Right) / 2,
            Left = kind,
            Right = kind,
            Single = true,
        };
    }

    /// <summary>
    /// <paramref name="codepoint"/> grown <paramref name="vertical"/>ly or across to at least <paramref name="target"/>: the smallest of the
    /// face's larger forms that reaches it, else the glyph built from its parts to it, else the largest form there is. A vertical glyph built
    /// from parts stands with its bottom on the baseline, for whatever sets it to place.
    /// </summary>
    private MathBox Stretched(int codepoint, bool vertical, double target, Setting s, MathClass kind)
    {
        var size = Size(s);
        var glyph = s.Font.Glyph(codepoint);
        if (glyph == 0 || s.Font.Tables is not { } tables) return Enlarged(codepoint, vertical, target, s, kind);

        var scale = size / tables.UnitsPerEm;
        var variants = tables.Variants(glyph, vertical);
        foreach (var variant in variants)
            if (variant.Advance * scale >= target) return Glyph(variant.Glyph, size, s, kind);

        if (tables.Assembly(glyph, vertical) is { } assembly) return Assembled(assembly, vertical, target, s, kind);

        return Glyph(variants.Count > 0 ? variants[^1].Glyph : glyph, size, s, kind);
    }

    /// <summary>
    /// <paramref name="codepoint"/> grown across to as wide as <paramref name="room"/> without passing it — an accent over a base wider than one
    /// character: the largest of the face's wider forms that fits, else the glyph built from its parts to the room, else the glyph itself.
    /// </summary>
    private MathBox Fitted(int codepoint, double room, Setting s)
    {
        var size = Size(s);
        var glyph = s.Font.Glyph(codepoint);
        if (glyph == 0 || s.Font.Tables is not { } tables) return Character(codepoint, s, MathClass.Ordinary);

        var scale = size / tables.UnitsPerEm;
        var variants = tables.Variants(glyph, vertical: false);
        if (variants.Count == 0) return Glyph(glyph, size, s, MathClass.Ordinary);

        var fits = glyph;
        foreach (var variant in variants)
        {
            if (variant.Advance * scale > room) break;
            fits = variant.Glyph;
        }

        var widest = variants[^1];
        if (widest.Advance * scale < room && tables.Assembly(glyph, vertical: false) is { } assembly)
            return Assembled(assembly, vertical: false, room, s, MathClass.Ordinary);

        return Glyph(fits, size, s, MathClass.Ordinary);
    }

    /// <summary>
    /// A glyph built from its parts to <paramref name="target"/> (ISO/IEC 14496-22 7.3.6.6): each extender repeated as few times as reach it with
    /// the parts overlapping by the least the face allows, then the overlaps shared out so it comes to the target — no more than either
    /// part's connector allows. Built bottom to top, its bottom on the baseline; or left to right, on the baseline as each part stands.
    /// </summary>
    private MathBox Assembled(MathGlyphAssembly assembly, bool vertical, double target, Setting s, MathClass kind)
    {
        var tables = s.Font.Tables!;
        var size = Size(s);
        var scale = size / tables.UnitsPerEm;
        var least = s.Font.MinConnectorOverlap(size);
        var parts = assembly.Parts;

        var fixedLength = 0.0;
        var extending = 0.0;
        var fixedCount = 0;
        var extenders = 0;
        foreach (var part in parts)
        {
            if (part.Extender)
            {
                extending += part.FullAdvance * scale;
                extenders++;
            }
            else
            {
                fixedLength += part.FullAdvance * scale;
                fixedCount++;
            }
        }

        var repeats = 0;
        if (extenders > 0)
            while (repeats < 1000)
            {
                var count = fixedCount + (repeats * extenders);
                if (fixedLength + (repeats * extending) - (least * Math.Max(0, count - 1)) >= target) break;
                repeats++;
            }

        var sequence = new List<MathGlyphPart>();
        foreach (var part in parts)
        {
            if (!part.Extender) sequence.Add(part);
            else
                for (var at = 0; at < repeats; at++)
                    sequence.Add(part);
        }

        if (sequence.Count == 0) return MathSpace.Of(0);

        var total = sequence.Sum(part => part.FullAdvance * scale);
        var overlap = 0.0;
        if (sequence.Count > 1)
        {
            var most = double.MaxValue;
            for (var at = 1; at < sequence.Count; at++)
                most = Math.Min(most, Math.Min(sequence[at - 1].EndConnector, sequence[at].StartConnector) * scale);

            most = Math.Max(most, least);
            overlap = Math.Clamp((total - target) / (sequence.Count - 1), least, most);
        }

        var ink = Ink(s.Look);
        var items = new List<(MathBox, double, double)>(sequence.Count);
        var along = 0.0;
        var thickness = 0.0;
        var height = 0.0;
        var depth = 0.0;

        foreach (var part in sequence)
        {
            var reach = s.Font.Ink(part.Glyph, size);
            var drawn = new MathGlyph(s.Font.Face, size, part.Glyph, reach.Advance, ink)
            {
                Width = reach.Advance, Height = reach.Height, Depth = reach.Depth,
            };

            if (vertical)
            {
                items.Add((drawn, 0, -(along + reach.Depth)));
                thickness = Math.Max(thickness, reach.Advance);
            }
            else
            {
                items.Add((drawn, along, 0));
                height = Math.Max(height, reach.Height);
                depth = Math.Max(depth, reach.Depth);
            }

            along += (part.FullAdvance * scale) - overlap;
        }

        var length = along + overlap;
        return vertical
            ? new MathGroup(items) { Width = thickness, Height = length, Depth = 0, Italic = assembly.ItalicCorrection * scale, Left = kind, Right = kind, Single = true }
            : new MathGroup(items) { Width = length, Height = height, Depth = depth, Left = kind, Right = kind, Single = true };
    }

    /// <summary>
    /// <paramref name="codepoint"/> grown where the face's tables cannot be read and it has no larger forms to choose from: set larger, to reach
    /// <paramref name="target"/>.
    /// </summary>
    private MathBox Enlarged(int codepoint, bool vertical, double target, Setting s, MathClass kind)
    {
        var plain = Character(codepoint, s, kind);
        var reach = vertical ? plain.Height + plain.Depth : plain.Width;
        if (reach <= 0 || reach >= target) return plain;

        var look = s.Look with { Size = (s.Look.Size ?? DocxTypesetting.UsualSize) * target / reach };
        return Character(codepoint, s with { Look = look }, kind);
    }
}
