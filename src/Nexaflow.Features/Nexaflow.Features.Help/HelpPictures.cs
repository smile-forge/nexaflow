using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using Nexaflow.Features.Common.Help;

namespace Nexaflow.Features.Help;

/// <summary>
/// The pictures help pages show, drawn by WPF: each decoded fully into memory and frozen — every window's UI thread may draw it —
/// and kept, so a page shown again costs nothing. Which picture a page means, and its bytes, are the help pages' (<see cref="IHelpPages"/>); the
/// lot is let go when the pages are read again.
/// </summary>
internal sealed class HelpPictures
{
    private readonly IHelpPages _pages;
    private readonly ConcurrentDictionary<string, ImageSource?> _pictures = new(StringComparer.Ordinal);

    /// <param name="pages">The help pages, which say which picture a page means and hold its bytes — and let every picture go when they are
    /// read again.</param>
    public HelpPictures(IHelpPages pages)
    {
        _pages = pages;
        pages.Changed += _pictures.Clear;
    }

    /// <summary>The picture <paramref name="page"/> shows as <paramref name="src"/>, or null when there is none or it is not one
    /// WPF can decode — the alt text shows instead.</summary>
    public ImageSource? Resolve(HelpTopic page, string src)
        => _pages.PictureName(page, src) is { } name ? _pictures.GetOrAdd(name, Decode) : null;

    private ImageSource? Decode(string name)
    {
        if (_pages.ReadPicture(name) is not { } bytes) return null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption  = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new MemoryStream(bytes, writable: false);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }
}
