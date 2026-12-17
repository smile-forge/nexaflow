using System.Runtime.CompilerServices;
using Avalonia.Media;
using Nexaflow.Fonts;
using Nexaflow.Visuals.Avalonia.Icons;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// What a face's own tables say about it that Avalonia does not hand over: where WPF stands a line of it, and the face as Skia
/// holds it (<see cref="SkiaFace"/>), which a glyph's outline is cut from.
///
/// <para>
/// <strong>Lines stand where WPF stands them.</strong> Avalonia sets a line by a face's typographic ascender and descender and half
/// its line gap; WPF by the metrics DirectWrite reads — the Windows ascent and descent, unless the face asks for its typographic ones
/// — with any line gap shared above and below. The two part on where a line's letters sit, and for a face such as Cambria Math or
/// Gabriola on how tall a line is, so the medium reads the face's own tables and stacks its lines as WPF does.
/// </para>
/// <para>
/// Read once a face, and kept for as long as the face is: a face is read the first time a run is set in it, which is a handful
/// of times a document.
/// </para>
/// </summary>
internal sealed class FaceTables
{
    private static readonly ConditionalWeakTable<GlyphTypeface, FaceTables> Held = [];

    private readonly SkiaFace _face;

    private FaceTables(SkiaFace face, double ascent, double descent, Rules rules)
    {
        _face = face;
        Ascent = ascent;
        Descent = descent;
        UnderlinePosition = rules.UnderlinePosition;
        UnderlineThickness = rules.UnderlineThickness;
        StrikeoutPosition = rules.StrikeoutPosition;
        StrikeoutThickness = rules.StrikeoutThickness;
    }

    /// <summary>Where an underline's middle stands above the baseline, in ems — less than nothing, below it.</summary>
    public double UnderlinePosition { get; }

    /// <summary>How thick an underline is, in ems.</summary>
    public double UnderlineThickness { get; }

    /// <summary>Where a strike through's middle stands above the baseline, in ems.</summary>
    public double StrikeoutPosition { get; }

    /// <summary>How thick a strike through is, in ems.</summary>
    public double StrikeoutThickness { get; }

    /// <summary>Where a face rules its words, in ems.</summary>
    private readonly record struct Rules(double UnderlinePosition, double UnderlineThickness, double StrikeoutPosition, double StrikeoutThickness);

    /// <summary>The face as Skia holds it, or null where Skia could not open it — no outlines are cut then.</summary>
    public SKTypeface? Skia => _face.Typeface;

    /// <summary>How far above a line's baseline it reaches, in ems: where WPF stands the baseline below the line's top.</summary>
    public double Ascent { get; }

    /// <summary>How far below its baseline a line reaches, in ems.</summary>
    public double Descent { get; }

    /// <summary>How tall a line set in it is, in ems.</summary>
    public double LineSpacing => Ascent + Descent;

    /// <summary>
    /// The bytes of the table <paramref name="tag"/> as the font holds them, read once; empty where the font has no such table or could not be
    /// opened.
    /// </summary>
    public ReadOnlyMemory<byte> Table(string tag) => _face.Table(tag);

    /// <summary>What <paramref name="glyphs"/>' tables say, read the first time it is asked.</summary>
    public static FaceTables Of(GlyphTypeface glyphs) => Held.GetValue(glyphs, Read);

    private static FaceTables Read(GlyphTypeface glyphs)
    {
        var face = SkiaFace.Of(glyphs);
        var (ascent, descent) = Metrics(face) ?? Avalonia(glyphs);
        var rules = Ruled(face) ?? Ruled(glyphs);

        return new FaceTables(face, ascent, descent, rules);
    }

