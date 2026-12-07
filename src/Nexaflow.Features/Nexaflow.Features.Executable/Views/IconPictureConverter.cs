using System;
using System.Globalization;
using System.IO;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace Nexaflow.Features.Executable.Views;

/// <summary>
/// A binary's icon, handed over as a whole <c>.ico</c>, decoded for the banner. The decoder takes the largest of the sizes the file
/// carries — classic and PNG-compressed entries alike — so the 40 px banner is scaled down from the best there is rather than up
/// from a 16 px glyph. An icon that will not decode shows nothing, which is all a malformed one is worth.
/// </summary>
public sealed class IconPictureConverter : IValueConverter
{
    public static IconPictureConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not byte[] { Length: > 0 } ico) return null;
        try
        {
            using var stream = new MemoryStream(ico, writable: false);
            return new Bitmap(stream);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("An icon is only shown.");
}
