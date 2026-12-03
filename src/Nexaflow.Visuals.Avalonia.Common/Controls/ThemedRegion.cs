using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// Wraps a UI region with up to two theme-supplied layers behind its content, resolved by the
/// region's name from the active theme's resources:
/// <list type="bullet">
///   <item><c>Scene.{Region}</c> — an optional <see cref="IDataTemplate"/> rendering a living
///   backdrop (an <see cref="AnimatedScene"/>, a shader, etc.). Bottom layer. Switched off wholesale by the
///   battery policy, since forever-animating is what makes it worth reclaiming.</item>
///   <item><c>StillScene.{Region}</c> — the same bottom layer for a backdrop that draws once and
///   never animates. Never battery-gated: cached as a texture it costs what the colour veil below
///   costs, so dropping it would lose the theme's art and save nothing.</item>
///   <item><c>{Region}.Bg</c> — an optional <see cref="IBrush"/> veil/tint over the scene. Middle
///   layer.</item>
/// </list>
/// The region's actual content sits on top, untouched. A "Pro" theme (Dark/Light) that supplies
/// neither key renders identically to having no wrapper — no scene, a transparent veil, no layout change —
/// while an immersive theme can drop a scene behind the exact region it names. Because the layers
/// are keyed per region, two regions (e.g. the AI bar vs the page area) can be themed independently
/// without either feature code or the shell knowing what art a theme chose. Its template is
/// <c>Themes/Generic.axaml</c>'s.
/// </summary>
[TemplatePart("PART_Scene", typeof(ContentPresenter))]
[TemplatePart("PART_Backdrop", typeof(Border))]
public class ThemedRegion : ContentControl
{
    public static readonly StyledProperty<string?> RegionProperty =
        AvaloniaProperty.Register<ThemedRegion, string?>(nameof(Region));

    /// <summary>
    /// The regions on screen, so one whose window is hidden or whose ancestor is collapsed hears of it: Avalonia keeps its own
    /// notice of a change in effective visibility to itself, so every visibility change is checked against the few regions
    /// there are.
    /// </summary>
    private static readonly HashSet<ThemedRegion> OnScreen = [];

    private Border? _backdrop;
    private ContentPresenter? _scene;

    static ThemedRegion() => IsVisibleProperty.Changed.AddClassHandler<Visual>(OnAnyVisibilityChanged);

    public ThemedRegion()
    {
        // The policy subscribe is idempotent and made from both here and attaching: a region built but never shown still
        // tracks the policy, and one re-parented after leaving the tree picks the handler back up.
        SubscribeToAnimationPolicy();
        // A theme switch swaps the resources the layers are looked up in.
        ActualThemeVariantChanged += (_, _) => ApplyRegion();
    }

    /// <summary>Region key driving the <c>Scene.{Region}</c> / <c>{Region}.Bg</c> lookups,
    /// e.g. "Page" or "AiBar".</summary>
    public string? Region
    {
        get => GetValue(RegionProperty);
        set => SetValue(RegionProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == RegionProperty) ApplyRegion();
    }

    // Resources may not be reachable until the control is in the live tree; re-resolve then.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        OnScreen.Add(this);
        SubscribeToAnimationPolicy();
        ApplyRegion();
    }

    // Dropping the handler on leaving is what keeps a static event from outliving the region that subscribed to it.
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        OnScreen.Remove(this);
        BackgroundAnimationPolicy.Changed -= OnAnimationPolicyChanged;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _backdrop = e.NameScope.Find<Border>("PART_Backdrop");
        _scene    = e.NameScope.Find<ContentPresenter>("PART_Scene");
        ApplyRegion();
    }

    private void SubscribeToAnimationPolicy()
    {
        BackgroundAnimationPolicy.Changed -= OnAnimationPolicyChanged;
        BackgroundAnimationPolicy.Changed += OnAnimationPolicyChanged;
    }

    // The policy can flip from a system power-state thread, so hop to the UI thread before touching the visual tree.
    private void OnAnimationPolicyChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess()) ApplyRegion();
        else                                   Dispatcher.UIThread.Post(ApplyRegion);
    }

    /// <summary>A hidden window (one set aside out of sight) or a collapsed region draws nothing, so it animates nothing either.</summary>
    private static void OnAnyVisibilityChanged(Visual changed, AvaloniaPropertyChangedEventArgs e)
    {
        foreach (var region in OnScreen.ToArray())
            if (ReferenceEquals(changed, region) || changed.IsVisualAncestorOf(region))
                region.ApplyRegion();
    }

    private void ApplyRegion()
    {
        if (_backdrop is null || _scene is null || string.IsNullOrEmpty(Region)) return;

        _backdrop.Background = Find($"{Region}.Bg") as IBrush ?? Brushes.Transparent;

        // Two backdrop keys, and what separates them is precisely what the power policy is entitled to take away.
        //
        // Scene.{Region} animates forever, which is the whole reason the shell can switch it off at all. A suppressed one is
        // DROPPED rather than paused: the scene leaves the tree, stops its frames and clears its visuals, leaving exactly what a
        // theme with no scene key renders. Pausing would keep a large blended visual tree alive for no benefit.
        //
        // StillScene.{Region} draws once and never animates: cached, it is a static texture costing what the flat {Region}.Bg
        // veil beside it already costs — and that veil is left alone on battery for the same reason. There is nothing there to
        // reclaim, so it is never gated. A theme supplies one key or the other; a still backdrop wins if both are present,
        // being the one that survives either state.
        //
        // A region on screen but not visible — its window hidden, or the region collapsed — draws nothing, so its animated scene
        // is dropped the same way until it is visible again. One in no window at all is taken as shown: there is nothing to say
        // it is not.
        var backdrop = Find($"StillScene.{Region}") as IDataTemplate
                       ?? (BackgroundAnimationPolicy.ScenesEnabled && IsShown ? Find($"Scene.{Region}") as IDataTemplate : null);

        if (backdrop is not null)
        {
            _scene.ContentTemplate = backdrop;
            _scene.Content         = Region;   // any non-null value realises the template
        }
        else
        {
            _scene.Content         = null;
            _scene.ContentTemplate = null;
        }
    }

    private object? Find(string key) => this.TryFindResource(key, ActualThemeVariant, out var found) ? found : null;

    /// <summary>False only for a region on screen that is not visible: its window hidden, or it or an ancestor collapsed.</summary>
    private bool IsShown => TopLevel.GetTopLevel(this) is null || this.GetSelfAndVisualAncestors().All(visual => visual.IsVisible);
}
