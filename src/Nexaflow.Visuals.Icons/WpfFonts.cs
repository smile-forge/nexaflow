using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;

namespace Nexaflow.Visuals.Icons;

/// <summary>
/// The faces the app ships, opened the one way: by file name, from this assembly's <c>Fonts/</c> resources, each once — the Fluent
/// icons, Bravura, which scores are drawn in, and the faces TeX sets maths in. Nothing is looked for on disk, so a face added is a
/// file added to <c>Fonts\</c> and nothing else.
/// </summary>
public sealed class WpfFonts
{
    private WpfFonts() {}

    public static readonly WpfFonts Instance = new();

    private const string FontsDirectory = "Fonts/";

    /// <summary>
    /// The assembly the faces are resources of, asked for rather than written down: a literal name goes stale the day the assembly
    /// is renamed, and every face with it.
    /// </summary>
    private static readonly string ResourceAssembly = typeof(WpfFonts).Assembly.GetName().Name ?? "Nexaflow.Visuals.Icons";

    /// <summary>Where the faces are, as a pack address; made once the pack scheme is known.</summary>
    private static readonly Uri Shelf;

    static WpfFonts()
    {
        // If the application isn't WPF, pack scheme doesn't get registered.
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (Application.ResourceAssembly == null)
        {
            Application.ResourceAssembly = Assembly.GetExecutingAssembly();
            if (!UriParser.IsKnownScheme("pack"))
                UriParser.Register(new GenericUriParser(GenericUriParserOptions.GenericAuthority), "pack", -1);
        }

        Shelf = new Uri($"pack://application:,,,/{ResourceAssembly};component/{FontsDirectory}");
    }

    private readonly ConcurrentDictionary<string, GlyphTypeface> _glyphs = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, FontFamily> _families = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, Typeface> _faces = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The face shipped as <paramref name="file"/>, its glyphs as a typesetter places them — opened once, and shared by every thread.</summary>
    /// <exception cref="InvalidOperationException">The app ships no face by that name.</exception>
    public GlyphTypeface Glyphs(string file) => _glyphs.GetOrAdd(file, static named =>
    {
        try
        {
            return new GlyphTypeface(new Uri(Shelf, named));
        }
        catch (IOException missing)
        {
            throw new InvalidOperationException($"{named} is not a face the app ships", missing);
        }
    });

    /// <summary>
    /// The family the face shipped as <paramref name="file"/> holds, named in that file — so what is set in it is cut from this
    /// face, never from a system font standing in for it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The app ships no face by that name.</exception>
    public FontFamily Family(string file) => _families.GetOrAdd(file, named =>
    {
        var glyphs = Glyphs(named);
        var family = glyphs.FamilyNames.TryGetValue(CultureInfo.GetCultureInfo("en-US"), out var english) ? english : glyphs.FamilyNames.Values.First();

        return new FontFamily(Shelf, $"./{named}#{family}");
    });

    /// <summary>The face shipped as <paramref name="file"/>, as text is set in it: its own family, style, weight and stretch.</summary>
    /// <exception cref="InvalidOperationException">The app ships no face by that name.</exception>
    public Typeface Face(string file) => _faces.GetOrAdd(file, named =>
    {
        var glyphs = Glyphs(named);

        return new Typeface(Family(named), glyphs.Style, glyphs.Weight, glyphs.Stretch);
    });
}
