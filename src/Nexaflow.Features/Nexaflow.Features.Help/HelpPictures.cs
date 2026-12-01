using System.Collections.Concurrent;

using Nexaflow.Features.Common.Help;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Features.Help;

/// <summary>
/// The pictures help pages show: their bytes, kept, so each is read out of the pages once and decoded once by whatever draws it.
/// Which picture a page means, and its bytes, are the help pages' (<see cref="IHelpPages"/>); the lot is let go when the pages are
/// read again.
/// </summary>
internal sealed class HelpPictures
{
    private readonly IHelpPages _pages;
    private readonly ConcurrentDictionary<string, byte[]?> _pictures = new(StringComparer.Ordinal);

    /// <param name="pages">The help pages, which say which picture a page means and hold its bytes — and let every picture go when they are
    /// read again.</param>
    public HelpPictures(IHelpPages pages)
    {
        _pages = pages;
        pages.Changed += _pictures.Clear;
    }

    /// <summary>The bytes of the picture <paramref name="page"/> shows as <paramref name="src"/>, or null when there is none — the alt
    /// text shows instead.</summary>
    public byte[]? Resolve(HelpTopic page, string src)
        => _pages.PictureName(page, src) is { } name ? _pictures.GetOrAdd(name, _pages.ReadPicture) : null;

    /// <summary>The pictures of whichever page <paramref name="shown"/> says is shown, as its document asks for them.</summary>
    public IContentPictures Of(Func<HelpTopic> shown) => new OfShownPage(this, shown);

    private sealed class OfShownPage(HelpPictures pictures, Func<HelpTopic> shown) : IContentPictures
    {
        public byte[]? Named(string named) => pictures.Resolve(shown(), named);

        // Every picture is in the pages already, so none is ever on its way.
        public event EventHandler? Arrived { add { } remove { } }
    }
}
