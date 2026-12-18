using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;

using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Media;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// The options a picture made from the New picker is drawn with: what to draw, and what the workspace's image model at
/// the quality chosen offers besides — its proportions, size and detail, a seed, what to keep out, a transparent
/// background, a LoRA — as <c>generate_image</c> offers the assistant. The workspace's models are followed from opening until the picker lets the
/// options go, so a model assigned or downloaded meanwhile is offered at once; one waiting on its download is offered to
/// download.
/// </summary>
public sealed partial class GenerateImageOptions : ObservableObject, IFileCreateOptions
{
    /// <summary>The rows a picture is drawn by, standard first.</summary>
    internal static readonly AiAbility[] ImageRows = [AiAbility.ImageGeneration, AiAbility.HighQualityImageGeneration];

    private readonly IAIService _ai;
    private readonly string _folder;
    private readonly ImagesConfig? _config;
    private readonly IShellServices? _shell;

    private readonly PictureBatches? _batches;
    private IAiAbilityGate? _models;
    private PictureMaking? _making;

    /// <param name="config">Where what was last set up for each model is remembered; null to remember nothing.</param>
    public GenerateImageOptions(IAIService ai, string folder, ImagesConfig? config = null, IShellServices? shell = null, PictureBatches? batches = null)
    {
        _ai     = ai;
        _folder = folder;
        _config = config;
        _shell  = shell;
        _batches = batches;
        Follow();
    }

    /// <summary>Steps, guidance and the LoRA's strength, where the model at the quality chosen lets them be set.</summary>
    public SamplerSettings Sampling { get; } = new();

    /// <summary>How many to draw, as variations to choose from, where the model draws more than one at once.</summary>
    public PictureCount HowMany { get; } = new();

    /// <summary>Whether the New picker offers a picture: a model draws one now, or will once a model of Nexaflow's own downloads.</summary>
    internal static bool Offered(IAIService ai) => ai.MakesPictures is not null || Waiting(ai).Any();

    /// <summary>The image rows whose model of Nexaflow's own waits on its download.</summary>
    private static IEnumerable<AiAbility> Waiting(IAIService ai) =>
        ImageRows.Where(r => ai.StatusOf(r).State is AiAbilityState.NeedsDownload or AiAbilityState.Downloading);

    /// <summary>Whether a model draws a picture now; until one does, the options say why and offer its download.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    private bool _isReady;

    /// <summary>Whether a model of Nexaflow's own waits on its download, which <see cref="DownloadCommand"/> offers.</summary>
    [ObservableProperty] private bool _isWaiting;

    /// <summary>What to draw, in the user's words.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    private string _prompt = string.Empty;

    /// <summary>Standard and high quality, offered where the workspace has a model for each.</summary>
    public ObservableCollection<GenerationChoice> Qualities { get; } = [];

    [ObservableProperty] private GenerationChoice? _quality;

    public ObservableCollection<GenerationChoice> Aspects { get; } = [];

    [ObservableProperty] private GenerationChoice? _aspect;

    /// <summary>The sizes the model draws at, after its own; empty where it draws at one.</summary>
    public ObservableCollection<GenerationChoice> Resolutions { get; } = [];

    [ObservableProperty] private GenerationChoice? _resolution;

    /// <summary>The levels of detail the model takes, after its own; empty where it takes none.</summary>
    public ObservableCollection<GenerationChoice> Details { get; } = [];

    [ObservableProperty] private GenerationChoice? _detail;

    [ObservableProperty] private bool _seeds;

    /// <summary>The seed as typed: empty for a new one each time.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate), nameof(SeedIsValid))]
    private string _seed = string.Empty;

    [ObservableProperty] private bool _negativePrompts;

    /// <summary>What to keep out of the picture.</summary>
    [ObservableProperty] private string _negativePrompt = string.Empty;

    [ObservableProperty] private bool _transparentBackgrounds;

    [ObservableProperty] private bool _transparentBackground;

    /// <summary>The LoRAs the model draws with, after none; empty where it takes none.</summary>
    public ObservableCollection<GenerationChoice> Loras { get; } = [];

    [ObservableProperty] private GenerationChoice? _lora;

    /// <summary>What the LoRA chosen does to a picture; empty for none.</summary>
    [ObservableProperty] private string _loraNote = string.Empty;

    /// <summary>The model's LoRAs as it offers them, and whether it takes a negative prompt, at the quality chosen.</summary>
    private IReadOnlyList<PictureLora> _offeredLoras = [];
    private bool _modelTakesNegativePrompts;

