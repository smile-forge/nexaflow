using System.Collections.Concurrent;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Nexaflow.Fonts;
using SkiaSharp;
using Nexaflow.Visuals.Avalonia.Icons;
using Nexaflow.Visuals.Avalonia.Text.Fonts;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// The faces on this machine, found by the names documents give them, and by nothing else: a family the platform's font manager knows
/// by that name (its own, or one of its localized names, 宋体 for SimSun); a family a face's own name table gives it that the platform
/// files under another — Calibri Light, Arial Narrow and Segoe UI Semibold are faces of Calibri, Arial and Segoe UI to the platform, and
/// families of their own to Word; a face's PostScript name (ArialMT, Arial-BoldMT, SegoeUI), which stands for the family that face is
/// of, as Word reads it; or a family of the font files programs keep beside the installed ones (<see cref="Include"/>) — Office's cloud
/// fonts, which Word draws a document naming them in.
/// <para>
/// Avalonia answers a family it has no face of with whichever face it last matched a like name to, so what it draws for a missing
/// family depends on what was asked for before it. A name this does not hold is never handed to it: <see cref="Address"/> says how a
/// typeface names a family that is held, and nothing for one that is not.
/// </para>
/// <para>
/// Every family held is drawn from this collection, keyed <c>fonts:System</c>: the face of that family nearest the style asked for,
/// emboldened where bold is asked of a lighter face and slanted where italic is asked of an upright one, as Word draws it. Each face
/// it opens is said to be the face Skia holds (<see cref="SkiaFace.Remember"/>) — the one face of that family, weight, width and slant,
/// which the painter draws its letters from. A family the platform knows is read from the platform's list of its faces; the name
/// tables are read once, the first time a name the platform does not know is asked for — of a kept file, only its tables of names and
/// style; the file itself is read the first time a face of it is drawn.
/// </para>
/// </summary>
public sealed class SystemFaces : FontCollectionBase
{
    private static readonly Lazy<SystemFaces> Registered = new(() =>
    {
        var faces = new SystemFaces();
        FontManager.Current.AddFontCollection(faces);
        return faces;
    });

    private SystemFaces() => _names = Fresh();

    /// <summary>The one collection, known to the font manager from the moment it is first asked for.</summary>
    public static SystemFaces Instance => Registered.Value;

    /// <summary>What a family held is named under: <c>fonts:System#&lt;family&gt;</c>.</summary>
    public override Uri Key { get; } = new("fonts:System", UriKind.Absolute);

    private static readonly uint[] NamesAndStyle = [SfntTags.Name, SfntTags.Os2];

    private readonly ConcurrentDictionary<string, string?> _addresses = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<(string Family, FontStyle Style, FontWeight Weight), GlyphTypeface?> _glyphs = new();

    /// <summary>The faces the platform lists under each of its families asked for, read once a family.</summary>
    private readonly ConcurrentDictionary<string, NamedFace[]> _listed = new(StringComparer.OrdinalIgnoreCase);

    private Lazy<NameTables> _names;

    /// <summary>
    /// Takes <paramref name="files"/> — font files programs keep beside the installed faces, each opened when it is read — as faces found
    /// by their names too, where no installed face answers to the name. Made as the process starts, before the font manager is, or a
    /// document names a face; what was found before is found again.
    /// </summary>
    public static void Include(IEnumerable<Func<Stream>> files)
    {
        Volatile.Write(ref _kept, [.. files]);
        if (Registered.IsValueCreated) Registered.Value.Forget();
    }

    /// <summary>The kept font files <see cref="Include"/> took.</summary>
    private static IReadOnlyList<Func<Stream>> _kept = [];

    /// <summary>Lets go of every name found, so each is found again among what is kept now.</summary>
    private void Forget()
    {
        _names = Fresh();
        _addresses.Clear();
        _glyphs.Clear();
    }

