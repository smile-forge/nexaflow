using Avalonia.Data.Converters;
using Nexaflow.Features.SystemInfo.Models;

namespace Nexaflow.Features.SystemInfo.Views;

/// <summary>
/// Which verdict a <see cref="SystemInfoStatus"/> reads as, one converter per style class the views set on a value
/// (<c>good</c>, <c>warning</c>, <c>bad</c>); the page styles give each class its theme colour, so a theme switch
/// retints them and a plain fact keeps the text colour.
/// </summary>
public static class StatusTones
{
    public static readonly IValueConverter IsGood    = new FuncValueConverter<SystemInfoStatus, bool>(s => s == SystemInfoStatus.Good);
    public static readonly IValueConverter IsWarning = new FuncValueConverter<SystemInfoStatus, bool>(s => s == SystemInfoStatus.Warning);
    public static readonly IValueConverter IsBad     = new FuncValueConverter<SystemInfoStatus, bool>(s => s == SystemInfoStatus.Bad);
}
