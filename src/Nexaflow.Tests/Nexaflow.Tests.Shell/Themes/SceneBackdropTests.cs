using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;

using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Themes;

/// <summary>
/// The backdrops the themes draw behind the shell: every <c>Scene.*</c> and <c>StillScene.*</c> template a theme carries builds its
/// scene, and the scene lays out and paints in a window the size of a desktop one.
/// </summary>
[TestClass]
[CoversNode("theme-themed-region")]
public class SceneBackdropTests
{
    /// <summary>The themes with no backdrop: their regions are plain colour.</summary>
    private static readonly ThemeOption[] Plain = [ThemeOption.Dark, ThemeOption.Light];

    [TestMethod]
    public void EveryThemesScenes_BuildAndPaint() => HeadlessShell.Run(() =>
    {
        var app    = Application.Current!;
        var themes = new ThemeManager(app);
        try
        {
            foreach (var theme in Enum.GetValues<ThemeOption>())
            {
                themes.Apply(theme);
                var variant = NexaThemes.VariantOf(theme);
                var own     = ((ResourceInclude)app.Resources.ThemeDictionaries[variant]).Loaded;
                var scenes  = own.Keys.OfType<string>().Where(key => key.StartsWith("Scene.") || key.StartsWith("StillScene.")).ToList();

                Assert.AreEqual(!Plain.Contains(theme), scenes.Count > 0,
                    Plain.Contains(theme) ? $"{theme} is plain, yet carries {string.Join(", ", scenes)}" : $"{theme} carries no scene");

                foreach (var key in scenes)
                {
                    Assert.IsTrue(own.TryGetResource(key, variant, out var found) && found is IDataTemplate, $"{theme}'s {key} is no template");
                    var scene = ((IDataTemplate)found!).Build(null) ?? throw new AssertFailedException($"{theme}'s {key} built nothing");

                    var window = new Window { Width = 1400, Height = 900, Content = scene };
                    try
                    {
                        window.Show();
                        Assert.IsNotNull(window.CaptureRenderedFrame(), $"{theme}'s {key} painted no frame");
                        Assert.IsTrue(scene.Bounds.Width > 0 && scene.Bounds.Height > 0, $"{theme}'s {key} was laid out to nothing");
                    }
                    finally { window.Close(); }
                }
            }
        }
        finally { themes.Apply(ThemeOption.Dark); }
    });
}