    /// <summary>The name tables, read when a name the platform does not know is first asked for.</summary>
    private Lazy<NameTables> Fresh() => new(() => ReadNames(Volatile.Read(ref _kept)), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Whether a face on this machine answers to <paramref name="family"/>.</summary>
    public bool Holds(string family) => Address(family) is not null;

    /// <summary>
    /// How a typeface names <paramref name="family"/>: under this collection's key — the family itself where the platform or a name table
    /// knows it, the family a PostScript name stands for — and null where no face answers to it.
    /// </summary>
    public string? Address(string family) => _addresses.GetOrAdd(family, static (name, faces) => faces.Addressed(name), this);

    /// <summary>The platform's own family, which a family no face answers to is drawn in, named as <see cref="Address"/> names it.</summary>
    public string Usual => Address(SKTypeface.Default.FamilyName) ?? $"{Key.OriginalString}#{SKTypeface.Default.FamilyName}";

    public override bool TryGetGlyphTypeface(string familyName, FontStyle style, FontWeight weight, FontStretch stretch, out GlyphTypeface glyphTypeface)
    {
        var made = Faces(familyName).Length > 0
            ? _glyphs.GetOrAdd((familyName, style, weight), static (key, faces) => faces.Made(key.Family, key.Style, key.Weight), this)
            : null;
        glyphTypeface = made!;
        return made is not null;
    }

    /// <summary>
    /// <paramref name="family"/> set as <paramref name="asked"/> is, then each face it holds as itself, the most like that first: the faces of
    /// one family need not hold the same characters — Segoe UI has arrows at its regular weight that it lacks in bold.
    /// </summary>
    internal IEnumerable<Typeface> FacesLike(string family, Typeface asked)
    {
        var named = Typefaces.Family(family);
        return Faces(family)
            .OrderBy(face => face.Slant != SKFontStyleSlant.Upright == (asked.Style != FontStyle.Normal) ? 0 : 1)
            .ThenBy(face => Math.Abs(face.Weight - (int)asked.Weight))
            .Select(face => new Typeface(named, face.Slant == SKFontStyleSlant.Upright ? FontStyle.Normal : FontStyle.Italic, (FontWeight)face.Weight))
            .Prepend(new Typeface(named, asked.Style, asked.Weight, asked.Stretch));
    }

    private string? Addressed(string family)
    {
        if (PlatformKnows(family)) return $"{Key.OriginalString}#{family}";

        var names = _names.Value;
        if (names.Families.Contains(family)) return $"{Key.OriginalString}#{family}";

        return names.PostScript.GetValueOrDefault(family);
    }

    /// <summary>Whether the platform's font manager has a family by <paramref name="name"/> — its own name or a localized one.</summary>
    private static bool PlatformKnows(string name)
    {
        using var styles = SKFontManager.Default.GetFontStyles(name);
        return styles is { Count: > 0 };
    }

    /// <summary>
    /// The faces <paramref name="family"/> holds: those the platform lists under it, where it knows it, else those the name tables give
    /// it — never reading the name tables for a family the platform knows, nor for one asked for before they were read.
    /// </summary>
    private NamedFace[] Faces(string family)
    {
        var listed = _listed.GetOrAdd(family, static name => Listed(name));
        if (listed.Length > 0) return listed;

        var names = _names;
        return names.IsValueCreated ? [.. names.Value.Families[family]] : [];
    }

    /// <summary>The faces the platform lists under <paramref name="family"/>, by their style — none where it knows no such family.</summary>
    private static NamedFace[] Listed(string family)
    {
        using var styles = SKFontManager.Default.GetFontStyles(family);
        if (styles is null) return [];

        var faces = new NamedFace[styles.Count];
        for (var i = 0; i < styles.Count; i++)
        {
            var style = styles[i];
            faces[i] = new NamedFace(family, null, style.Weight, style.Width, style.Slant);
        }

        return faces;
    }

    /// <summary>
    /// The face of the named <paramref name="family"/> set in <paramref name="style"/> at <paramref name="weight"/>: its face of that
    /// slant nearest the weight, the lighter of two as near, simulated as Word simulates what the family has no face for. A face that
    /// cannot be opened gives way to the next nearest, and a family none of whose faces can be is drawn in the platform's own family, as a
    /// missing family is — never nothing, which the font manager would answer by throwing.
    /// </summary>
    private GlyphTypeface? Made(string family, FontStyle style, FontWeight weight)
    {
        var italic = style != FontStyle.Normal;
        var faces = Faces(family)
            .OrderBy(f => f.Slant != SKFontStyleSlant.Upright == italic ? 0 : 1)
            .ThenBy(f => Math.Abs(f.Weight - (int)weight))
            .ThenBy(f => f.Weight);

        foreach (var face in faces)
        {
            if (Opened(face) is not { } glyphs) continue;

            var simulated = glyphs.FontSimulations;
            if ((int)weight >= 600 && face.Weight < (int)weight) simulated |= FontSimulations.Bold;
            if (italic && face.Slant == SKFontStyleSlant.Upright) simulated |= FontSimulations.Oblique;
            if (simulated == glyphs.FontSimulations) return glyphs;

            var drawn = new GlyphTypeface(glyphs.PlatformTypeface, simulated);
            if (Simulating(face, weight, italic, SkiaFace.Of(glyphs).Typeface) is { } typeface) SkiaFace.Remember(drawn, typeface);
            return drawn;
        }

        var usual = SKTypeface.Default.FamilyName;
        return !string.Equals(family, usual, StringComparison.OrdinalIgnoreCase) && Faces(usual).Length > 0
            ? _glyphs.GetOrAdd((usual, style, weight), static (key, faces) => faces.Made(key.Family, key.Style, key.Weight), this)
            : null;
    }

    /// <summary>
    /// The typeface a face simulated bolder or slanted is drawn with: the one the system's font manager hands back for the style asked, which
    /// DirectWrite simulates as it simulates it for Word — lighter than Skia's own emboldening — where it is that face of the family; otherwise
    /// <paramref name="plain"/>, the face itself, which the painter simulates (<see cref="PaintedLetters"/>).
    /// </summary>
    private static SKTypeface? Simulating(NamedFace face, FontWeight weight, bool italic, SKTypeface? plain)
    {
        var asked = new SKFontStyle((SKFontStyleWeight)(int)weight, (SKFontStyleWidth)face.Width, italic ? SKFontStyleSlant.Italic : face.Slant);
        return SKFontManager.Default.MatchFamily(face.Family, asked) is { } simulated
               && string.Equals(simulated.FamilyName, face.Family, StringComparison.OrdinalIgnoreCase)
               && (plain is null || simulated.GlyphCount == plain.GlyphCount)
            ? simulated
            : plain;
    }

    /// <summary>
    /// <paramref name="face"/> as the platform opens it, said to be the face Skia holds: an installed face by the platform's own family and
    /// the face's style there — the face itself, which Skia's font manager hands back for that family and style too, though Avalonia may say
    /// its width otherwise than the platform listed it; a kept file's face read from the file, once.
    /// </summary>
    private static GlyphTypeface? Opened(NamedFace face)
    {
        if (face.Kept is { } kept) return kept.Value;

        var faceStyle = face.Slant switch
        {
            SKFontStyleSlant.Italic => FontStyle.Italic,
            SKFontStyleSlant.Oblique => FontStyle.Oblique,
            _ => FontStyle.Normal,
        };
        if (!FontManager.Current.SystemFonts.TryGetGlyphTypeface(face.Family!, faceStyle, (FontWeight)face.Weight, (FontStretch)face.Width, out var glyphs))
            return null;

        // The typeface Skia hands back is shared with whatever else holds that face, so it is kept and never disposed here.
        if (SKFontManager.Default.MatchFamily(face.Family, new SKFontStyle(face.Weight, face.Width, face.Slant)) is { } typeface)
            SkiaFace.Remember(glyphs, typeface);

        return glyphs;
    }

    /// <summary>A kept file's face, read whole from the file into the collection, and read again as the face Skia draws.</summary>
    private GlyphTypeface? Read(Func<Stream> open)
    {
        // Handed to the font manager, which reads the face from it, rather than closed here.
        var stream = open();
        if (!TryAddGlyphTypeface(stream, out var glyphs))
        {
            stream.Dispose();
            return null;
        }

        // Its first face, as the font manager's is.
        using (var again = open())
            if (SKTypeface.FromStream(again) is { } typeface) SkiaFace.Remember(glyphs, typeface);

        return glyphs;
    }

    /// <summary>
    /// What every installed face's name table, and every face of <paramref name="kept"/>, calls it that the platform does not: each family
    /// name it gives the face, with where the face is and its style, and its PostScript name, with the family it stands for — read once.
    /// A kept file's face whose names an installed face already answers to is passed over, as the installed face is drawn first.
    /// </summary>
    private NameTables ReadNames(IReadOnlyList<Func<Stream>> kept)
    {
        var named = new List<(string Name, NamedFace Face)>();
        var postScript = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in SKFontManager.Default.GetFontFamilies())
        {
            using var styles = SKFontManager.Default.GetFontStyles(family);
            if (styles is null) continue;

            for (var i = 0; i < styles.Count; i++)
            {
                using var typeface = styles.CreateTypeface(i);
                if (typeface is null || !typeface.TryGetTableData(SfntTags.Name, out var table)) continue;

                var names = FontNames.Read(table);
                var face = new NamedFace(family, null, typeface.FontStyle.Weight, typeface.FontStyle.Width, typeface.FontStyle.Slant);
                foreach (var name in names.Every(FontNames.Family))
                    if (!name.Equals(family, StringComparison.OrdinalIgnoreCase))
                        named.Add((name, face));
                foreach (var name in names.Every(FontNames.PostScriptName))
                    postScript.TryAdd(name, $"{Key.OriginalString}#{family}");
            }
        }

        foreach (var open in kept)
        {
            IReadOnlyList<IReadOnlyDictionary<uint, byte[]>> faces;
            try
            {
                using var stream = open();
                faces = SfntFile.ReadTables(stream, NamesAndStyle);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                continue;   // a file gone, locked or no font is no face to find
            }

            // A face of a collection past its first is opened by no reader here, so only a file's first face is taken.
            if (faces.Count == 0 || !faces[0].TryGetValue(SfntTags.Name, out var table)) continue;

            var names = FontNames.Read(table);
            var families = names.Every(FontNames.Family).Where(name => !PlatformKnows(name)).ToList();
            if (families.Count == 0) continue;

            var style = faces[0].TryGetValue(SfntTags.Os2, out var os2) ? os2 : [];
            var selection = style.Length >= 64 ? Os2Fields.Selection(style) : 0;
            var face = new NamedFace(null, new Lazy<GlyphTypeface?>(() => Read(open), LazyThreadSafetyMode.ExecutionAndPublication),
                                     style.Length >= 8 ? Os2Fields.WeightClass(style) : 400, style.Length >= 8 ? Os2Fields.WidthClass(style) : 5,
                                     (selection & Os2Fields.Italic) != 0 ? SKFontStyleSlant.Italic : (selection & Os2Fields.Oblique) != 0 ? SKFontStyleSlant.Oblique : SKFontStyleSlant.Upright);
            foreach (var name in families) named.Add((name, face));
            foreach (var name in names.Every(FontNames.PostScriptName))
                postScript.TryAdd(name, $"{Key.OriginalString}#{families[0]}");
        }

        return new NameTables(named.Distinct().ToLookup(entry => entry.Name, entry => entry.Face, StringComparer.OrdinalIgnoreCase), postScript);
    }

    /// <summary>What the faces' name tables say: the families they give, and the PostScript names with the address of each one's family.</summary>
    private sealed record NameTables(ILookup<string, NamedFace> Families, IReadOnlyDictionary<string, string> PostScript);

    /// <summary>
    /// A face of a family: an installed one by the family the platform lists it under, or a kept file's, read when it is first drawn — and
    /// its style.
    /// </summary>
    private sealed record NamedFace(string? Family, Lazy<GlyphTypeface?>? Kept, int Weight, int Width, SKFontStyleSlant Slant);
}

