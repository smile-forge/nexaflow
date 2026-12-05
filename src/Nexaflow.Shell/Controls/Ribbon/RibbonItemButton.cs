using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Utilities;

using Nexaflow.Icons;
using Nexaflow.Shell.Models;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Shell.Controls.Ribbon;

/// <summary>
/// The one visual for a ribbon button — on the ribbon, in the editor's preview and in its shape gallery — full or
/// <see cref="IsCompact"/>, in any <see cref="RibbonButtonShape"/>, with the item's own colours or the theme's.
/// <para>
/// The ribbon is on screen in every window and restyled rarely, so this is built for drawing: it reads its <see cref="Item"/>
/// directly (a weak listener re-reads it when a property changes) and hands its template plain values — no per-button bindings or
/// converters. Frame outlines are rebuilt only when the size changes; badge outlines are shared (<see cref="RibbonShapeGeometry"/>).
/// Its look is the <c>RibbonItemButton</c> style in <c>Styles.axaml</c>; its states are pseudo-classes: <c>:compact</c>, <c>:shaped</c>,
/// <c>:customFrame</c>.
/// </para>
/// </summary>
[PseudoClasses(":compact", ":shaped", ":customFrame")]
public sealed class RibbonItemButton : Button, IWeakEventSubscriber<PropertyChangedEventArgs>
{
    private const int MaxLabelChars = 14;

    private (RibbonButtonShape Shape, Size Size, bool Compact, double Stroke) _frameFor;

    protected override Type StyleKeyOverride => typeof(RibbonItemButton);

    // ── Inputs ───────────────────────────────────────────────────────────

    public static readonly StyledProperty<RibbonItem?> ItemProperty =
        AvaloniaProperty.Register<RibbonItemButton, RibbonItem?>(nameof(Item));

    public static readonly StyledProperty<bool> IsCompactProperty =
        AvaloniaProperty.Register<RibbonItemButton, bool>(nameof(IsCompact));

    public RibbonItem? Item
    {
        get => GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    /// <summary>Icon and label side by side at the smaller size, rather than stacked full height.</summary>
    public bool IsCompact
    {
        get => GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    // ── What the template draws ──────────────────────────────────────────

    public static readonly StyledProperty<IconRef> IconProperty                 = AvaloniaProperty.Register<RibbonItemButton, IconRef>(nameof(Icon));
    public static readonly StyledProperty<ShellIconRef?> IconResourceProperty   = AvaloniaProperty.Register<RibbonItemButton, ShellIconRef?>(nameof(IconResource));
    public static readonly StyledProperty<string> CaptionProperty               = AvaloniaProperty.Register<RibbonItemButton, string>(nameof(Caption));
    public static readonly StyledProperty<Geometry?> FrameGeometryProperty      = AvaloniaProperty.Register<RibbonItemButton, Geometry?>(nameof(FrameGeometry));
    public static readonly StyledProperty<Geometry?> BadgeGeometryProperty      = AvaloniaProperty.Register<RibbonItemButton, Geometry?>(nameof(BadgeGeometry));
    public static readonly StyledProperty<IBrush?> BadgeFillProperty            = AvaloniaProperty.Register<RibbonItemButton, IBrush?>(nameof(BadgeFill));
    public static readonly StyledProperty<double> BadgeSizeProperty             = AvaloniaProperty.Register<RibbonItemButton, double>(nameof(BadgeSize));
    public static readonly StyledProperty<double> FrameStrokeProperty           = AvaloniaProperty.Register<RibbonItemButton, double>(nameof(FrameStroke));
    public static readonly StyledProperty<double> BadgeStrokeProperty           = AvaloniaProperty.Register<RibbonItemButton, double>(nameof(BadgeStroke));
    public static readonly StyledProperty<bool> IsBadgeProperty                 = AvaloniaProperty.Register<RibbonItemButton, bool>(nameof(IsBadge));
    public static readonly StyledProperty<IBrush?> IconForegroundProperty       = AvaloniaProperty.Register<RibbonItemButton, IBrush?>(nameof(IconForeground));

    public IconRef Icon             => GetValue(IconProperty);
    public ShellIconRef? IconResource => GetValue(IconResourceProperty);
    public string Caption           => GetValue(CaptionProperty);
    public Geometry? FrameGeometry  => GetValue(FrameGeometryProperty);
    public Geometry? BadgeGeometry  => GetValue(BadgeGeometryProperty);
    public IBrush? BadgeFill        => GetValue(BadgeFillProperty);
    public double BadgeSize         => GetValue(BadgeSizeProperty);
    public double FrameStroke       => GetValue(FrameStrokeProperty);
    public double BadgeStroke       => GetValue(BadgeStrokeProperty);

    /// <summary>The shape is a badge behind the icon rather than a frame round the button.</summary>
    public bool IsBadge => GetValue(IsBadgeProperty);

    /// <summary>The icon's colour: on a badge the item leaves to the theme, whichever of the theme's text and page colours reads on
    /// the badge; otherwise the button's own foreground. The label, off the badge, keeps the button's.</summary>
    public IBrush? IconForeground => GetValue(IconForegroundProperty);

    /// <summary>Visible caption: cut with an ellipsis past <see cref="MaxLabelChars"/>; the tooltip has it whole.</summary>
    public static string DisplayLabel(string label)
        => label.Length > MaxLabelChars ? label[..(MaxLabelChars - 1)] + "…" : label;

    public RibbonItemButton()
    {
        ActualThemeVariantChanged += (_, _) => Apply();   // a theme default is read from the theme on screen
    }

    // ── Reading the item ─────────────────────────────────────────────────

    /// <summary>The icon's colour on a badge of the item's own colour; null where the icon follows the button's foreground — on every
    /// other shape, and on the theme's own tinted badge — through the theme's changes and the pointer's.</summary>
    private IBrush? _badgeForeground;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemProperty)
        {
            if (change.OldValue is RibbonItem old) WeakEvents.ThreadSafePropertyChanged.Unsubscribe(old, this);
            if (change.NewValue is RibbonItem item) WeakEvents.ThreadSafePropertyChanged.Subscribe(item, this);
            Apply();
        }
        else if (change.Property == IsCompactProperty)
        {
            PseudoClasses.Set(":compact", IsCompact);
            Apply();
        }
        else if (change.Property == ForegroundProperty && _badgeForeground is null)
            SetValue(IconForegroundProperty, Foreground);
    }

