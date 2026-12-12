using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using SkiaSharp;
using System.Collections.Concurrent;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// What a face's own tables say about it that Avalonia does not hand over: where WPF stands a line of it, and the face as Skia
/// holds it, which a glyph's outline is cut from.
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

    private static readonly uint Os2 = Tag("OS/2");
    private static readonly uint Hhea = Tag("hhea");
    private static readonly uint Head = Tag("head");

    private static readonly uint Post = Tag("post");

    /// <summary>The OS/2 table's <c>fsSelection</c> bit by which a face asks to be measured by its typographic metrics.</summary>
    private const int UseTypoMetrics = 0x80;

    private readonly ConcurrentDictionary<string, byte[]> _tables = new(StringComparer.Ordinal);

    private FaceTables(SKTypeface? skia, double ascent, double descent, Rules rules)
    {
        Skia = skia;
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
    public SKTypeface? Skia { get; }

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
    public ReadOnlyMemory<byte> Table(string tag) => tag.Length != 4 || Skia is null
        ? ReadOnlyMemory<byte>.Empty
        : _tables.GetOrAdd(tag, static (name, skia) => skia.TryGetTableData(Tag(name), out var data) ? data : [], Skia);

    /// <summary>What <paramref name="glyphs"/>' tables say, read the first time it is asked.</summary>
    public static FaceTables Of(GlyphTypeface glyphs) => Held.GetValue(glyphs, Read);

    private static FaceTables Read(GlyphTypeface glyphs)
    {
        var skia = Opened(glyphs);
        var (ascent, descent) = skia is not null && Metrics(skia) is { } read ? read : Avalonia(glyphs);
        var rules = skia is not null && Ruled(skia) is { } ruled ? ruled : Ruled(glyphs);

        return new FaceTables(skia, ascent, descent, rules);
    }

    /// <summary>Where the face's post and OS/2 tables say its rules go, in ems.</summary>
    private static Rules? Ruled(SKTypeface face)
    {
        if (!face.TryGetTableData(Head, out var head) || head.Length < 20) return null;

        var em = (double)BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(18));
        if (em == 0 || !face.TryGetTableData(Post, out var post) || post.Length < 12 || !face.TryGetTableData(Os2, out var os2) || os2.Length < 30)
            return null;

        // The post table says where the top of the underline is; WPF, like every renderer, rules from its middle.
        var underlineTop = BinaryPrimitives.ReadInt16BigEndian(post.AsSpan(8));
        var underlineThickness = BinaryPrimitives.ReadInt16BigEndian(post.AsSpan(10));
        var strikeoutThickness = BinaryPrimitives.ReadInt16BigEndian(os2.AsSpan(26));
        var strikeoutTop = BinaryPrimitives.ReadInt16BigEndian(os2.AsSpan(28));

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
    private static (double Ascent, double Descent)? Metrics(SKTypeface face)
    {
        if (!face.TryGetTableData(Head, out var head) || head.Length < 20) return null;

        var em = (double)BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(18));
        if (em == 0) return null;

        (int Ascent, int Descent, int Gap)? horizontal = null;
        if (face.TryGetTableData(Hhea, out var hhea) && hhea.Length >= 10)
            horizontal = (BinaryPrimitives.ReadInt16BigEndian(hhea.AsSpan(4)), -BinaryPrimitives.ReadInt16BigEndian(hhea.AsSpan(6)),
                          BinaryPrimitives.ReadInt16BigEndian(hhea.AsSpan(8)));

        if (face.TryGetTableData(Os2, out var os2) && os2.Length >= 78)
        {
            var typographic = (BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(62)) & UseTypoMetrics) != 0;
            var typoAscent = BinaryPrimitives.ReadInt16BigEndian(os2.AsSpan(68));
            var typoDescent = -BinaryPrimitives.ReadInt16BigEndian(os2.AsSpan(70));

            if (typographic && typoAscent + typoDescent > 0)
                return Shared(typoAscent, typoDescent, BinaryPrimitives.ReadInt16BigEndian(os2.AsSpan(72)), em);

            var winAscent = BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(74));
            var winDescent = BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(76));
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

    /// <summary>
    /// The face as Skia opens it: the system's face of the same family and style where the font manager knows it, and otherwise
    /// the face read from the font's own bytes — the one of a collection whose family and style it is.
    /// </summary>
    private static SKTypeface? Opened(GlyphTypeface glyphs)
    {
        var style = new SKFontStyle((int)glyphs.Weight, (int)glyphs.Stretch,
                                    glyphs.Style == FontStyle.Normal ? SKFontStyleSlant.Upright : SKFontStyleSlant.Italic);

        if (SKFontManager.Default.MatchFamily(glyphs.FamilyName, style) is { } system
            && string.Equals(system.FamilyName, glyphs.FamilyName, StringComparison.OrdinalIgnoreCase)
            && system.FontWeight == (int)glyphs.Weight
            && (system.FontSlant == SKFontStyleSlant.Upright) == (glyphs.Style == FontStyle.Normal))
            return system;

        if (!glyphs.PlatformTypeface.TryGetStream(out var stream)) return null;

        using (stream)
        {
            var data = SKData.Create(stream);
            if (data is null) return null;

            SKTypeface? first = null;
            for (var index = 0; index < Faces(data); index++)
            {
                if (SKTypeface.FromData(data, index) is not { } face) continue;
                first ??= face;

                if (string.Equals(face.FamilyName, glyphs.FamilyName, StringComparison.OrdinalIgnoreCase)
                    && face.FontWeight == (int)glyphs.Weight
                    && (face.FontSlant == SKFontStyleSlant.Upright) == (glyphs.Style == FontStyle.Normal))
                    return face;
            }

            return first;
        }
    }

    /// <summary>How many faces a font's bytes hold: one, or as many as a collection's header says.</summary>
    private static int Faces(SKData data)
    {
        var bytes = data.AsSpan();
        if (bytes.Length < 12 || bytes[0] != (byte)'t' || bytes[1] != (byte)'t' || bytes[2] != (byte)'c' || bytes[3] != (byte)'f') return 1;

        return (int)Math.Min(64u, BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]));
    }

    private static uint Tag(string tag) => (uint)((tag[0] << 24) | (tag[1] << 16) | (tag[2] << 8) | tag[3]);
}
