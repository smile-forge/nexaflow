using Avalonia;
using Avalonia.Media;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Shell.Text;

/// <summary>
/// Code is coloured from the theme on whichever thread it is laid — the paper a page is printed on, a layout made in the background —
/// though the theme answers only the UI thread: the app keeps a snapshot of it for the rest, taken again as the theme changes.
/// </summary>
[TestClass]
[CoversNode("visuals-text")]
public class StylesOffTheUiThreadTests
{
    [TestMethod]
    public void ACodeColour_AskedOffTheUiThread_IsTheThemes_AndFollowsAThemeChange() => HeadlessShell.Run(() =>
    {
        var app    = Application.Current!;
        var themes = new ThemeManager(app);
        var before = themes.Current;
        try
        {
            themes.Apply(ThemeOption.Dark);
            var dark = Brush(app, "TextSwatch.Keyword");
            Assert.AreEqual(dark, OffTheUiThread(), "off the UI thread, the keyword is the dark theme's colour");

            themes.Apply(ThemeOption.Light);
            var light = Brush(app, "TextSwatch.Keyword");
            Assert.AreNotEqual(dark, light, "the two themes colour keywords apart");
            Assert.AreEqual(light, OffTheUiThread(), "and it follows the theme as it changes");
        }
        finally
        {
            themes.Apply(before);
        }
    });

    private static Color? OffTheUiThread()
        => Task.Run(() => (AvaloniaStyles.Dark.Syntax("keyword")?.Brush() as ISolidColorBrush)?.Color).GetAwaiter().GetResult();

    private static Color? Brush(Application app, string key)
        => app.TryGetResource(key, app.ActualThemeVariant, out var value) && value is ISolidColorBrush brush ? brush.Color : null;
}
