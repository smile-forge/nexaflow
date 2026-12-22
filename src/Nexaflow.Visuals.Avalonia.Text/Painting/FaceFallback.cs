using System.Collections.Concurrent;
using System.Globalization;
using Avalonia.Media;
using Nexaflow.Visuals.Avalonia.Text.Fonts;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// The face a character is set in where the face asked for has no glyph for it — chosen here rather than left to Avalonia's type engine,
/// which answers from whichever fonts it has already opened, so the same words would come out in another face, and at another width,
/// depending on what was set before them. Here the answer depends on the face asked for, the culture and the character alone: the face
/// itself where it has the character, else the first of the families it names that has it, else the face the system's own fallback
/// gives (Skia's font manager — DirectWrite's fallback on Windows, which is what WPF's composite fonts come to there).
/// </summary>
internal sealed class FaceFallback
{
    private static readonly ConcurrentDictionary<Typeface, FaceFallback> Known = new();

    private readonly Typeface _asked;
    private readonly GlyphTypeface? _own;
    private readonly (Typeface Typeface, GlyphTypeface Glyphs)[] _named;
    private readonly ConcurrentDictionary<(int Codepoint, string Culture), Typeface> _found = new();

    private FaceFallback(Typeface asked)
    {
        _asked = asked;
        _own = FontManager.Current.TryGetGlyphTypeface(asked, out var own) ? own : null;
        _named = [.. Named(asked, _own)];
    }

    /// <summary>The fallback for <paramref name="asked"/>, made once for each face.</summary>
    public static FaceFallback Of(Typeface asked) => Known.GetOrAdd(asked, static face => new FaceFallback(face));

    /// <summary>
    /// The face <paramref name="codepoint"/> is set in, in <paramref name="culture"/>: the face asked for where it has it — and where no face
    /// on the system has it either, so it is drawn as that face draws a character it lacks.
    /// </summary>
    public Typeface For(int codepoint, CultureInfo culture)
    {
        if (_own is null || _own.CharacterToGlyphMap.ContainsGlyph(codepoint)) return _asked;

        return _found.GetOrAdd((codepoint, culture.Name), static (key, fallback) => fallback.Found(key.Codepoint, key.Culture), this);
    }

    private Typeface Found(int codepoint, string culture)
    {
        foreach (var (typeface, named) in _named)
            if (named.CharacterToGlyphMap.ContainsGlyph(codepoint)) return typeface;

        var slant = _asked.Style switch
        {
            FontStyle.Italic => SKFontStyleSlant.Italic,
            FontStyle.Oblique => SKFontStyleSlant.Oblique,
            _ => SKFontStyleSlant.Upright,
        };

        // The typeface Skia hands back is shared with whatever else holds that font, so it is read and left alone, never disposed.
        var system = SKFontManager.Default.MatchCharacter(_asked.FontFamily.FamilyNames.PrimaryFamilyName, (int)_asked.Weight, (int)_asked.Stretch, slant,
                                                          culture.Length > 0 ? [culture] : [], codepoint);
        if (system?.FamilyName is not { Length: > 0 } family) return _asked;

        foreach (var typeface in SystemFaces.Instance.FacesLike(family, _asked))
            if (FontManager.Current.TryGetGlyphTypeface(typeface, out var glyphs) && glyphs.CharacterToGlyphMap.ContainsGlyph(codepoint)) return typeface;

        return _asked;
    }

    /// <summary>Each family a face naming several names after the first it opens as — each as a face of its own, in the order named.</summary>
    private static IEnumerable<(Typeface Typeface, GlyphTypeface Glyphs)> Named(Typeface asked, GlyphTypeface? own)
    {
        var names = asked.FontFamily.FamilyNames;
        if (!names.HasFallbacks) yield break;

        var from = asked.FontFamily.Key?.BaseUri;

        foreach (var name in names)
        {
            // A name no face on this machine answers to is passed over, not opened as the platform's default ahead of its fallback.
            if (from is null && !SystemFaces.Instance.Holds(name)) continue;

            var family = from is null ? Typefaces.Family(name) : new FontFamily(from, name);
            var typeface = new Typeface(family, asked.Style, asked.Weight, asked.Stretch);

            if (FontManager.Current.TryGetGlyphTypeface(typeface, out var glyphs) && !ReferenceEquals(glyphs, own)) yield return (typeface, glyphs);
        }
    }
}