    void IWeakEventSubscriber<PropertyChangedEventArgs>.OnEvent(object? sender, WeakEvent ev, PropertyChangedEventArgs e) => Apply();

    private object? FindResource(object key) => this.TryFindResource(key, ActualThemeVariant, out var found) ? found : null;

    private void Apply()
    {
        if (Item is not { } item) return;

        SetValue(IconProperty, item.Icon);
        SetValue(IconResourceProperty, item.IconResource);
        SetValue(CaptionProperty, DisplayLabel(item.Label));
        ToolTip.SetTip(this, item.Label);
        // A preview names itself in markup; on the ribbon a button is found by its label.
        var id = AutomationProperties.GetAutomationId(this);
        if (string.IsNullOrEmpty(id) || id.StartsWith("Ribbon_", StringComparison.Ordinal))
            AutomationProperties.SetAutomationId(this, "Ribbon_" + item.Label);

        // Local values outrank the hover style, so an item's own colour holds under the pointer while the theme's muted default
        // brightens as it always has.
        if (item.Foreground.ToBrush() is { } foreground) Foreground = foreground;
        else if (RibbonColourSlots.EffectiveForeground(item, FindResource) is { } readable) Foreground = new ImmutableSolidColorBrush(readable);
        else if (item.IsActive) this.SetResourceReference(ForegroundProperty, "AccentBrush");
        else ClearValue(ForegroundProperty);

        var isBadge    = RibbonShapeGeometry.IsBadge(item.Shape);
        var background = item.Background.ToBrush();
        var stroke     = RibbonShapeGeometry.StrokeThickness(item.BorderWeight);

        if (!isBadge && background is not null) Background = background;
        else ClearValue(BackgroundProperty);
        PseudoClasses.Set(":customFrame", !isBadge && background is not null);

        if (item.BorderColor.ToBrush() is { } border) BorderBrush = border;
        else ClearValue(BorderBrushProperty);

        SetValue(IsBadgeProperty, isBadge);
        PseudoClasses.Set(":shaped", item.Shape != RibbonButtonShape.Standard);
        SetValue(FrameStrokeProperty, isBadge ? 0d : stroke);
        SetValue(BadgeStrokeProperty, isBadge ? stroke : 0d);
        SetValue(BadgeSizeProperty, RibbonShapeGeometry.BadgeSize(IsCompact));
        SetValue(BadgeGeometryProperty, RibbonShapeGeometry.Badge(item.Shape, IsCompact, item.BorderWeight));
        var badgeFill = isBadge ? background ?? FindResource("AccentSubtleBrush") as IBrush : null;
        SetValue(BadgeFillProperty, badgeFill);

        // The theme's own badge is a tint behind the icon, which keeps the colour every other shape gives it. A badge in the item's
        // own colour takes whichever text colour reads on it as it is painted — over the button and the strip beneath, so a
        // translucent fill is judged by what shows, not by its colour alone.
        _badgeForeground = isBadge && item.Foreground.IsDefault && background is ISolidColorBrush own
            ? new ImmutableSolidColorBrush(
                RibbonColourSlots.ReadableOn(RibbonColourSlots.Over(own, RibbonColourSlots.UnderBadge(FindResource)), FindResource))
            : null;
        SetValue(IconForegroundProperty, _badgeForeground ?? Foreground);

        UpdateFrame();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateFrame();
    }

    private void UpdateFrame()
    {
        if (Item is not { } item || Bounds.Width <= 0 || Bounds.Height <= 0) return;

        var shape = IsBadge ? RibbonButtonShape.Standard : item.Shape;
        var key   = (shape, Bounds.Size, IsCompact, FrameStroke);
        if (key == _frameFor && FrameGeometry is not null) return;

        _frameFor = key;
        SetValue(FrameGeometryProperty, RibbonShapeGeometry.Frame(shape, Bounds.Size, IsCompact, FrameStroke));
    }
}
