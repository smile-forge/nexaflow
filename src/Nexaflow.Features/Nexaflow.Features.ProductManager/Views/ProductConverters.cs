using Avalonia.Data.Converters;
using Nexaflow.Features.ProductManager.ViewModels;
using Nexaflow.Services.Initiatives.Product.Model;

namespace Nexaflow.Features.ProductManager.Views;

/// <summary>The product views' converters: a status as it is said, and the theme resource a status or a badge's tone is
/// painted with (see <see cref="Paint"/>).</summary>
public static class ProductConverters
{
    /// <summary>A <see cref="Status"/> as the pages say it (should / shouldn't / done / faulted).</summary>
    public static readonly IValueConverter StatusText =
        new FuncValueConverter<Status?, string>(s => s is { } status ? StatusInfo.Display(status) : string.Empty);

    /// <summary>The <c>Status.*</c> token a status is painted in.</summary>
    public static readonly IValueConverter StatusKey =
        new FuncValueConverter<Status?, string?>(s => s is { } status ? StatusKeyOf(status) : null);

    /// <summary>The token a row badge's tone is painted in.</summary>
    public static readonly IValueConverter ToneKey = new FuncValueConverter<RowTone, string>(t => t switch
    {
        RowTone.Danger  => "DangerBrush",
        RowTone.Warning => "WarningBrush",
        _               => "AccentBrush",
    });

    /// <summary>A count tile's number: the danger colour while there is something to see to, muted when it is zero.</summary>
    public static readonly IValueConverter AlarmKey =
        new FuncValueConverter<bool, string>(alarming => alarming ? "DangerBrush" : "TextMutedBrush");

    /// <summary>The theme resource a status is drawn with.</summary>
    public static string StatusKeyOf(Status status) => status switch
    {
        Status.Done    => "Status.Done",
        Status.Faulted => "Status.Faulted",
        Status.Should  => "Status.Should",
        _              => "Status.Shouldnt",
    };

    /// <summary>How far in a picker row is set for its depth in the outline.</summary>
    public static readonly IValueConverter Indent =
        new FuncValueConverter<int, Avalonia.Thickness>(depth => new Avalonia.Thickness(depth * 14, 0, 0, 0));

    /// <summary>True for a non-empty string.</summary>
    public static readonly IValueConverter HasText =
        new FuncValueConverter<string?, bool>(s => !string.IsNullOrEmpty(s));
}
