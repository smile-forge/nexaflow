using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Themes;

/// <summary>
/// A control that names no theme still gets the shell's look: each control type the shell restyles has a theme keyed by its type,
/// found ahead of Fluent's in every theme, so a view that names none gets the shell's rather than Fluent's stock one. Fluent's own
/// stand for the rest, drawn in each theme's accent (<see cref="ThemeVariantTests"/>).
/// </summary>
[TestClass]
[CoversNode("theme-control-styles")]
public class ShellControlThemeTests
{
    [TestMethod]
    [DataRow(typeof(ComboBox))]
    [DataRow(typeof(ComboBoxItem))]
    [DataRow(typeof(ToggleSwitch))]
    [DataRow(typeof(ScrollBar))]
    [DataRow(typeof(ScrollViewer))]
    public void AControlNamingNoTheme_GetsTheShells_InEveryTheme(Type control) => HeadlessShell.Run(() =>
    {
        var app    = Application.Current!;
        var fluent = app.Styles.OfType<FluentTheme>().Single();
        var themes = new ThemeManager(app);
        try
        {
            foreach (var theme in Enum.GetValues<ThemeOption>())
            {
                themes.Apply(theme);
                var variant = NexaThemes.VariantOf(theme);

                Assert.IsTrue(app.TryGetResource(control, variant, out var found) && found is ControlTheme,
                    $"{theme}: no theme for {control.Name} at all");
                fluent.TryGetResource(control, variant, out var stock);
                Assert.AreNotSame(stock, found, $"{theme}: a {control.Name} naming no theme gets Fluent's, not the shell's");
            }
        }
        finally { themes.Apply(ThemeOption.Dark); }
    });
}
