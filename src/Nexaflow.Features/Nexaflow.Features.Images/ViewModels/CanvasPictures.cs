using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.Editing.Selection;
using Nexaflow.IO.Common;
using Nexaflow.Interaction;
using Nexaflow.Localization;
using SkiaSharp;
using Nexaflow.Features.Images.Editing.Made;
using Nexaflow.Features.Images.Editing.Screen;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// Where an AI edit's picture lies on its canvas once it arrives: laid exactly over <paramref name="Over"/> — stretched
/// each way as its model kept that area's proportions to within a few pixels — and shown only where
/// <paramref name="Shown"/> covers, on a canvas still <paramref name="CanvasWidth"/> × <paramref name="CanvasHeight"/>.
/// </summary>
/// <param name="Shown">What of it is shown, over the whole canvas; null to show all of it.</param>
internal sealed record EditedPlace(int CanvasWidth, int CanvasHeight, SKRectI Over, TiledCoverage? Shown);

/// <summary>
/// Pictures brought into a layered picture as picture layers, each fitted to the canvas: files dropped on the canvas — a photo
/// made a layered picture first — and pictures drawn by the workspace's image model, from the start screen or by Generate
/// layer, followed while they are drawn and added where they were asked for once they arrive.
/// </summary>
public sealed partial class CanvasPictures : ObservableObject, IDisposable
{
    /// <summary>How many words of what was asked for name a drawn layer.</summary>
    private const int NameWords = 5;

    private readonly ArtistViewModel _viewer;
    private readonly IShellServices? _shell;
    private readonly IAIService? _ai;
    private readonly ImageEditingServices _editing;
    private readonly ImagesConfig? _config;

