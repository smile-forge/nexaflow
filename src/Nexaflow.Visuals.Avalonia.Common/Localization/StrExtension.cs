using Avalonia.Markup.Xaml;
using Nexaflow.Localization;

namespace Nexaflow.Visuals.Avalonia.Common.Localization;

/// <summary>
/// <c>{loc:Str Help.Search.Placeholder}</c> — a UI string in the active language, resolved once as the XAML loads
/// (see <see cref="Str"/>). Declare <c>xmlns:loc="using:Nexaflow.Visuals.Avalonia.Common.Localization"</c>.
/// </summary>
public sealed class StrExtension : MarkupExtension
{
    public StrExtension() { }

    public StrExtension(string key) => Key = key;

    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Str.Get(Key);
}
