using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace Nexaflow.Features.Network.Views;

/// <summary>
/// A device's icon, from the encoded picture discovery already fetched through the guard: decoded once per picture, at the
/// size a row draws it, and null for octets that are not a picture — a device may serve anything at the address it
/// advertised.
/// </summary>
/// <remarks>
/// Kept by the octets themselves, which the graph holds as long as it knows the device, so a row the grid recycles or a sweep
/// rebuilds draws the picture already decoded rather than decoding it again.
/// </remarks>
public sealed class DeviceIconConverter : IValueConverter
{
    /// <summary>Twice the 20 px a row draws, so the picture stays sharp at 200 % scaling.</summary>
    private const int DecodedWidth = 40;

    private readonly ConditionalWeakTable<byte[], Bitmap?> _decoded = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is byte[] { Length: > 0 } octets ? _decoded.GetValue(octets, Decode) : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static Bitmap? Decode(byte[] octets)
    {
        try
        {
            using var stream = new MemoryStream(octets, writable: false);
            return Bitmap.DecodeToWidth(stream, DecodedWidth, BitmapInterpolationMode.HighQuality);
        }
        catch (Exception)
        {
            // Not a picture, or not one this platform decodes: the row shows no icon rather than failing to draw.
            return null;
        }
    }
}
