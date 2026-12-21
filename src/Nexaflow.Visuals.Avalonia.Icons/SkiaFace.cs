using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Nexaflow.Fonts;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// A face as Skia holds it, and the bytes of its tables, which Nexaflow.Fonts reads. Opened once a face and kept for as long as the face is;
/// each table is read the first time it is asked for, which is a handful of times a document.
/// </summary>
public sealed class SkiaFace
{
    private static readonly ConditionalWeakTable<GlyphTypeface, SkiaFace> Held = [];

    private readonly ConcurrentDictionary<string, byte[]> _tables = new(StringComparer.Ordinal);

    private SkiaFace(SKTypeface? typeface) => Typeface = typeface;

    /// <summary>The face as Skia holds it, or null where Skia could not open it — no outline is cut from it, and its tables are empty.</summary>
    public SKTypeface? Typeface { get; }

    /// <summary>The face <paramref name="glyphs"/> is, as Skia holds it, opened the first time it is asked for.</summary>
    public static SkiaFace Of(GlyphTypeface glyphs) => Held.GetValue(glyphs, static face => new SkiaFace(Opened(face)));

    /// <summary>
    /// The bytes of the table <paramref name="tag"/> as the font holds them, read once; empty where the font has no such table or could not be
    /// opened.
    /// </summary>
    public ReadOnlyMemory<byte> Table(string tag) => tag.Length != 4 || Typeface is null
        ? ReadOnlyMemory<byte>.Empty
        : _tables.GetOrAdd(tag, static (name, skia) => skia.TryGetTableData(SfntTags.Of(name), out var data) ? data : [], Typeface);
    /// <summary>
    /// The face as Skia opens it, for a face nothing said it of (<see cref="Remember"/>): the system's face of the same family and style
    /// where the font manager knows it, and otherwise the face read from the font's own bytes — the one of a collection whose family and
    /// style it is.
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

    /// <summary>
    /// Records that <paramref name="glyphs"/> is <paramref name="typeface"/> — said by whatever opened the face, which knows which face it opened,
    /// so the face is never looked for again by its names, which a face of the same family and style but another width would also answer to.
    /// </summary>
    public static void Remember(GlyphTypeface glyphs, SKTypeface typeface) => Held.AddOrUpdate(glyphs, new SkiaFace(typeface));
}
