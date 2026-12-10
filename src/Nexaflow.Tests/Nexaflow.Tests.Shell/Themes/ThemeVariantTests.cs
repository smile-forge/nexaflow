using System.Xml.Linq;

using Avalonia;
using Avalonia.Media;
using Avalonia.Themes.Fluent;

using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Themes;

/// <summary>
/// The themes as Avalonia theme variants: each one shown live, and Fluent given its accent.
/// </summary>
[TestClass]
[CoversNode("theme-system")]
public class ThemeVariantTests
{
    private static readonly ThemeOption[] Themes = Enum.GetValues<ThemeOption>();

    [TestMethod]
    public void EveryTheme_IsShownLive_AndFluentDrawsInItsAccent() => HeadlessShell.Run(() =>
    {
        var app    = Application.Current!;
        var themes = new ThemeManager(app);
        var fluent = app.Styles.OfType<FluentTheme>().Single();
        try
        {
            foreach (var theme in Themes)
            {
                themes.Apply(theme);
                var variant = NexaThemes.VariantOf(theme);

                Assert.AreEqual(variant, app.ActualThemeVariant, $"{theme} is not the variant shown");
                Assert.IsTrue(app.TryGetResource("AccentColor", variant, out var accent) && accent is Color, $"{theme} names no accent");
                Assert.AreEqual((Color)accent!, fluent.Palettes[variant.InheritVariant ?? variant].Accent,
                    $"Fluent's controls are not drawn in {theme}'s accent");
            }
        }
        finally { themes.Apply(ThemeOption.Dark); }
    });
}
