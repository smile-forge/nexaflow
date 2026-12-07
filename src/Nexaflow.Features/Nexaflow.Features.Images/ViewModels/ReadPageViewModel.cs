using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Editing.Kept;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.IO.Common;
using Nexaflow.Features.Common.Conversion;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using System.ComponentModel;
using SkiaSharp;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// The picture on screen converted as a page of writing (<see cref="IPageReading"/>). Page reading's text finder looks at each
/// picture once it is there to look at; where it is a page — prose, a form, a receipt, a scan — the toolbar offers Convert, which
/// lists what pages convert into here (<see cref="IContentConversions"/>) and hands the one picked the picture as it is shown, edits
/// and all, at its full size, to convert as the workspace's job. Until page reading is here nothing can tell a page, so every
/// picture offers it; a conversion asked for before what it runs on is here offers its download above the picture, and begins once
/// it has come. The assistant is handed the page's text (<see cref="IPageTexts"/>).
/// </summary>
public sealed partial class ReadPageViewModel : ObservableObject, IDisposable
{
    /// <summary>The longest side the text finder is shown a picture at: it reads at 960, and a smaller picture costs less to send.</summary>
    public const int LookEdge = 1280;

    private readonly IPageReading? _reading;
    private readonly IPageTexts? _texts;
    private readonly IShellServices? _shell;
    private readonly ImageEditingServices _editing;
    private readonly Func<Action, Task> _runOnUi;
    private readonly Func<string, ImageRecipe, MadeByTools> _made;
    private readonly Func<Page?> _host;
    private ImageEditSession? _session;
    private CancellationTokenSource? _looking;

    /// <param name="reading">Page reading's text finder, which tells a page from a picture; where the app has it.</param>
    /// <param name="conversions">What the features convert content into: the picture is offered to those that take pages.</param>
    /// <param name="texts">The text page reading reads off pages, for the assistant; none where the app cannot read pages.</param>
    /// <param name="shell">The shell the conversion is handed to; none, and nothing is offered.</param>
    /// <param name="made">What the picture tools made of a photo for a recipe — what the page is rendered with.</param>
    /// <param name="host">The tab showing the picture, beside which what it is converted into opens.</param>
    public ReadPageViewModel(IPageReading? reading, IContentConversions? conversions, IPageTexts? texts, IShellServices? shell,
                             ImageEditingServices editing, Func<Action, Task> runOnUi, Func<string, ImageRecipe, MadeByTools> made, Func<Page?> host)
    {
        _reading = reading;
        _texts = texts;
        _shell = shell;
        _editing = editing;
        _runOnUi = runOnUi;
        _made = made;
        _host = host;
        Conversions = shell is null ? [] : conversions?.For(typeof(PagePictures)) ?? [];
        if (reading is not null) reading.Changed += (_, _) => _ = runOnUi(() => Look(_session));
    }

    /// <summary>What the picture converts into here, as a page; none where there is no shell to hand a conversion to.</summary>
    public IReadOnlyList<IContentConversion> Conversions { get; }

    /// <summary>The picture on screen is a page of writing, as far as the text finder can tell.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRead))]
    private bool _isPage;

    /// <summary>Convert shows: the picture converts into something here, and it is a page — or page reading is not here yet, so
    /// nothing can tell.</summary>
    public bool CanRead => Conversions.Count > 0 && _session is not null && (_reading is not { State: ToolModelsState.Ready } || IsPage);

    /// <summary>Whether the assistant can be handed the page's text: page reading runs on this machine.</summary>
    public bool CanReadText => _texts is not null && _reading is { State: not ToolModelsState.Unavailable };

    /// <summary>Convert's list of what the picture converts into is open.</summary>
    [ObservableProperty] private bool _isConvertOpen;

    /// <summary>
    /// What the conversion asked for still needs fetched, offered above the picture until it is here — when the conversion begins —
    /// or put away; null while nothing waits.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsConversionOffer), nameof(ConversionNotice), nameof(OffersConversionDownload))]
    private IModelsOffer? _conversionOffer;

