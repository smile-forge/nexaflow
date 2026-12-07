using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace Nexaflow.Features.Notebook.Views;

/// <summary>
/// A picture a cell's output carries (<see cref="Models.NotebookOutput.Picture"/>) as one the page can draw: decoded once for as long as the
/// output is kept, however often the list makes the cell again as it scrolls; nothing where the bytes are not a picture.
/// </summary>
public sealed class OutputPicture : IValueConverter
{
    /// <summary>The one there need ever be: what it keeps is keyed by the bytes themselves.</summary>
    public static OutputPicture Instance { get; } = new();

    /// <summary>Each output's picture, decoded — gone with the output it was decoded from.</summary>
    private readonly ConditionalWeakTable<byte[], Bitmap?> _decoded = [];

    private OutputPicture() { }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is byte[] bytes ? _decoded.GetValue(bytes, Decode) : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();

    private static Bitmap? Decode(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            return new Bitmap(stream);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or IOException)
        {
            return null;
        }
    }
}
