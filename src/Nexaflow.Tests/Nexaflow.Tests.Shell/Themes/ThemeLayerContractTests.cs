using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;

using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Themes;

/// <summary>
/// The two things a new theme silently gets wrong, asked of each theme as the app shows it.
/// <list type="bullet">
///   <item>A palette missing one of the layer-1 contract keys, or declaring one as the wrong kind of thing, only fails where that key
///         is bound — which can be a view nobody opens for weeks.</item>
///   <item>A backdrop reaches the shell through one key, which <c>ThemedRegion</c> realises only as a data template; an immersive
///         theme that loses it, or names it as anything else, still loads and still themes, and renders flat.</item>
/// </list>
/// </summary>
[TestClass]
[CoversNode("themes")]
public class ThemeLayerContractTests
{
    /// <summary>Layer 1's contract: the key, and what every theme must declare it as.</summary>
    private static readonly (string Key, Type Kind)[] BasePalette =
    [
        ("BgColor",          typeof(Color)), ("SurfaceColor",     typeof(Color)),
        ("Surface2Color",    typeof(Color)), ("BorderColor",      typeof(Color)),
        ("BorderLightColor", typeof(Color)), ("AccentColor",      typeof(Color)),
        ("Accent2Color",     typeof(Color)), ("TextColor",        typeof(Color)),
        ("TextMutedColor",   typeof(Color)), ("DeepBgColor",      typeof(Color)),

        ("BgBrush",          typeof(ISolidColorBrush)), ("SurfaceBrush",     typeof(ISolidColorBrush)),
        ("Surface2Brush",    typeof(ISolidColorBrush)), ("BorderBrush",      typeof(ISolidColorBrush)),
        ("BorderLightBrush", typeof(ISolidColorBrush)), ("AccentBrush",      typeof(ISolidColorBrush)),
        ("Accent2Brush",     typeof(ISolidColorBrush)), ("TextBrush",        typeof(ISolidColorBrush)),
        ("TextMutedBrush",   typeof(ISolidColorBrush)), ("DeepBgBrush",      typeof(ISolidColorBrush)),

        ("AccentGradientBrush", typeof(ILinearGradientBrush)), ("BarGradientBrush", typeof(ILinearGradientBrush)),

        ("TopBarHeight",      typeof(GridLength)), ("TabBarHeight", typeof(GridLength)),
        ("InteractionHeight", typeof(GridLength)),
    ];

    /// <summary>What <paramref name="key"/> resolves to under <paramref name="theme"/>, as a window shown in it finds it.</summary>
    private static object? Under(ThemeOption theme, string key)
    {
        var app = Application.Current!;
        return app.TryGetResource(key, NexaThemes.VariantOf(theme), out var value) ? value : null;
    }

    private static void InEveryTheme(Action<ThemeOption> check)
    {
        var themes = new ThemeManager(Application.Current!);
        try
        {
            foreach (var theme in Enum.GetValues<ThemeOption>())
            {
                themes.Apply(theme);
                check(theme);
            }
        }
        finally { themes.Apply(ThemeOption.Dark); }
    }

    [TestMethod]
    public void EveryTheme_SuppliesTheWholeBasePalette() => HeadlessShell.Run(() =>
    {
        var wrong = new List<string>();
        InEveryTheme(theme =>
        {
            foreach (var (key, kind) in BasePalette)
                if (Under(theme, key) is not { } value) wrong.Add($"{theme} does not supply {key}");
                else if (!kind.IsInstanceOfType(value)) wrong.Add($"{theme} supplies {key} as {value.GetType().Name}, not {kind.Name}");
        });

        Assert.AreEqual(0, wrong.Count, string.Join("\n", wrong));
    });

    /// <summary>
    /// The immersive themes are the ones whose whole point is a backdrop, and it reaches the shell through exactly one key. Named
    /// individually because "has a Scene.Window" is what makes each of them immersive rather than plain.
    /// </summary>
    [TestMethod]
    [DataRow(ThemeOption.Arctic)]
    [DataRow(ThemeOption.Desert)]
    [DataRow(ThemeOption.Ocean)]
    [DataRow(ThemeOption.Sunny)]
    [DataRow(ThemeOption.Nature)]
    [DataRow(ThemeOption.Sandstone)]
    [DataRow(ThemeOption.Gothic)]
    public void ImmersiveTheme_SuppliesAWindowScene(ThemeOption theme) => HeadlessShell.Run(() =>
        Assert.IsInstanceOfType<IDataTemplate>(Under(theme, "Scene.Window"),
            $"{theme} supplies no Scene.Window template — ThemedRegion realises nothing else, and the theme would render flat"));

    /// <summary>
    /// Flowers is immersive too, but its plate never animates — so it reaches the shell through <c>StillScene.Window</c>, the key
    /// <c>ThemedRegion</c> does not put behind the battery gate. Both halves are asserted, and the second is the one that matters:
    /// moving the plate to <c>Scene.Window</c> would still load, still theme and still look right on mains, and would blank the
    /// backdrop the moment the machine came off the charger.
    /// </summary>
    [TestMethod]
    [DataRow(ThemeOption.Flowers)]
    public void StillTheme_SuppliesAStillWindowScene_AndNotAnAnimatedOne(ThemeOption theme) => HeadlessShell.Run(() =>
    {
        Assert.IsInstanceOfType<IDataTemplate>(Under(theme, "StillScene.Window"), $"{theme} supplies no StillScene.Window — it would render flat");
        Assert.IsNull(Under(theme, "Scene.Window"),
            $"{theme} supplies Scene.Window, which the battery policy suppresses: a backdrop that does not animate belongs on StillScene.Window");
    });

    [TestMethod]
    [DataRow(ThemeOption.Dark)]
    [DataRow(ThemeOption.Light)]
    public void APlainTheme_HasNoBackdrop(ThemeOption theme) => HeadlessShell.Run(() =>
    {
        Assert.IsNull(Under(theme, "Scene.Window"));
        Assert.IsNull(Under(theme, "StillScene.Window"));
    });
}
