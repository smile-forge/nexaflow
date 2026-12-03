using Avalonia;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace Nexaflow.Visuals.Avalonia.Common.Theming;

/// <summary>
/// A property that follows a theme resource from code, as <c>{DynamicResource Key}</c> does in markup: it takes the value the
/// element finds under <paramref name="key"/> now, and again whenever the theme or the element's place changes it.
/// </summary>
public static class ResourceReferences
{
    public static void SetResourceReference(this AvaloniaObject target, AvaloniaProperty property, string key)
        => target.Bind(property, new DynamicResourceExtension(key));
}
