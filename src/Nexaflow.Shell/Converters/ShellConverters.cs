using Avalonia.Controls;
using Avalonia.Data.Converters;
using Nexaflow.Icons;

namespace Nexaflow.Shell.Converters;

/// <summary>A share, 0 to 1, as a star width: two columns given a share and its rest divide the room between them.</summary>
public static class ShareConverters
{
    public static readonly IValueConverter Star =
        new FuncValueConverter<double, GridLength>(share => new GridLength(Math.Max(0, share), GridUnitType.Star));
}

/// <summary>How a message's severity is shown: its glyph, and whether it is drawn as a warning or an error.</summary>
public static class SeverityConverters
{
    /// <summary>The icon a message of each severity is shown with.</summary>
    public static readonly IValueConverter Glyph = new FuncValueConverter<MessageSeverity, IconRef>(severity => IconRef.Emoji(severity switch
    {
        MessageSeverity.Warning or MessageSeverity.Error => "⚠",
        MessageSeverity.Update                           => "⬆",
        _                                                => "ℹ",
    }));

    public static readonly IValueConverter IsWarning = new FuncValueConverter<MessageSeverity, bool>(s => s == MessageSeverity.Warning);

    public static readonly IValueConverter IsError = new FuncValueConverter<MessageSeverity, bool>(s => s == MessageSeverity.Error);
}