    /// <summary>The conversion waiting on <see cref="ConversionOffer"/>.</summary>
    private IContentConversion? _waiting;

    /// <summary>A conversion asked for waits on its download, offered above the picture.</summary>
    public bool ShowsConversionOffer => ConversionOffer is not null;

    /// <summary>The offer's models can be fetched from here: the Download button beside its notice.</summary>
    public bool OffersConversionDownload => ConversionOffer?.CanDownload == true;

    /// <summary>What the offer says: what the download costs, how far it has come, or why it stopped.</summary>
    public string? ConversionNotice => ConversionOffer is not { } offer || _waiting is null ? null
        : offer.IsDownloading ? Str.Format("Images.Convert.Downloading", _waiting.Title, offer.DownloadPercent)
        : offer.DownloadFailure is { Length: > 0 } failure ? Str.Format("Images.Convert.DownloadStopped", failure)
        : Str.Format("Images.Convert.Needs", _waiting.Title, SizeFormatter.FormatBytes(offer.MissingBytes));

    /// <summary>The picture now on screen: looked at for writing, and a conversion that waited for the one before put away.</summary>
    public void Follow(ImageEditSession? session)
    {
        if (ReferenceEquals(session, _session)) return;
        DropConversionOffer();
        Look(session);
    }

    /// <summary>The picture on screen has been decoded: what was looked at before it came had nothing to show, so it is
    /// looked at now.</summary>
    public void PictureDecoded(ImageEditSession session)
    {
        if (ReferenceEquals(session, _session)) Look(session);
    }

    private void Look(ImageEditSession? session)
    {
        _looking?.Cancel();
        _looking = null;
        _session = session;
        IsPage = false;
        OnPropertyChanged(nameof(CanRead));
        if (session is null || _reading is not { State: ToolModelsState.Ready } reading) return;

        var cts = new CancellationTokenSource();
        _looking = cts;
        var recipe = session.Recipe;
        _ = LookAsync(reading, session, recipe, cts.Token);
    }

    private async Task LookAsync(IPageReading reading, ImageEditSession session, ImageRecipe recipe, CancellationToken ct)
    {
        try
        {
            if (await Task.Run(() => Small(session, recipe), ct) is not { } picture) return;
            var found = await reading.FindTextAsync(picture.Rgba, picture.Width, picture.Height, ct);
            await _runOnUi(() =>
            {
                if (!ct.IsCancellationRequested && ReferenceEquals(_session, session)) IsPage = found.IsPage;
            });
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException) { }   // nothing found to say: the picture is not offered as a page
    }

