using System.Xml.Linq;

using Avalonia;
using Avalonia.Media;
using Avalonia.Themes.Fluent;

using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Themes;

/// <summary>
/// The themes as Avalonia theme variants: each one shown live, Fluent given its accent, and every key the WPF shell's themes
/// define found under it — so a view ported from Core finds each brush and template it names, in every theme.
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

    [TestMethod]
    public void EveryKeyTheWpfThemesDefine_IsFoundUnderTheSameTheme() => HeadlessShell.Run(() =>
    {
        var app     = Application.Current!;
        var themes  = new ThemeManager(app);
        var wpf     = Path.Combine(TestSampleData.RepoRoot, "src", "Nexaflow.Core", "Themes");
        var tokens  = KeysOf(Path.Combine(wpf, "Tokens.xaml"));
        var missing = new List<string>();
        try
        {
            foreach (var theme in Themes)
            {
                themes.Apply(theme);
                var variant = NexaThemes.VariantOf(theme);
                var keys    = KeysOf(Path.Combine(wpf, $"Colors.{theme}.xaml"))
                    .Concat(tokens)
                    .Concat(KeysOf(Path.Combine(wpf, $"Theme.{theme}.xaml")))
                    .Distinct();
                missing.AddRange(keys.Where(key => !app.TryGetResource(key, variant, out _)).Select(key => $"{theme}: {key}"));
            }
        }
        finally { themes.Apply(ThemeOption.Dark); }

        Assert.AreEqual(0, missing.Count, "keys the WPF themes define that the Avalonia themes do not:\n" + string.Join("\n", missing));
    });

    /// <summary>The keys a WPF resource dictionary defines at its top level.</summary>
    private static List<string> KeysOf(string file)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return XDocument.Load(file).Root!.Elements().Select(entry => (string?)entry.Attribute(x + "Key")).OfType<string>().ToList();
    }
}
