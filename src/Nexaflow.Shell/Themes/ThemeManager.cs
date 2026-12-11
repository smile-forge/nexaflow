using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Themes.Fluent;

namespace Nexaflow.Shell.Themes;

/// <summary>
/// The application's themes as Avalonia theme variants. Each theme's dictionary is loaded the first time it is shown and kept; it
/// is made of layers whose order encodes precedence (earliest = lowest):
/// <list type="number">
///   <item><c>Colors.&lt;theme&gt;.axaml</c> — the raw palette.</item>
///   <item><c>Tokens.axaml</c> — region tokens (<c>{Region}.{Role}</c>) defaulting to that palette.</item>
///   <item>the theme's own region overrides and <c>Scene.*</c> templates — the entries of <c>&lt;theme&gt;.axaml</c> itself, which
///   Avalonia finds before anything merged beneath them (none for plain themes).</item>
/// </list>
/// Fluent, the base the shell's own looks sit on, has palettes for its own Light and Dark only, fixed once it has loaded but for
/// what a theme hands it: a theme draws Fluent's controls in the palette of the variant it inherits, with its own accent and its
/// own text colour as Fluent's base, so the controls Nexaflow does not restyle still answer to the theme and their words match
/// the text around them.
/// It is put in the application's theme dictionaries under the theme's variant, which outranks the application's merged
/// dictionaries — where feature contributions go, so a theme can override any contributed key by name, as on WPF. Switching
/// theme is choosing the variant: every reference to a theme key is dynamic, so open windows follow at once.
/// </summary>
public sealed class ThemeManager(Application app)
{
    private static readonly Uri Base = new($"avares://{typeof(ThemeManager).Assembly.GetName().Name}/Themes/");

    /// <summary>The contributions merged now, by address, so a re-apply adds and removes only what changed.</summary>
    private readonly Dictionary<Uri, ResourceInclude> _contributions = [];

    /// <summary>The theme on screen.</summary>
    public ThemeOption Current { get; private set; } = ThemeOption.Dark;

    /// <summary>Shows <paramref name="theme"/>: its dictionary built if this is its first showing, then its variant chosen.</summary>
    public void Apply(ThemeOption theme)
    {
        var variant = NexaThemes.VariantOf(theme);
        if (!app.Resources.ThemeDictionaries.ContainsKey(variant))
            app.Resources.ThemeDictionaries[variant] = Build(theme);

        var fluent = app.Styles.OfType<FluentTheme>().FirstOrDefault();
        if (fluent is not null && fluent.Palettes.TryGetValue(variant.InheritVariant ?? variant, out var palette))
        {
            palette.Accent = ColourNamed(theme, "AccentColor");
            palette.BaseHigh = ColourNamed(theme, "TextColor");
        }

        Current = theme;
        app.RequestedThemeVariant = variant;
    }

    /// <summary>Merges the feature dictionaries at <paramref name="contributions"/>, below every theme, and drops any no longer
    /// named.</summary>
    public void ApplyContributions(IReadOnlyList<Uri> contributions)
    {
        var wanted = contributions.ToHashSet();
        foreach (var gone in _contributions.Keys.Where(uri => !wanted.Contains(uri)).ToList())
        {
            app.Resources.MergedDictionaries.Remove(_contributions[gone]);
            _contributions.Remove(gone);
        }

        foreach (var uri in contributions)
        {
            if (_contributions.ContainsKey(uri)) continue;
            var include = new ResourceInclude(uri) { Source = uri };
            app.Resources.MergedDictionaries.Add(include);
            _contributions[uri] = include;
        }
    }

    /// <summary>The colours the theme picker shows a theme by — its background, surfaces, accents and text.</summary>
    public IReadOnlyList<Color> Swatches(ThemeOption theme)
    {
        var palette = ColoursOf(theme);
        return SwatchKeys.Select(key => palette.TryGetResource(key, NexaThemes.VariantOf(theme), out var found) && found is Color c ? c : (Color?)null)
                         .OfType<Color>()
                         .ToList();
    }

    private static readonly string[] SwatchKeys =
        ["BgColor", "SurfaceColor", "Surface2Color", "AccentColor", "Accent2Color", "TextColor"];

    /// <summary>The theme's whole dictionary: <c>Themes/&lt;theme&gt;.axaml</c>, which merges its three layers as it is compiled, so a
    /// token or an override refers to the palette beneath it statically.</summary>
    private static ResourceInclude Build(ThemeOption theme) => new(Base) { Source = new Uri(Base, $"{theme}.axaml") };

    /// <summary>The theme's palette alone: <c>Colors.&lt;theme&gt;.axaml</c>.</summary>
    private static IResourceProvider ColoursOf(ThemeOption theme)
        => new ResourceInclude(Base) { Source = new Uri(Base, $"Colors.{theme}.axaml") };

    /// <summary>The colour <paramref name="theme"/>'s palette names <paramref name="key"/> — what Fluent is handed to draw its
    /// controls in: the accent, and the text colour as its base.</summary>
    private static Color ColourNamed(ThemeOption theme, string key)
        => ColoursOf(theme).TryGetResource(key, NexaThemes.VariantOf(theme), out var found) && found is Color colour
            ? colour
            : throw new InvalidOperationException($"The {theme} palette names no {key}.");
}
