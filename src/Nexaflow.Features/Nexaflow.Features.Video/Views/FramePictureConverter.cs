using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace Nexaflow.Features.Video.Views;

/// <summary>
/// A still taken from the video, handed over as the PNG libVLC encoded it, decoded for the place it is shown. The parameter is
/// the width, in pixels, to decode to — twice the box's, for a sharp picture on a high-DPI screen; without one it is decoded
/// whole. A still that will not decode shows nothing, and what is behind it shows through.
/// </summary>
public sealed class FramePictureConverter : IValueConverter
{
    public static FramePictureConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not byte[] { Length: > 0 } png) return null;
        try
        {
            using var stream = new MemoryStream(png, writable: false);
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
        throw new NotSupportedException("A still is only shown.");
}
