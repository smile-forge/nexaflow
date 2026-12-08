using System;
using System.Globalization;
using System.IO;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace Nexaflow.Features.Audio.Views;

/// <summary>
/// A track's cover, handed over as the encoded picture its file holds, decoded for the box it is shown in. The parameter is the
/// width, in pixels, to decode to — twice the box's, for a sharp picture on a high-DPI screen — so a 3000-pixel scan embedded in an
/// MP3 is not held whole for a 120-pixel square. A cover that will not decode shows nothing, and the box's placeholder shows through.
/// </summary>
public sealed class CoverArtConverter : IValueConverter
{
    public static CoverArtConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not byte[] { Length: > 0 } picture) return null;
        try
        {
            using var stream = new MemoryStream(picture, writable: false);
            return int.TryParse(parameter as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var width) && width > 0
                ? Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.HighQuality)
                : new Bitmap(stream);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("A cover is only shown.");
}