    /// <summary>The model at the quality chosen, its steps and its guidance, as it offers them.</summary>
    private string _offeredModel = string.Empty;
    private PictureRange? _offeredSteps;
    private PictureRange? _offeredGuidance;

    /// <summary>Whether <see cref="Seed"/> is empty or a whole number of 0 or more.</summary>
    public bool SeedIsValid => !Seeds || GenerationChoices.SeedValue(Seed, out _);

    public bool CanCreate => IsReady && Prompt.Trim().Length > 0 && SeedIsValid;

    private bool HighQuality => Quality?.Value == HighQualityValue;

    private const string HighQualityValue = "high";

    public string? Create(string fileName)
    {
        var path = Path.Combine(_folder, fileName);
        if (Asked(path) is not { } asked) return null;
        if (asked.Count > 1 && _batches is not null && _shell is not null)
        {
            // A batch is drawn as drafts, chosen from on the page it opens, and kept in the folder under the name given.
            asked = asked with { Path = DraftLocation.NewFolder() + Path.DirectorySeparatorChar, OpensWhenMade = false };
            var job = _ai.MakePicture(asked);
            Remember();
            _shell.OpenTab(ArtistTabRegistration.StaticPageKind,
                           new Dictionary<string, string> { [ArtistTabRegistration.BatchParameter] = _batches.Hand(new PictureBatch(job, asked, _folder, fileName)) });
            return null;
        }
        _ai.MakePicture(asked);
        Remember();
        return path;
    }

    /// <summary>Remembers what was set up for the model it is drawn with — never the prompt or the seed — for Gen Image to open with next time.</summary>
    internal void Remember()
    {
        if (_config is null || _offeredModel.Length == 0) return;
        _config.GenImage.Models[_offeredModel] = new RememberedPicture
        {
            Aspect       = Aspect?.Value,
            Resolution   = Resolution?.Value,
            Detail       = Detail?.Value,
            Lora         = Lora?.Value,
            LoraStrength = Sampling.StrengthChosen,
            Steps        = Sampling.StepsChosen,
            Guidance     = Sampling.GuidanceChosen,
        };
        _config.GenImage.Quality = Quality?.Value;
        _shell?.SaveFeatureConfig(_config);
    }

    /// <summary>The picture as set up, to be saved as <paramref name="path"/>; null while the options do not say enough.</summary>
    internal PictureAsked? Asked(string path)
    {
        if (!CanCreate) return null;
        GenerationChoices.SeedValue(Seed, out var seed);
        return new PictureAsked(Prompt.Trim(), path, HighQuality)
        {
            Aspect                = Aspect?.Value,
            Resolution            = Resolution?.Value,
            Detail                = Detail?.Value,
            Seed                  = Seeds ? seed : null,
            NegativePrompt        = NegativePrompts && NegativePrompt.Trim() is { Length: > 0 } keptOut ? keptOut : null,
            TransparentBackground = TransparentBackgrounds && TransparentBackground,
            Lora                  = Lora?.Value,
            Steps                 = Sampling.StepsChosen,
            Guidance              = Sampling.GuidanceChosen,
            LoraStrength          = Lora?.Value is null ? null : Sampling.StrengthChosen,
            Count                 = HowMany.Chosen,
        };
    }

    // The proportions the picture is wanted in — a canvas's — where whoever asked has a size in mind; null otherwise.
    private double? _wantedRatio;

    /// <summary>Chooses the model's proportions nearest <paramref name="width"/> × <paramref name="height"/>, and goes on choosing
    /// them as what the model offers changes — a picture drawn for a canvas of that size.</summary>
    internal void Prefer(int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        _wantedRatio = (double)width / height;
        Aspect = NearestAspect() ?? Aspect;
    }

    private GenerationChoice? NearestAspect()
        => _wantedRatio is not { } wanted ? null
         : Aspects.Select(a => (Choice: a, Ratio: RatioOf(a.Value)))
                  .Where(a => a.Ratio is not null)
                  .OrderBy(a => Math.Abs(Math.Log(a.Ratio!.Value / wanted)))
                  .Select(a => a.Choice)
                  .FirstOrDefault();

