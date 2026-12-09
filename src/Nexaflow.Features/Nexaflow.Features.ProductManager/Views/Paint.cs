using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Nexaflow.Features.ProductManager.Views;

/// <summary>
/// Paints an element from a theme resource named by a binding — <c>pv:Paint.BackgroundKey="{Binding SwatchKey}"</c> — as a
/// <c>DynamicResource</c> would if its key could be bound: the element follows the resource, so a theme change repaints it.
/// What a product row is painted in (a status, a badge's tone, a community's swatch) is a key its view-model names; the colour
/// is the theme's.
/// </summary>
public static class Paint
{
    /// <summary>The resource a <see cref="Border"/>, <see cref="Panel"/> or templated control's background follows.</summary>
    public static readonly AttachedProperty<string?> BackgroundKeyProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("BackgroundKey", typeof(Paint));

    /// <summary>The resource a <see cref="TextBlock"/> or templated control's foreground follows.</summary>
    public static readonly AttachedProperty<string?> ForegroundKeyProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("ForegroundKey", typeof(Paint));

    private static readonly AttachedProperty<IDisposable?> BackgroundFollowProperty =
        AvaloniaProperty.RegisterAttached<Control, IDisposable?>("BackgroundFollow", typeof(Paint));

    private static readonly AttachedProperty<IDisposable?> ForegroundFollowProperty =
        AvaloniaProperty.RegisterAttached<Control, IDisposable?>("ForegroundFollow", typeof(Paint));

    static Paint()
    {
        BackgroundKeyProperty.Changed.AddClassHandler<Control>((c, e) =>
            Follow(c, BackgroundFollowProperty, BackgroundOf(c), e.NewValue as string));
        ForegroundKeyProperty.Changed.AddClassHandler<Control>((c, e) =>
            Follow(c, ForegroundFollowProperty, ForegroundOf(c), e.NewValue as string));
    }

    public static string? GetBackgroundKey(Control element) => element.GetValue(BackgroundKeyProperty);
    public static void SetBackgroundKey(Control element, string? value) => element.SetValue(BackgroundKeyProperty, value);

    public static string? GetForegroundKey(Control element) => element.GetValue(ForegroundKeyProperty);
    public static void SetForegroundKey(Control element, string? value) => element.SetValue(ForegroundKeyProperty, value);

    private static void Follow(Control element, AttachedProperty<IDisposable?> follow, AvaloniaProperty<IBrush?>? target, string? key)
    {
        element.GetValue(follow)?.Dispose();
        element.SetValue(follow, null);
        if (target is null) return;

        if (string.IsNullOrEmpty(key)) { element.ClearValue(target); return; }
        element.SetValue(follow, element.Bind(target, element.GetResourceObservable(key, value => value as IBrush)));
    }

    private static AvaloniaProperty<IBrush?>? BackgroundOf(Control c) => c switch
    {
        Border           => Border.BackgroundProperty,
        Panel            => Panel.BackgroundProperty,
        TemplatedControl => TemplatedControl.BackgroundProperty,
        _                => null,
    };

    private static AvaloniaProperty<IBrush?>? ForegroundOf(Control c) => c switch
    {
        TextBlock        => TextBlock.ForegroundProperty,
        TemplatedControl => TemplatedControl.ForegroundProperty,
        _                => null,
    };
}