    /// <summary>The picture as shown, at most <see cref="LookEdge"/> on its longest side, as RGBA.</summary>
    private static (byte[] Rgba, int Width, int Height)? Small(ImageEditSession session, ImageRecipe recipe)
    {
        if (session.OutputSize(recipe) is not { } output || output.Width <= 0 || output.Height <= 0) return null;
        double scale = Math.Min(1, (double)LookEdge / Math.Max(output.Width, output.Height));
        using var picture = session.Snapshot(recipe, new RenderRequest(RenderFrame.Output, scale));
        if (picture is null) return null;
        var info = new SKImageInfo(picture.Width, picture.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bitmap = new SKBitmap(info);
        return picture.ReadPixels(bitmap.PeekPixels()) ? (bitmap.Bytes, picture.Width, picture.Height) : null;
    }

    /// <summary>Opens Convert's list of what the picture converts into.</summary>
    [RelayCommand]
    private void OpenConvert() => IsConvertOpen = CanRead;

    /// <summary>
    /// Converts the picture as a page with <paramref name="conversion"/>: at once where what it runs on is here; otherwise its download
    /// is offered above the picture, and the conversion begins once it has come.
    /// </summary>
    [RelayCommand]
    private void Convert(IContentConversion conversion)
    {
        IsConvertOpen = false;
        DropConversionOffer();
        if (_shell is not { } shell) return;

        var offer = shell.OfferModels(conversion.Models);
        if (offer.IsReady)
        {
            offer.Dispose();
            Begin(conversion);
            return;
        }
        _waiting = conversion;
        offer.PropertyChanged += OnConversionOfferChanged;
        offer.Ready           += OnConversionReady;
        ConversionOffer = offer;
    }

    /// <summary>Fetches what the conversion asked for runs on.</summary>
    [RelayCommand]
    private void DownloadForConversion() => ConversionOffer?.Download();

    /// <summary>Puts the offer away, and the conversion that waited on it with it.</summary>
    [RelayCommand]
    private void DismissConversionOffer() => DropConversionOffer();

    private void OnConversionOfferChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ConversionNotice));
        OnPropertyChanged(nameof(OffersConversionDownload));
    }

    private void OnConversionReady(object? sender, EventArgs e)
    {
        if (_waiting is not { } conversion) return;
        DropConversionOffer();
        Begin(conversion);
    }

    private void DropConversionOffer()
    {
        if (ConversionOffer is { } offer)
        {
            offer.PropertyChanged -= OnConversionOfferChanged;
            offer.Ready           -= OnConversionReady;
            offer.Dispose();
        }
        _waiting = null;
        ConversionOffer = null;
    }

    /// <summary>Hands the picture's conversion, as it is shown now, to the workspace: the page's no longer.</summary>
    private void Begin(IContentConversion conversion)
    {
        if (_shell is { } shell && Source() is { } source) shell.StartWorkspaceJob(conversion.Convert(source, _host()));
    }

    /// <summary>The picture read as a page — kept from before, or read now — for the assistant, which is handed its text. Called on
    /// the UI thread.</summary>
    /// <exception cref="InvalidOperationException">It cannot be read now, saying why.</exception>
    public Task<PagesRead> ReadAsync(CancellationToken ct)
    {
        if (_texts is null) throw new InvalidOperationException("Page reading cannot run on this machine.");
        if (Source() is not { } source) throw new InvalidOperationException("No image is loaded.");
        return _texts.ReadAsync(source, ct);
    }

    /// <summary>The picture on screen as pages to read: named by the file and its edits, rendered as shown when read.</summary>
    private PagePictures? Source()
    {
        if (_session is not { } session) return null;
        string path = session.Path;
        var recipe = session.Recipe;
        return new PagePictures(Key(path, recipe), path, 1, (_, ct) => Task.Run<string?>(async () => await PageAsync(path, recipe, ct), ct),
                                ImageTabRegistration.StaticPageKind, new Dictionary<string, string> { ["paths"] = path });
    }

    /// <summary>The page as shown, edits and all, at full size, in a PNG file of its own in the temp folder.</summary>
    private async Task<string> PageAsync(string path, ImageRecipe recipe, CancellationToken ct)
    {
        var png = await new ImageExporter(_editing).ExportAsync(path, recipe, ImageContainer.Png, ct, _made(path, recipe));
        string file = Path.Combine(Path.GetTempPath(), $"nexaflow-page-{Guid.NewGuid():N}.png");
        await _editing.FileSystem.WriteAllBytesAsync(file, png, ct);
        return file;
    }

    /// <summary>What names a picture's text: the file as it is now, and the edits it is shown with.</summary>
    [LocalDiskOnly("names the text of a picture on this disk by its size and time as well; one anywhere else by where it is and its edits")]
    private static string Key(string path, ImageRecipe recipe)
    {
        var file = new FileInfo(path);
        return $"{path}|{(file.Exists ? file.Length : 0)}|{(file.Exists ? file.LastWriteTimeUtc.Ticks : 0)}|{ImageRecipeJson.Serialize(recipe)}";
    }

    public void Dispose()
    {
        _looking?.Cancel();
        DropConversionOffer();
    }
}