    internal CanvasPictures(ArtistViewModel viewer, IShellServices? shell, IAIService? ai, ImageEditingServices editing, ImagesConfig? config = null)
    {
        _viewer  = viewer;
        _shell   = shell;
        _config  = config;
        _ai      = ai;
        _editing = editing;
        Pending.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasPending));
    }

    /// <summary>The pictures being drawn for a layered picture, each ask a strip — a batch to choose from, or one picture on its way — oldest first.</summary>
    public ObservableCollection<VariationStrip> Pending { get; } = [];

    public bool HasPending => Pending.Count > 0;

    // ── Files ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Pictures dropped on the canvas, each a picture layer above the active one, fitted to the canvas and centred — the photo
    /// made a layered picture first, where it is not one. What is no picture is passed over.
    /// </summary>
    public async Task AddFilesAsync(IReadOnlyList<string> paths)
    {
        var pictures = paths.Where(ImageFileTypes.IsImage).ToList();
        if (pictures.Count == 0 || _viewer.MakeLayered() is not { } document) return;
        await AddAsync(document, [.. pictures.Select(p => (p, Path.GetFileNameWithoutExtension(p)))], document.Picture.ActiveId);
    }

    /// <summary>The pictures at <paramref name="pictures"/>' paths as picture layers of <paramref name="document"/> under their
    /// names, above <paramref name="above"/> — beneath every layer where null — the last of them active: one step of its history.
    /// Each is fitted to the canvas and centred, or, an edit's, laid where <paramref name="place"/> says.</summary>
    private async Task AddAsync(LayeredSession document, IReadOnlyList<(string Path, string Name)> pictures, Guid? above, EditedPlace? place = null)
    {
        var layers = new List<Layer>();
        foreach (var (path, name) in pictures)
            if (await LayerOfAsync(document, path, name, place) is { } layer) layers.Add(layer);
        if (layers.Count > 0) document.Commit(p => Placed(p, layers, above));
    }

    /// <summary>
    /// The picture at <paramref name="path"/> as a layer of <paramref name="document"/> named <paramref name="name"/>: fitted to the
    /// canvas and centred, or, an edit's, laid where <paramref name="place"/> says — carrying how it was made, where its file says.
    /// Null where it cannot be read, the user told why.
    /// </summary>
    private async Task<PictureLayer?> LayerOfAsync(LayeredSession document, string path, string name, EditedPlace? place)
    {
        SKSize size;
        try
        {
            using var decoded = await _editing.DecodeAsync(path, maxLongEdge: 64);
            size = decoded.SourceSize;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            _shell?.ShowError(Str.Format("Images.Layers.AddFailedFormat", Path.GetFileName(path), ex.Message));
            return null;
        }
        var picture = document.Picture;
        var laid = place is { } at && (at.CanvasWidth, at.CanvasHeight) == (picture.Width, picture.Height)
            ? Laid(new PictureSource(path, null), size, at, name)
            : LayerEdits.Fitted(new PictureSource(path, null), size, picture.Width, picture.Height, name);
        // A picture an image model made carries how it was made, and its layer keeps it.
        return laid with { Made = await PictureMadeRecord.ReadAsync(_editing.FileSystem, path) };
    }

    /// <summary><paramref name="layers"/> placed in <paramref name="picture"/> one above another, the first above <paramref name="above"/>
    /// — beneath every layer where null — the last of them active.</summary>
    private static LayeredPicture Placed(LayeredPicture picture, IEnumerable<Layer> layers, Guid? above)
    {
        var placed = picture;
        var below = above;
        foreach (var layer in layers)
        {
            placed = below is null ? placed with { Layers = placed.Layers.Insert(0, layer), ActiveId = layer.Id, EditsMask = false } : placed.Inserted(layer, below);
            below = layer.Id;
        }
        return placed;
    }

    /// <summary>An edit's picture as a layer laid exactly over the area it was made from, masked to what of it is shown.</summary>
    private static PictureLayer Laid(PictureSource source, SKSize size, EditedPlace place, string name) => new()
    {
        Name      = name,
        Source    = source,
        Placement = new LayerPlacement(place.Over.Width / (double)size.Width, 0, place.Over.Left, 0, place.Over.Height / (double)size.Height, place.Over.Top),
        Mask      = place.Shown is { } shown ? new LayerMask(shown) : null,
    };

    // ── Drawn by the image model ─────────────────────────────────────────────

    /// <summary>Whether the workspace draws pictures now, or will once a model of Nexaflow's own downloads.</summary>
    public bool OffersGeneration => _ai is not null && GenerateImageOptions.Offered(_ai);

    /// <summary>What Generate layer draws: the prompt and what the model offers, its proportions those nearest the canvas's.</summary>
    public GenerateImageOptions? Options => _options ??= _ai is null ? null : new GenerateImageOptions(_ai, DraftLocation.Root, _config, _shell);

    private GenerateImageOptions? _options;

    /// <summary>Generate layer is being set up.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GenerateLayerCommand))]
    private bool _isAsking;

    /// <summary>Opens Generate layer, its proportions those nearest the canvas's.</summary>
    [RelayCommand]
    private void AskForLayer()
    {
        if (_viewer.CurrentDocument is not { } document || Options is not { } options) return;
        options.Prefer(document.Picture.Width, document.Picture.Height);
        options.PropertyChanged -= OnOptionsChanged;
        options.PropertyChanged += OnOptionsChanged;
        IsAsking = true;
    }

    [RelayCommand]
    private void CancelAsking() => IsAsking = false;

    private void OnOptionsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GenerateImageOptions.CanCreate)) GenerateLayerCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Generate layer: the pictures set up drawn as one of the workspace's jobs, into a new layer above the active one — or a
    /// strip to choose from, for a batch — once they arrive.</summary>
    [RelayCommand(CanExecute = nameof(CanGenerateLayer))]
    private void GenerateLayer()
    {
        if (_viewer.CurrentDocument is not { } document || Draw(Options!) is not var (job, name, asked)) return;
        Follow(job, name, document.Path, document.Picture.ActiveId, again: () => Ask(asked with { Seed = null }));
        IsAsking = false;
    }

    private bool CanGenerateLayer() => IsAsking && Options?.CanCreate == true;

    /// <summary>Generate layer opened set up as <paramref name="made"/> says — its options naming what this workspace's model could not
    /// take — and, for More like this (<paramref name="batch"/>), drawing at once as many variations as the model draws.</summary>
    internal void Recall(MadeWith made, bool batch = false)
    {
        AskForLayer();
        if (!IsAsking || Options is not { } options) return;
        options.Recall(made);
        if (!batch) return;
        options.HowMany.ChooseMost();
        if (GenerateLayerCommand.CanExecute(null)) GenerateLayerCommand.Execute(null);
    }

    /// <summary>
    /// The picture <paramref name="options"/> set up drawn as one of the workspace's jobs into drafts, not opened — for whoever asked
    /// to take in — with the name it is to be known by and what was asked, for More; null where it could not be begun, the user told why.
    /// </summary>
    internal (PictureJob Job, string Name, PictureAsked Asked)? Draw(GenerateImageOptions options)
    {
        if (_ai is null || options.Asked(DraftLocation.NewFile(Str.Get("Images.Canvas.GeneratedName") + ".png")) is not { } asked) return null;
        asked = asked with { OpensWhenMade = false, MadeAs = MakingKind.Layer };
        if (Ask(asked) is not { } job) return null;
        options.Remember();
        return (job, NameOf(asked.Prompt), asked);
    }

    /// <summary><paramref name="asked"/> drawn as one of the workspace's jobs; null where it could not be begun, the user told why.</summary>
    internal PictureJob? Ask(PictureAsked asked)
    {
        if (_ai is null) return null;
        try
        {
            return _ai.MakePicture(asked);
        }
        catch (InvalidOperationException ex)
        {
            _shell?.ShowError(ex.Message);
            return null;
        }
    }

    /// <summary>The name a layer drawn from <paramref name="prompt"/> is known by: its first words.</summary>
    internal static string NameOf(string prompt)
    {
        var words = prompt.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= NameWords ? string.Join(' ', words) : string.Join(' ', words.Take(NameWords)) + "…";
    }

    /// <summary>Each strip's canvas, where its pictures go.</summary>
    private readonly Dictionary<VariationStrip, OnCanvas> _homes = [];

    /// <summary>
    /// Follows <paramref name="job"/> in the layers panel as a strip while it draws. One picture is added, as it arrives, to the
    /// layered picture at <paramref name="canvas"/> above <paramref name="above"/> — beneath every layer where null — fitted to the
    /// canvas or, an edit's, laid where <paramref name="place"/> says; a batch waits there to be chosen from, the one selected shown
    /// where it would lie. <paramref name="again"/> draws another batch as this one was, for More.
    /// </summary>
    internal VariationStrip Follow(PictureJob job, string name, string canvas, Guid? above, EditedPlace? place = null, Func<PictureJob?>? again = null)
    {
        var home  = new OnCanvas(this, canvas, above, place, again);
        var strip = new VariationStrip(home, name);
        _homes[strip] = home;
        Pending.Add(strip);
        strip.Follow(job);
        return strip;
    }

    /// <summary>A batch on a canvas has a picture to choose and none chosen yet: a change not kept.</summary>
    internal bool AwaitsChoice => Pending.Any(s => s.AwaitsChoice);

    /// <summary>Keeps the one selected of every batch that waits: what saving a canvas, or closing it, does.</summary>
    internal Task KeepChosenAsync() => Task.WhenAll(Pending.Where(s => s.AwaitsChoice).ToList().Select(s => s.KeepChosenAsync()));

    /// <summary>A layered picture is shown: what arrived, or was kept, for it while it was not is added now, and the one chosen in its
    /// strip shown where it would lie.</summary>
    internal void DocumentShown()
    {
        foreach (var (strip, home) in _homes.ToList())
        {
            if (ShownFor(home) is null) continue;
            if (home.Kept is var (kept, chosen)) _ = KeepAsync(home, strip, kept, chosen);
            else if (strip.Selected is { } selected) _ = PreviewAsync(home, strip, selected);
        }
    }

    /// <summary>The layered picture <paramref name="home"/>'s pictures go into, where it is the one shown now.</summary>
    private LayeredSession? ShownFor(OnCanvas home)
        => _viewer.CurrentDocument is { } document && string.Equals(document.Path, home.Canvas, StringComparison.OrdinalIgnoreCase) ? document : null;

    /// <summary>The layer a strip's pictures go above: the one asked for, or the active one where that has gone since.</summary>
    private static Guid? AboveIn(LayeredSession document, Guid? above) => above is { } id && document.Picture.Find(id) is null ? document.Picture.ActiveId : above;

    private async Task PreviewAsync(OnCanvas home, VariationStrip strip, Variation? variation)
    {
        if (ShownFor(home) is not { } document) return;
        if (variation?.Path is not { } path)
        {
            if (ReferenceEquals(_previewedBy, strip))
            {
                _previewedBy = null;
                document.ShowPreview(null, null);
            }
            return;
        }
        var layer = await LayerOfAsync(document, path, strip.Name, home.Place);
        // Another was chosen, the strip settled, or the canvas changed, while this one was read.
        if (layer is null || !ReferenceEquals(strip.Selected, variation) || strip.IsDone || !ReferenceEquals(ShownFor(home), document)) return;
        _previewedBy = strip;
        document.ShowPreview(layer, AboveIn(document, home.Above));
    }

    /// <summary>
    /// Lays <paramref name="kept"/> on the canvas as one step of its history: one picture as its layer, several as a group with only
    /// <paramref name="chosen"/> showing. Kept while another picture is shown, they are laid once the canvas is shown again.
    /// </summary>
    private async Task KeepAsync(OnCanvas home, VariationStrip strip, IReadOnlyList<Variation> kept, Variation chosen)
    {
        if (ShownFor(home) is not { } document)
        {
            home.Kept = (kept, chosen);
            return;
        }
        home.Kept = null;
        DropStrip(strip);
        var layers = new List<PictureLayer>();
        foreach (var variation in kept)
            if (variation.Path is { } path && await LayerOfAsync(document, path, strip.Name, home.Place) is { } layer)
            {
                layers.Add(ReferenceEquals(variation, chosen) ? layer : layer with { Visible = false });
                MarkKept(path);
            }
        if (layers.Count == 0) return;
        var above = AboveIn(document, home.Above);
        Layer laid = layers.Count == 1 ? layers[0] : new GroupLayer { Name = strip.Name, Children = [.. layers] };
        document.Commit(p => Placed(p, [laid], above));
    }

    /// <summary>The strip goes from the panel, and what it showed on the canvas with it.</summary>
    private void DropStrip(VariationStrip strip)
    {
        if (!_homes.Remove(strip, out var home)) return;
        Pending.Remove(strip);
        if (!ReferenceEquals(_previewedBy, strip)) return;
        _previewedBy = null;
        ShownFor(home)?.ShowPreview(null, null);
    }

    /// <summary>The strip whose variation the canvas shows now; null where none is shown.</summary>
    private VariationStrip? _previewedBy;

    /// <summary>
    /// Lays the variation the canvas shows now as its layer, at once — what closing the canvas does with a batch whose choice waits:
    /// its layer is already read, so nothing waits on its file. Its strip goes.
    /// </summary>
    internal void KeepPreviewed()
    {
        if (_previewedBy is not { } strip || _viewer.CurrentDocument is not { Preview: { } preview } document) return;
        DropStrip(strip);
        document.Commit(p => Placed(p, [preview.Layer], preview.Above));
    }

    /// <summary>A small picture of the file at <paramref name="path"/>, for a strip; null where it cannot be read.</summary>
    internal async Task<Avalonia.Media.Imaging.Bitmap?> ThumbnailOfAsync(string path)
    {
        try
        {
            using var decoded = await _editing.DecodeAsync(path, maxLongEdge: LayersViewModel.ThumbnailSide);
            return SkiaBitmaps.ToBitmap(decoded.Pixels);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Where a strip's pictures go: a layered picture, above a layer, laid where an edit's area was.</summary>
    private sealed class OnCanvas(CanvasPictures owner, string canvas, Guid? above, EditedPlace? place, Func<PictureJob?>? again) : IVariationsHome
    {
        internal string Canvas => canvas;
        internal Guid? Above => above;
        internal EditedPlace? Place => place;

        /// <summary>What was kept while another picture was shown, to be laid once this canvas is shown again.</summary>
        internal (IReadOnlyList<Variation> Kept, Variation Chosen)? Kept { get; set; }

        public void Preview(VariationStrip strip, Variation? variation) => _ = owner.PreviewAsync(this, strip, variation);
        public Task KeepAsync(VariationStrip strip, Variation chosen) => owner.KeepAsync(this, strip, [chosen], chosen);
        public Task KeepAllAsync(VariationStrip strip, IReadOnlyList<Variation> arrived, Variation chosen) => owner.KeepAsync(this, strip, arrived, chosen);
        public void Discard(VariationStrip strip) => owner.DropStrip(strip);
        public PictureJob? DrawAgain(VariationStrip strip) => again?.Invoke();
        public Task<Avalonia.Media.Imaging.Bitmap?> ThumbnailOfAsync(string path) => owner.ThumbnailOfAsync(path);

        public void OpenHistory() => owner.OpenHistory();
    }

    public void Dispose()
    {
        if (_options is null) return;
        _options.PropertyChanged -= OnOptionsChanged;
        _options.Dispose();
    }

    /// <summary>The workspace has a generation history to open from the canvas.</summary>
    public bool OffersHistory => _ai is not null && _shell is not null;

    /// <summary>Opens the workspace's generation history, as an Images page.</summary>
    [RelayCommand]
    internal void OpenHistory()
    {
        if (OffersHistory) GenerationHistoryBrowser.OpenPage(_shell!);
    }

    /// <summary>
    /// The picture drawn at <paramref name="path"/> was kept — laid on the canvas, or chosen from its batch — and, where
    /// <paramref name="savedAt"/> says, saved there: so the history says so. Written off the UI thread.
    /// </summary>
    internal void MarkKept(string path, string? savedAt = null)
    {
        if (_ai is { } ai) _ = Task.Run(() => ai.History.Kept(path, savedAt));
    }
}
