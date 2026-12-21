using System.Collections.Concurrent;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Platform;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// The faces the app ships, opened the one way: by file name, from this assembly's <c>Fonts/</c> assets, each once — the Fluent
/// icons, Bravura, which scores are drawn in, and the faces TeX sets maths in. Nothing is looked for on disk, so a face added is a
/// file added to <c>Fonts\</c> and nothing else.
/// <para>
/// Avalonia sets text only in a face that a collection its font manager knows holds, so the shelf is that collection: keyed
/// <c>fonts:Nexaflow</c>, made known to the font manager the first time it is asked for anything, and reading each face into
/// itself when that face is first asked for — never all at once. A family it names is cut from the face read here, so text set
/// in it is never a system font standing in for it, and a face is held once whether it is asked for by file or drawn by family.
/// </para>
/// </summary>
public sealed class AvaloniaFonts : FontCollectionBase
{
    private static readonly Lazy<AvaloniaFonts> Shelf = new(() =>
    {
        var fonts = new AvaloniaFonts();
        FontManager.Current.AddFontCollection(fonts);
        return fonts;
    });

    private AvaloniaFonts() {}

    /// <summary>The one shelf, known to the font manager from the moment it is first asked for.</summary>
    public static AvaloniaFonts Instance => Shelf.Value;

    /// <summary>
    /// The assembly the faces are assets of, asked for rather than written down: a literal name goes stale the day the assembly
    /// is renamed, and every face with it.
    /// </summary>
    private static readonly string ResourceAssembly = typeof(AvaloniaFonts).Assembly.GetName().Name ?? "Nexaflow.Visuals.Avalonia.Icons";

    /// <summary>Where the faces are, as an asset address.</summary>
    private static readonly Uri Shelved = new($"avares://{ResourceAssembly}/Fonts/");

    /// <summary>What a family on the shelf is named under: <c>fonts:Nexaflow#&lt;family&gt;</c>.</summary>
    public override Uri Key { get; } = new("fonts:Nexaflow", UriKind.Absolute);

    private readonly ConcurrentDictionary<string, Lazy<GlyphTypeface>> _glyphs = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, FontFamily> _families = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, Typeface> _faces = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The face shipped as <paramref name="file"/>, its glyphs as a typesetter places them — read once, and shared by every thread.</summary>
    /// <exception cref="InvalidOperationException">The app ships no face by that name.</exception>
    public GlyphTypeface Glyphs(string file) =>
        _glyphs.GetOrAdd(file, named => new Lazy<GlyphTypeface>(() => Read(named))).Value;

    /// <summary>
    /// The family the face shipped as <paramref name="file"/> holds, named on this shelf — so what is set in it is cut from this
    /// face, never from a system font standing in for it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The app ships no face by that name.</exception>
    public FontFamily Family(string file) =>
        _families.GetOrAdd(file, named => new FontFamily($"{Key.OriginalString}#{Glyphs(named).FamilyName}"));

    /// <summary>The face shipped as <paramref name="file"/>, as text is set in it: its own family, style, weight and stretch.</summary>
    /// <exception cref="InvalidOperationException">The app ships no face by that name.</exception>
    public Typeface Face(string file) => _faces.GetOrAdd(file, named =>
    {
        var glyphs = Glyphs(named);

        return new Typeface(Family(named), glyphs.Style, glyphs.Weight, glyphs.Stretch);
    });

    /// <summary>Reads the face shipped as <paramref name="file"/> onto the shelf, where its family is found from then on.</summary>
    private GlyphTypeface Read(string file)
    {
        var asset = new Uri(Shelved, file);
        if (!AssetLoader.Exists(asset)) throw new InvalidOperationException($"{file} is not a face the app ships");

        // Handed to the font manager, which reads the face from it, rather than closed here.
        var stream = AssetLoader.Open(asset);
        if (TryAddGlyphTypeface(stream, out var glyphs))
        {
            // The face as Skia draws it, read from the same file the font manager read it from: its first face, as the font manager's is.
            using var again = AssetLoader.Open(asset);
            if (SKTypeface.FromStream(again) is { } typeface) SkiaFace.Remember(glyphs, typeface);
            return glyphs;
        }

        stream.Dispose();
        throw new InvalidOperationException($"{file} is shipped but is not a face the font manager can read");
    }
}