    /// <summary>Where the face's post and OS/2 tables say its rules go, in ems.</summary>
    private static Rules? Ruled(SkiaFace face)
    {
        var head = face.Table("head").Span;
        if (!HeadFields.HasUnitsPerEm(head)) return null;

        var em = (double)HeadFields.UnitsPerEm(head);
        var post = face.Table("post").Span;
        var os2 = face.Table("OS/2").Span;
        if (em == 0 || !PostFields.HasUnderline(post) || !Os2Fields.HasStrikeout(os2)) return null;

        // The post table says where the top of the underline is; WPF, like every renderer, rules from its middle.
        var underlineTop = PostFields.UnderlinePosition(post);
        var underlineThickness = PostFields.UnderlineThickness(post);
        var strikeoutThickness = Os2Fields.StrikeoutSize(os2);
        var strikeoutTop = Os2Fields.StrikeoutPosition(os2);

        return new Rules((underlineTop - (underlineThickness / 2.0)) / em, underlineThickness / em,
                         (strikeoutTop - (strikeoutThickness / 2.0)) / em, strikeoutThickness / em);
    }

    /// <summary>Where Avalonia says the face's rules go, where its own tables could not be read.</summary>
    private static Rules Ruled(GlyphTypeface glyphs)
    {
        var metrics = glyphs.Metrics;
        var em = Math.Max(1.0, metrics.DesignEmHeight);

        return new Rules(-metrics.UnderlinePosition / em, metrics.UnderlineThickness / em,
                         -metrics.StrikethroughPosition / em, metrics.StrikethroughThickness / em);
    }

    /// <summary>
    /// How far above and below its baseline WPF stands a line of the face, in ems — as DirectWrite measures a face: by the OS/2 table's
    /// typographic ascender, descender and line gap where the face asks to be measured by them (its <c>USE_TYPO_METRICS</c> bit), and
    /// otherwise by its Windows ascent and descent, with as line gap whatever its horizontal header's ascender, descender and gap reach
    /// past them; by the horizontal header alone where it has no OS/2 table. The line gap is shared, half above the letters and half below.
    /// </summary>
    private static (double Ascent, double Descent)? Metrics(SkiaFace face)
    {
        var head = face.Table("head").Span;
        if (!HeadFields.HasUnitsPerEm(head)) return null;

        var em = (double)HeadFields.UnitsPerEm(head);
        if (em == 0) return null;

        (int Ascent, int Descent, int Gap)? horizontal = null;
        var hhea = face.Table("hhea").Span;
        if (HheaFields.HasLineGap(hhea))
            horizontal = (HheaFields.Ascender(hhea), -HheaFields.Descender(hhea), HheaFields.LineGap(hhea));

        var os2 = face.Table("OS/2").Span;
        if (Os2Fields.HasWindowsMetrics(os2))
        {
            var typographic = (Os2Fields.Selection(os2) & Os2Fields.UseTypoMetrics) != 0;
            var typoAscent = Os2Fields.TypoAscender(os2);
            var typoDescent = -Os2Fields.TypoDescender(os2);

            if (typographic && typoAscent + typoDescent > 0)
                return Shared(typoAscent, typoDescent, Os2Fields.TypoLineGap(os2), em);

            var winAscent = Os2Fields.WinAscent(os2);
            var winDescent = Os2Fields.WinDescent(os2);
            if (winAscent + winDescent > 0)
            {
                var past = horizontal is { } header ? Math.Max(0, header.Ascent + header.Descent + header.Gap - (winAscent + winDescent)) : 0;
                return Shared(winAscent, winDescent, past, em);
            }
        }

        return horizontal is { } only && only.Ascent + only.Descent > 0 ? Shared(only.Ascent, only.Descent, only.Gap, em) : null;
    }

    /// <summary>An ascent and descent with the line gap shared between them, half above and half below, in ems.</summary>
    private static (double Ascent, double Descent) Shared(int ascent, int descent, int gap, double em) =>
        ((ascent + (gap / 2.0)) / em, (descent + (gap / 2.0)) / em);

    /// <summary>What Avalonia measured of the face, where its own tables could not be read.</summary>
    private static (double Ascent, double Descent) Avalonia(GlyphTypeface glyphs)
    {
        var metrics = glyphs.Metrics;
        var em = Math.Max(1.0, metrics.DesignEmHeight);

        return (-metrics.Ascent / em, (metrics.Descent + metrics.LineGap) / em);
    }
}
