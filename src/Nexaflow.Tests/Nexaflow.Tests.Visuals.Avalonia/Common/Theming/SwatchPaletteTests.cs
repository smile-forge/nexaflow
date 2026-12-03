using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Theming;

/// <summary>
/// The swatch bank as the application's theme defines it: a token resolves through the theme variant the application is
/// showing, a token the theme lacks is grey rather than a failure mid-layout, and the picker's whole bank names a missing key.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class SwatchPaletteTests
{
    [TestMethod]
    public void ASwatch_ResolvesThroughTheApplicationsTheme() => AvaloniaSession.Run(() =>
    {
        var app = Application.Current!;
        var teal = new SolidColorBrush(Color.FromRgb(0, 128, 128));
        app.Resources["Swatch.Teal"] = teal;
        try
        {
            Assert.AreSame(teal, SwatchPalette.Resolve("Swatch.Teal"));
            Assert.AreEqual(teal.Color, ColorSpec.FromSwatch("Teal").Resolve());
            Assert.AreSame(teal, ColorSpec.FromSwatch("Teal").ToBrush());
        }
        finally
        {
            app.Resources.Remove("Swatch.Teal");
        }
    });

    [TestMethod]
    public void ASwatch_FollowsTheVariantTheApplicationShows() => AvaloniaSession.Run(() =>
    {
        var app = Application.Current!;
        var light = new SolidColorBrush(Colors.Red);
        var dark = new SolidColorBrush(Colors.DarkRed);
        var lightTokens = new ResourceDictionary { ["Swatch.Red"] = light };
        var darkTokens = new ResourceDictionary { ["Swatch.Red"] = dark };
        app.Resources.ThemeDictionaries[ThemeVariant.Light] = lightTokens;
        app.Resources.ThemeDictionaries[ThemeVariant.Dark] = darkTokens;
        var requested = app.RequestedThemeVariant;
        try
        {
            app.RequestedThemeVariant = ThemeVariant.Light;
            Assert.AreSame(light, SwatchPalette.Resolve("Swatch.Red"));

            app.RequestedThemeVariant = ThemeVariant.Dark;
            Assert.AreSame(dark, SwatchPalette.Resolve("Swatch.Red"), "a dark theme retunes the bank, and the picker shows its colour");
        }
        finally
        {
            app.RequestedThemeVariant = requested;
            app.Resources.ThemeDictionaries.Remove(ThemeVariant.Light);
            app.Resources.ThemeDictionaries.Remove(ThemeVariant.Dark);
        }
    });

    [TestMethod]
    public void ATokenTheThemeLacks_IsGrey() => AvaloniaSession.Run(() =>
    {
        Assert.AreEqual(Brushes.Gray, SwatchPalette.Resolve("Swatch.Nowhere"));
        Assert.AreEqual(Brushes.Gray, SwatchPalette.Resolve(null));
        Assert.AreEqual(Brushes.Gray, SwatchPalette.Resolve(""));
    });

    [TestMethod]
    public void TheBank_IsBuiltInItsOrder_AndAMissingKeyIsNamed() => AvaloniaSession.Run(() =>
    {
        var app = Application.Current!;
        foreach (var (key, i) in SwatchPalette.Keys.Select((key, i) => (key, i)))
            app.Resources[key] = new SolidColorBrush(Color.FromRgb((byte)(i * 20), 0x10, 0xEE));
        try
        {
            var bank = SwatchPalette.Build();
            CollectionAssert.AreEqual(SwatchPalette.Keys.ToArray(), bank.Select(option => option.Key).ToArray());
            Assert.AreEqual("#FF1410EE", bank[1].Hex);
            Assert.AreEqual("Cyan", bank[1].Name);
            Assert.AreEqual(Str.Get("Common.Swatch.Cyan"), bank[1].HueName);

            app.Resources.Remove("Swatch.Pink");
            StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => SwatchPalette.Build()).Message, "Swatch.Pink");
        }
        finally
        {
            foreach (var key in SwatchPalette.Keys) app.Resources.Remove(key);
        }
    });

    [TestMethod]
    public void AKeyOutsideTheBank_IsNamedAsItself() => Assert.AreEqual("Swatch.Mauve", SwatchPalette.HueName("Swatch.Mauve"));
}
