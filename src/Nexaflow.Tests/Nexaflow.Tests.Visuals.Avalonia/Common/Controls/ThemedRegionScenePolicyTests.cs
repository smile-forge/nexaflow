using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Controls;

/// <summary>
/// An animated theme scene is the shell's only forever-animating surface, so it is the one thing the battery policy switches
/// off. These tests pin the two halves of that: a suppressed region realises no scene at all (rather than pausing one, which
/// would still cost a visual tree), and a region already on screen follows the policy live — which is what makes unplugging
/// the charger take effect without a restart. A window set aside hidden draws nothing, so it drops its scene the same way.
/// <para>They also pin the two things that must NOT change when it does. The <c>{Region}.Bg</c> veil is colour rather than
/// animation, so it stays either way; and a <c>StillScene.{Region}</c> backdrop draws once and then costs what that veil costs,
/// so suppressing it would reclaim nothing and lose the theme its art.</para>
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ThemedRegionScenePolicyTests
{
    /// <summary>A region whose resources carry the named backdrop keys and a <c>Window.Bg</c> veil, shown in a window with
    /// the shipped template.</summary>
    private static void WithRegion(Action<ThemedRegion, Window> test, params string[] sceneKeys) => AvaloniaSession.Run(() =>
    {
        var original = BackgroundAnimationPolicy.ScenesEnabled;
        try
        {
            var region = new ThemedRegion { Region = "Window" };
            foreach (var key in sceneKeys.DefaultIfEmpty("Scene.Window"))
                region.Resources.Add(key, SceneTemplate());
            region.Resources.Add("Window.Bg", new SolidColorBrush(Colors.Magenta));
            Themed.Showing(region, window => test(region, window));
        }
        finally
        {
            BackgroundAnimationPolicy.ScenesEnabled = original;
        }
    });

    /// <summary>A scene stand-in: any template will do, since the assertion is whether it was realised.</summary>
    private static IDataTemplate SceneTemplate() => new FuncDataTemplate<object>((_, _) => new Border { Background = Brushes.Black });

    /// <summary>The scene host inside the control template — realised only when a scene is allowed.</summary>
    private static ContentPresenter SceneHost(ThemedRegion region)
        => region.GetVisualDescendants().OfType<ContentPresenter>().SingleOrDefault(c => c.Name == "PART_Scene")
           ?? throw new AssertFailedException("ThemedRegion's template should expose a PART_Scene ContentPresenter.");

    private static Border Backdrop(ThemedRegion region)
        => region.GetVisualDescendants().OfType<Border>().SingleOrDefault(b => b.Name == "PART_Backdrop")
           ?? throw new AssertFailedException("ThemedRegion's template should expose a PART_Backdrop Border.");

    [TestMethod]
    public void ScenesEnabled_RealisesTheThemesSceneTemplate() => WithRegion((region, _) =>
    {
        BackgroundAnimationPolicy.ScenesEnabled = true;

        var host = SceneHost(region);
        Assert.IsNotNull(host.ContentTemplate, "The theme supplies Scene.Window, so it should be applied.");
        Assert.IsNotNull(host.Content, "The scene host needs non-null content for the template to realise.");
    });

    [TestMethod]
    public void ScenesSuppressed_RealisesNoSceneAtAll() => WithRegion((region, _) =>
    {
        BackgroundAnimationPolicy.ScenesEnabled = false;

        var host = SceneHost(region);
        Assert.IsNull(host.Content, "A suppressed scene must not be realised - pausing one still costs a visual tree.");
        Assert.IsNull(host.ContentTemplate, "The scene template should be dropped, not merely emptied of content.");
    });

    [TestMethod]
    public void PolicyFlip_DropsAndRebuildsTheSceneWithoutARestart() => WithRegion((region, _) =>
    {
        BackgroundAnimationPolicy.ScenesEnabled = true;
        Assert.IsNotNull(SceneHost(region).Content, "Baseline: the scene should be up before the policy flips.");

        // Unplugging the charger.
        BackgroundAnimationPolicy.ScenesEnabled = false;
        Assert.IsNull(SceneHost(region).Content, "Going on battery should drop the live scene, not wait for a restart.");

        // Plugging back in.
        BackgroundAnimationPolicy.ScenesEnabled = true;
        Assert.IsNotNull(SceneHost(region).Content, "Back on mains, the scene should come back on its own.");
    });

    [TestMethod]
    public void SuppressingScenes_LeavesTheRegionsColourVeilAlone() => WithRegion((region, _) =>
    {
        BackgroundAnimationPolicy.ScenesEnabled = false;

        var veil = Backdrop(region).Background as ISolidColorBrush;
        Assert.AreEqual(Colors.Magenta, veil?.Color, "{Region}.Bg is colour, not animation - a theme must keep its tint on battery.");
    });

    [TestMethod]
    public void StillScene_SurvivesSceneSuppression() => WithRegion((region, _) =>
    {
        BackgroundAnimationPolicy.ScenesEnabled = false;

        var host = SceneHost(region);
        Assert.IsNotNull(host.ContentTemplate, "A StillScene never animates, so suppression would reclaim nothing and cost the theme its art.");
        Assert.IsNotNull(host.Content, "The still backdrop should still be realised on battery.");
    }, "StillScene.Window");

    [TestMethod]
    public void StillScene_IsUnmovedByAPolicyFlipInEitherDirection() => WithRegion((region, _) =>
    {
        BackgroundAnimationPolicy.ScenesEnabled = true;
        var onMains = SceneHost(region).ContentTemplate;
        Assert.IsNotNull(onMains, "Baseline: the still backdrop should be up on mains.");

        BackgroundAnimationPolicy.ScenesEnabled = false;
        Assert.AreSame(onMains, SceneHost(region).ContentTemplate, "Unplugging must not disturb a still backdrop - not even by dropping and re-realising it.");

        BackgroundAnimationPolicy.ScenesEnabled = true;
        Assert.AreSame(onMains, SceneHost(region).ContentTemplate, "…nor plugging back in.");
    }, "StillScene.Window");

    /// <summary>
    /// A theme is expected to supply one key or the other, but if both arrive the still one has to win: it is the only choice
    /// that renders in both power states, so preferring the animated one would make the region go blank on battery despite
    /// the theme having shipped a backdrop that cannot.
    /// </summary>
    [TestMethod]
    public void BothKeysPresent_TheStillOneWinsSoTheRegionIsNeverBlank() => WithRegion((region, _) =>
    {
        BackgroundAnimationPolicy.ScenesEnabled = false;
        Assert.IsNotNull(SceneHost(region).Content, "With a still backdrop available, suppression must not leave the region with nothing.");
    }, "StillScene.Window", "Scene.Window");

    [TestMethod]
    public void AHiddenWindow_DropsItsAnimatedScene_AndShowingItBringsItBack() => WithRegion((region, window) =>
    {
        BackgroundAnimationPolicy.ScenesEnabled = true;
        Assert.IsNotNull(SceneHost(region).Content, "Baseline: shown, the scene is up.");

        window.Hide();
        Assert.IsNull(SceneHost(region).Content, "Hidden, nothing of it draws, so nothing of it should animate.");

        window.Show();
        Assert.IsNotNull(SceneHost(region).Content, "Shown again, the scene comes back on its own.");
    });

    [TestMethod]
    public void ACollapsedAncestor_DropsTheScene_AsAHiddenWindowDoes() => AvaloniaSession.Run(() =>
    {
        var original = BackgroundAnimationPolicy.ScenesEnabled;
        try
        {
            BackgroundAnimationPolicy.ScenesEnabled = true;
            var region = new ThemedRegion { Region = "Window" };
            region.Resources.Add("Scene.Window", SceneTemplate());
            var holder = new Border { Child = region };
            Themed.Showing(holder, _ =>
            {
                Assert.IsNotNull(SceneHost(region).Content);
                holder.IsVisible = false;
                Assert.IsNull(SceneHost(region).Content, "a region whose ancestor is collapsed draws nothing");
                holder.IsVisible = true;
                Assert.IsNotNull(SceneHost(region).Content);
            });
        }
        finally
        {
            BackgroundAnimationPolicy.ScenesEnabled = original;
        }
    });
}
