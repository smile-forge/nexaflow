using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Conversion;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Services;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.IO.Common.Sound;
using Nexaflow.IO.Common.Video;
using Nexaflow.Localization;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Media.Audio;
using System;
using System.Collections.Generic;
using System.IO;

namespace Nexaflow.Features.Images;

/// <summary>
/// Registers the image viewer page with <see cref="FeatureManager"/>.
/// Accepts a "paths" page parameter containing pipe-separated image file paths, and an optional
/// "view" param selecting the initial sub-view (carousel / album / explore / collage). Editing a picture is Artist's
/// (<see cref="ArtistTabRegistration"/>), which the viewer's Edit opens.
/// </summary>
public sealed class ImageTabRegistration : IPageRegistration
{
    private readonly IShellServices _shell;
    private readonly IAIService _ai;
    private readonly IPictureTools? _pictures;
    private readonly IPictureSelection? _selection;

    private readonly IPageReading? _reading;
    private readonly IContentConversions _conversions;
    private readonly IPageTexts? _texts;
    private readonly IPictureErasing? _erasing;
    private readonly IPrinting _printing;

    /// <summary>The editing engine this workspace's Images and Artist tabs share: codecs, renderer and the recipe store.</summary>
    private readonly ImageEditingServices _editing;

    private readonly SlideshowMedia _slideshowMedia;

    /// <param name="ai">The workspace's AI, which makes a video from the picture on screen where it has a model for it.</param>
    /// <param name="pictures">The picture tools, which restore a photo whose edits ask for it, where the app has them.</param>
    /// <param name="selection">Picture selection, which removes the background a photo's edits ask to, where the app has it.</param>
    /// <param name="reading">Page reading, which tells a picture of a page from any other, where the app has it.</param>
    /// <param name="conversions">What the features convert content into: a picture of a page is offered to those that take pages.</param>
    /// <param name="texts">The text page reading reads off a picture of a page, for the assistant; none where the app cannot read pages.</param>
    /// <param name="erasing">Picture erasing, which fills what a photo's edits erase, where the app has it.</param>
    /// <param name="editing">The runtime's editing engine, shared by its Images and Artist tabs: codecs, renderer and the recipe store.</param>
    /// <param name="printing">The platform's printer, which prints the picture shown.</param>
    /// <param name="speakers">The OS's speakers a slideshow's music is played to.</param>
    /// <param name="songDecoder">The OS's decoders, for the songs Nexaflow does not decode itself.</param>
    /// <param name="films">The OS's video encoders a slideshow is saved as a film through.</param>
    public ImageTabRegistration(IShellServices shell, IAIService ai, ImageEditingServices editing, IPrinting printing, IContentConversions conversions,
                                ISoundDevices speakers, ISoundDecoder songDecoder, IMp4Encoder films,
                                IPictureTools? pictures = null, IPictureSelection? selection = null, IPageReading? reading = null,
                                IPictureErasing? erasing = null, IPageTexts? texts = null)
    {
    _slideshowMedia = new SlideshowMedia(speakers, new SoundFiles(songDecoder), films);
        _conversions = conversions;
        _texts     = texts;
        _editing   = editing;
        _printing  = printing;
        _shell     = shell;
        _ai        = ai;
        _pictures  = pictures;
        _selection = selection;
        _reading   = reading;
        _erasing   = erasing;
    }

    public static string StaticPageKind => "Images";
    public string PageKind => StaticPageKind;

    /// <summary>The <c>scope</c> of a whole folder's pictures, opened from the folder.</summary>
    public const string FolderScope = "folder";

    /// <summary>The <c>scope</c> of one picture opened from among its folder's: the viewer steps on through the rest of them.</summary>
    public const string AroundScope = "around";

    public IReadOnlyList<PageParameter> Parameters =>
    [
        new("paths", "Pipe-separated full paths of the pictures to show.", OnDisk: true),
        new("view", "How to show them: carousel (the default), album, explore or collage.", Required: false),
        new("scope", "\"folder\" when the pictures are a whole folder; \"around\" to open one picture with the rest of its folder a step away.", Required: false),
    ];

    /// <summary>Maps a "view" page param to its sub-view (carousel is the default; "slideshow" is an alias).</summary>
    public static ImageViewMode ParseView(string? view) => view?.ToLowerInvariant() switch
    {
        "album"   => ImageViewMode.Album,
        "explore" => ImageViewMode.Explore,
        "collage" => ImageViewMode.Collage,
        "timeline" => ImageViewMode.Timeline,
        "map"     => ImageViewMode.Map,
        _         => ImageViewMode.Carousel,
    };

    /// <summary>The page parameter that opens the page over the workspace's generation history instead of files.</summary>
    public const string HistoryParameter = "history";

    public Page CreatePageDefinition(Dictionary<string, string>? pageParams = null)
    {
        // The workspace's generation history: every picture its models made, newest first — an album once it shows several.
        var history = pageParams?.ContainsKey(HistoryParameter) == true ? _ai?.History : null;
        var paths = history is not null ? [] : pageParams?.GetValueOrDefault("paths")?
            .Split('|', StringSplitOptions.RemoveEmptyEntries)
            .ToList() ?? [];

        var mode = ParseView(pageParams?.GetValueOrDefault("view"));

        // "folder" = the whole-folder actions (slideshow/album); otherwise it's an explicit file selection.
        var scope       = pageParams?.GetValueOrDefault("scope");
        var wholeFolder = scope == FolderScope;
        var around      = scope == AroundScope && paths.Count == 1;

        var page = new Page
        {
            Title = history is not null ? Str.Get("Images.History.Title")
                  : paths.Count == 1 ? _editing.FileSystem.GetDisplayName(paths[0]) : Str.Format("Images.Page.TitleFormat", paths.Count),
            Icon  = "🖼",
        };
        page.ViewModelFactory = () =>
        {
            var viewer = new ImageViewModel(paths, _shell, mode, _editing, _ai, _pictures, _selection, _reading, _erasing, _printing, _conversions, _texts, _slideshowMedia)
            {
                Host          = page,
                OffersHistory = _ai is not null && history is null,
            };
            if (around) viewer.WalkFolderAround();
            if (history is not null)
            {
                viewer.Generations = new GenerationHistoryBrowser(history, viewer, _shell);
                viewer.Generations.Refresh();
            }
            return viewer;
        };

        // Single image → "folder › name"; a folder view → "folder › all image files"; a selection → "folder › N images".
        if (paths.Count > 1)
            page.SetMultiFileBreadcrumbs(paths, wholeFolder ? Str.Get("Images.Page.AllImageFiles") : Str.Format("Images.Page.SelectionFormat", paths.Count));
        else
            page.SetFileBreadcrumbs(paths.Count == 1 ? paths[0] : string.Empty,
                                    paths.Count == 1 || history is not null ? page.Title : Str.Get("Images.Page.Fallback"));
        return page;
    }
}