    /// <summary>"16:9" as 16 / 9; null where it is not proportions.</summary>
    private static double? RatioOf(string? aspect)
    {
        var parts = aspect?.Split(':');
        return parts is [var w, var h]
            && double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out var width)
            && double.TryParse(h, NumberStyles.Float, CultureInfo.InvariantCulture, out var height) && width > 0 && height > 0
            ? width / height : null;
    }

    /// <summary>Offers the download of a model of Nexaflow's own that waits on it; the options are drawn again once it lands.</summary>
    [RelayCommand]
    private async Task Download()
    {
        foreach (var row in Waiting(_ai))
            if (!await _ai.MakeReadyAsync(row)) break;
        Refresh();
    }

    /// <summary>Reads again what the workspace draws with, keeping what was chosen where the model still offers it.</summary>
    internal void Refresh()
    {
        _making   = _ai.MakesPictures;
        IsReady   = _making is not null;
        IsWaiting = !IsReady && Waiting(_ai).Any();

        var kept = Quality?.Value ?? _config?.GenImage.Quality;
        Qualities.Clear();
        if (_making is { Standard: not null, HighQuality: not null })
        {
            Qualities.Add(new(Str.Get("Images.Generate.Quality.Standard"), "standard"));
            Qualities.Add(new(Str.Get("Images.Generate.Quality.High"), HighQualityValue));
        }
        Quality = Qualities.FirstOrDefault(q => q.Value == kept) ?? Qualities.FirstOrDefault();
        Offer();
    }

    partial void OnQualityChanged(GenerationChoice? value) => Offer();

    /// <summary>Lists what the model at the quality chosen offers — opened, or moved to another model, as it was last set up for that model.</summary>
    private void Offer()
    {
        var choices = _making is null ? null : HighQuality || _making.Standard is null ? _making.HighQuality : _making.Standard;
        var model   = choices?.Model ?? string.Empty;
        RememberedPicture? kept = null;
        if (model != _offeredModel && model.Length > 0) _config?.GenImage.Models.TryGetValue(model, out kept);
        _offeredModel = model;

        Aspect = GenerationChoices.Refill(Aspects, choices?.Aspects.Select(a => new GenerationChoice(AspectLabel(a), a)), Remembered(kept, kept?.Aspect, Aspect));
        Aspect = NearestAspect() ?? Aspect;
        Resolution = GenerationChoices.Refill(Resolutions, choices?.Resolutions.Select(r => new GenerationChoice(r, r)), Remembered(kept, kept?.Resolution, Resolution),
                                              Str.Get("Images.Generate.ModelsOwn"));
        Detail = GenerationChoices.Refill(Details, choices?.Details.Select(d => new GenerationChoice(Str.Get($"Images.Generate.Detail.{Capitalised(d)}"), d)),
                                          Remembered(kept, kept?.Detail, Detail), Str.Get("Images.Generate.ModelsOwn"));
        Seeds                  = choices?.Seeds ?? false;
        TransparentBackgrounds = choices?.TransparentBackgrounds ?? false;
        _modelTakesNegativePrompts = choices?.NegativePrompts ?? false;
        _offeredLoras    = choices?.Loras ?? [];
        _offeredSteps    = choices?.Steps;
        _offeredGuidance = choices?.Guidance;
        Lora = GenerationChoices.Refill(Loras, _offeredLoras.Select(l => new GenerationChoice(l.Name, l.Id)), Remembered(kept, kept?.Lora, Lora), Str.Get("Images.Generate.NoLora"));
        OfferLora();
        if (kept is not null) Sampling.Choose(kept.Steps, kept.Guidance, kept.LoraStrength);
        HowMany.Offer(choices?.MaxPictures ?? 1);
        OnPropertyChanged(nameof(SeedIsValid));
        OnPropertyChanged(nameof(CanCreate));
    }

    /// <summary>The choice to keep: the value remembered for the model, where it is remembered, else the one made.</summary>
    private static GenerationChoice? Remembered(RememberedPicture? kept, string? value, GenerationChoice? chosen)
        => kept is null ? chosen : new GenerationChoice(string.Empty, value);

    partial void OnLoraChanged(GenerationChoice? value) => OfferLora();

    /// <summary>Says what the LoRA chosen does, offers what to keep out only where the model and its LoRA are told it, and offers
    /// the steps and guidance only where the LoRA draws with the model's own sampler.</summary>
    private void OfferLora()
    {
        var chosen = _offeredLoras.FirstOrDefault(l => l.Id == Lora?.Value);
        LoraNote        = chosen?.Description ?? string.Empty;
        NegativePrompts = _modelTakesNegativePrompts && (chosen?.NegativePrompts ?? true);
        var ownSampler  = chosen?.OwnSampler == true;
        Sampling.Offer(ownSampler ? null : _offeredSteps, ownSampler ? null : _offeredGuidance);
        Sampling.OfferStrength(chosen?.Strength);
    }

    /// <summary>"Landscape · 16:9": the shape the proportions make, then the proportions.</summary>
    internal static string AspectLabel(string aspect)
    {
        var shape = GenerationChoices.ShapeOf(aspect);
        return shape is null ? aspect : Str.Format("Images.Generate.AspectFormat", Str.Get($"Images.Generate.Shape.{shape}"), aspect);
    }

    private static string Capitalised(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];

    private void Follow()
    {
        if (_models is not null) return;
        _models = _ai.Gate(ImageRows);
        _models.PropertyChanged += OnModelsChanged;
        Refresh();
    }

    private void Unfollow()
    {
        if (_models is null) return;
        _models.PropertyChanged -= OnModelsChanged;
        _models.Dispose();
        _models = null;
    }

    private void OnModelsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Refresh();

    public void Dispose() => Unfollow();

    /// <summary>What Recall could not set up as the picture was made — another model, a choice this one does not offer; empty when it could.</summary>
    [ObservableProperty] private string _recallNote = string.Empty;

    /// <summary>
    /// The form set up as <paramref name="made"/> says — the quality it was made at, its prompt, seed and settings — wherever this
    /// workspace's model offers each, and <see cref="RecallNote"/> naming what it does not.
    /// </summary>
    internal void Recall(MadeWith made)
    {
        var quality = made.Model.HighQuality ? HighQualityValue : "standard";
        if (Qualities.FirstOrDefault(q => q.Value == quality) is { } row) Quality = row;

        var dropped = new List<string>();
        GenerationChoice? Chosen(IEnumerable<GenerationChoice> offered, string? value, string what)
        {
            if (value is null) return null;
            var found = offered.FirstOrDefault(c => c.Value == value);
            if (found is null) dropped.Add(Str.Format(what, value));
            return found;
        }

        Prompt = made.Prompt;
        if (Chosen(Aspects, made.Aspect, "Images.Made.Dropped.AspectFormat") is { } aspect) Aspect = aspect;
        if (Chosen(Resolutions, made.Resolution, "Images.Made.Dropped.ResolutionFormat") is { } resolution) Resolution = resolution;
        if (Chosen(Details, made.Detail, "Images.Made.Dropped.DetailFormat") is { } detail) Detail = detail;
        Lora = Chosen(Loras, made.Lora, "Images.Made.Dropped.LoraFormat") ?? Loras.FirstOrDefault(l => l.Value is null) ?? Lora;
        NegativePrompt = made.NegativePrompt ?? string.Empty;
        if (made.NegativePrompt is { Length: > 0 } && !NegativePrompts) dropped.Add(Str.Get("Images.Made.Dropped.KeptOut"));
        Seed = Seeds && made.Seed is { } seed ? seed.ToString(CultureInfo.InvariantCulture) : string.Empty;
        if (made.Seed is not null && !Seeds) dropped.Add(Str.Get("Images.Made.Dropped.Seed"));
        TransparentBackground = made.TransparentBackground && TransparentBackgrounds;
        if (made.TransparentBackground && !TransparentBackgrounds) dropped.Add(Str.Get("Images.Made.Dropped.Transparent"));
        Sampling.Choose(made.StepsOwn ? null : made.Steps, made.GuidanceOwn ? null : made.Guidance, made.LoraStrength);

        var notes = new List<string>();
        if (_offeredModel.Length > 0 && !string.Equals(_offeredModel, made.Model.Name, StringComparison.Ordinal))
            notes.Add(Str.Format("Images.Made.OtherModelFormat", made.Model.Name, _offeredModel));
        if (dropped.Count > 0) notes.Add(Str.Format("Images.Made.DroppedFormat", string.Join(", ", dropped)));
        RecallNote = string.Join(" ", notes);
    }

    /// <summary>The workspace's generation history can be opened from here.</summary>
    public bool OffersHistory => _shell is not null;

    /// <summary>Opens the workspace's generation history, as an Images page.</summary>
    [RelayCommand]
    private void OpenHistory()
    {
        if (_shell is not null) GenerationHistoryBrowser.OpenPage(_shell);
    }
}