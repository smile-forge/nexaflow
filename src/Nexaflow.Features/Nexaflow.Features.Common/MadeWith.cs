using System.Globalization;

namespace Nexaflow.Features.Common;

/// <summary>How a picture came to be made.</summary>
public enum MakingKind
{
    /// <summary>Drawn from a prompt.</summary>
    Drawn,

    /// <summary>Changed from pictures by an instruction (<c>edit_image</c>).</summary>
    Edited,

    /// <summary>A canvas's selection drawn again (the Artist's Fill).</summary>
    Filled,

    /// <summary>A canvas drawn out past its edges (the Artist's Expand).</summary>
    Expanded,

    /// <summary>A canvas changed by an instruction (the Artist's Change).</summary>
    Changed,

    /// <summary>Drawn from a prompt as a canvas's new layer (Generate layer).</summary>
    Layer,
}

/// <summary>The model a picture was made with, as it was when it made it.</summary>
/// <param name="Provider">The provider that ran it — "Nexaflow", "OpenAI".</param>
/// <param name="Id">The model's id with that provider.</param>
/// <param name="Name">The model as a person knows it — "Z-Image Turbo".</param>
/// <param name="HighQuality">It was the workspace's high-quality picture model, not its standard one.</param>
public sealed record MadeModel(string Provider, string Id, string Name, bool HighQuality)
{
    /// <summary>A model of another app's, read from a picture it made — not one this app can draw with as it did.</summary>
    public bool Foreign { get; init; }
}

/// <summary>The part of a canvas an edit was drawn into, in its pixels.</summary>
public sealed record MadeArea(int X, int Y, int Width, int Height);

/// <summary>
/// How a picture was made: what was asked, what the model drew with, and where in a batch it came — enough to draw it again
/// exactly, or to set up another like it. Carried in the picture's own file as XMP (<see cref="Namespace"/>), on a canvas
/// layer, and in the workspace's history. A record of a later version keeps what this one does not know, so it survives a
/// round trip through an older app.
/// </summary>
public sealed record MadeWith
{
    /// <summary>The XMP namespace the record's properties are written in, one property to a field.</summary>
    public const string Namespace = "https://smile-forge.github.io/nexaflow/ns/made/1.0/";

    /// <summary>The prefix its properties are written under.</summary>
    public const string Prefix = "nfm";

    /// <summary>The version of the record this app writes.</summary>
    public const int CurrentVersion = 1;

    /// <summary>The properties written as an ordered list rather than one value.</summary>
    public static IReadOnlySet<string> Lists { get; } = new HashSet<string>(StringComparer.Ordinal) { nameof(Sources) };

    public required MakingKind Kind { get; init; }

    /// <summary>What was asked for, as sent: the instruction, for an edit.</summary>
    public required string Prompt { get; init; }

    public string? NegativePrompt { get; init; }

    public required MadeModel Model { get; init; }

    /// <summary>The proportions asked for, as the model names them ("16:9").</summary>
    public string? Aspect { get; init; }

    /// <summary>The size asked for, as the model names it ("2K"); null for its own.</summary>
    public string? Resolution { get; init; }

    /// <summary>The care asked for ("high"); null for its own.</summary>
    public string? Detail { get; init; }

    /// <summary>The size it was drawn at, in pixels.</summary>
    public int Width { get; init; }

    public int Height { get; init; }

    /// <summary>The seed it was drawn from, 0 or more; null for a model that takes no seed.</summary>
    public int? Seed { get; init; }

    /// <summary>The steps it was drawn in; null for a model that does not say.</summary>
    public int? Steps { get; init; }

    /// <summary>The steps were the model's own, not asked for.</summary>
    public bool StepsOwn { get; init; }

    /// <summary>How closely it followed the prompt; null for a model that does not say.</summary>
    public double? Guidance { get; init; }

    /// <summary>The guidance was the model's own, not asked for.</summary>
    public bool GuidanceOwn { get; init; }

    /// <summary>The id of the LoRA it was drawn with; null for none.</summary>
    public string? Lora { get; init; }

    public double? LoraStrength { get; init; }

    public bool TransparentBackground { get; init; }

    /// <summary>For an edit, each picture it worked from as the hash of its picture data — never the pixels.</summary>
    public IReadOnlyList<string> Sources { get; init; } = [];

    /// <summary>For an edit, a mask said what to draw again.</summary>
    public bool Masked { get; init; }

    /// <summary>For a canvas's edit, the part of the canvas it was drawn into.</summary>
    public MadeArea? Area { get; init; }

    /// <summary>The batch it was drawn in, shared by every picture of it; null for a picture drawn alone.</summary>
    public string? Batch { get; init; }

    /// <summary>Its place in its batch, from 0.</summary>
    public int Index { get; init; }

    /// <summary>How many pictures its batch drew.</summary>
    public int Count { get; init; } = 1;

    /// <summary>When it was made.</summary>
    public DateTimeOffset Made { get; init; }

    /// <summary>The version of the app that made it.</summary>
    public string? App { get; init; }

    /// <summary>The version of the record it was read as.</summary>
    public int Version { get; init; } = CurrentVersion;

    /// <summary>Properties a later version of the record holds that this one does not know, kept to be written back.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Kept { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>The record as properties of <see cref="Namespace"/>, by name: a field left unset is left out.</summary>
    public IEnumerable<KeyValuePair<string, IReadOnlyList<string>>> Properties()
    {
        var written = new List<KeyValuePair<string, IReadOnlyList<string>>>();
        void Put(string name, string? value)
        {
            if (value is not null) written.Add(new(name, [value]));
        }

        Put(nameof(Version), Text(Version));
        Put(nameof(Kind), Kind.ToString());
        Put(nameof(Prompt), Prompt);
        Put(nameof(NegativePrompt), NegativePrompt);
        Put("ModelProvider", Model.Provider);
        Put("ModelId", Model.Id);
        Put("ModelName", Model.Name);
        Put("ModelHighQuality", Model.HighQuality ? "True" : null);
        Put("ModelForeign", Model.Foreign ? "True" : null);
        Put(nameof(Aspect), Aspect);
        Put(nameof(Resolution), Resolution);
        Put(nameof(Detail), Detail);
        Put(nameof(Width), Width > 0 ? Text(Width) : null);
        Put(nameof(Height), Height > 0 ? Text(Height) : null);
        Put(nameof(Seed), Seed is { } seed ? Text(seed) : null);
        Put(nameof(Steps), Steps is { } steps ? Text(steps) : null);
        Put(nameof(StepsOwn), Steps is not null && StepsOwn ? "True" : null);
        Put(nameof(Guidance), Guidance is { } guidance ? Text(guidance) : null);
        Put(nameof(GuidanceOwn), Guidance is not null && GuidanceOwn ? "True" : null);
        Put(nameof(Lora), Lora);
        Put(nameof(LoraStrength), LoraStrength is { } strength ? Text(strength) : null);
        Put(nameof(TransparentBackground), TransparentBackground ? "True" : null);
        if (Sources.Count > 0) written.Add(new(nameof(Sources), Sources));
        Put(nameof(Masked), Masked ? "True" : null);
        Put(nameof(Area), Area is { } area ? $"{Text(area.X)},{Text(area.Y)},{Text(area.Width)},{Text(area.Height)}" : null);
        Put(nameof(Batch), Batch);
        Put(nameof(Index), Batch is null ? null : Text(Index));
        Put(nameof(Count), Batch is null ? null : Text(Count));
        Put(nameof(Made), Made == default ? null : Made.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        Put(nameof(App), App);

        var known = written.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        written.AddRange(Kept.Where(p => !known.Contains(p.Key) && !Known.Contains(p.Key)));
        return written;
    }

    /// <summary>
    /// The record <paramref name="properties"/> of <see cref="Namespace"/> describe; null where they hold no kind, prompt or
    /// model — not a record at all. What it does not know is kept in <see cref="Kept"/>.
    /// </summary>
    public static MadeWith? FromProperties(IReadOnlyDictionary<string, IReadOnlyList<string>> properties)
    {
        string? One(string name) => properties.TryGetValue(name, out var values) && values.Count > 0 ? values[0] : null;
        int? Whole(string name) => int.TryParse(One(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
        double? Number(string name) => double.TryParse(One(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
        bool Flag(string name) => string.Equals(One(name), "True", StringComparison.OrdinalIgnoreCase);

        if (!Enum.TryParse<MakingKind>(One(nameof(Kind)), ignoreCase: false, out var kind) || !Enum.IsDefined(kind)) return null;
        if (One(nameof(Prompt)) is not { } prompt || One("ModelName") is not { } name) return null;

        MadeArea? area = null;
        if (One(nameof(Area))?.Split(',') is { Length: 4 } corners
            && corners.Select(c => int.TryParse(c, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : (int?)null).ToArray() is
               [{ } x, { } y, { } width, { } height])
            area = new MadeArea(x, y, width, height);

        return new MadeWith
        {
            Version               = Whole(nameof(Version)) ?? CurrentVersion,
            Kind                  = kind,
            Prompt                = prompt,
            NegativePrompt        = One(nameof(NegativePrompt)),
            Model                 = new MadeModel(One("ModelProvider") ?? "", One("ModelId") ?? name, name, Flag("ModelHighQuality")) { Foreign = Flag("ModelForeign") },
            Aspect                = One(nameof(Aspect)),
            Resolution            = One(nameof(Resolution)),
            Detail                = One(nameof(Detail)),
            Width                 = Whole(nameof(Width)) ?? 0,
            Height                = Whole(nameof(Height)) ?? 0,
            Seed                  = Whole(nameof(Seed)) is >= 0 and var seed ? seed : null,
            Steps                 = Whole(nameof(Steps)),
            StepsOwn              = Flag(nameof(StepsOwn)),
            Guidance              = Number(nameof(Guidance)),
            GuidanceOwn           = Flag(nameof(GuidanceOwn)),
            Lora                  = One(nameof(Lora)),
            LoraStrength          = Number(nameof(LoraStrength)),
            TransparentBackground = Flag(nameof(TransparentBackground)),
            Sources               = properties.TryGetValue(nameof(Sources), out var sources) ? sources : [],
            Masked                = Flag(nameof(Masked)),
            Area                  = area,
            Batch                 = One(nameof(Batch)),
            Index                 = Whole(nameof(Index)) ?? 0,
            Count                 = Whole(nameof(Count)) ?? 1,
            Made                  = DateTimeOffset.TryParse(One(nameof(Made)), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var made) ? made : default,
            App                   = One(nameof(App)),
            Kept                  = properties.Where(p => !Known.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
        };
    }

    /// <summary>Every property this version of the record reads.</summary>
    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        nameof(Version), nameof(Kind), nameof(Prompt), nameof(NegativePrompt), "ModelProvider", "ModelId", "ModelName", "ModelHighQuality",
        "ModelForeign", nameof(Aspect), nameof(Resolution), nameof(Detail), nameof(Width), nameof(Height), nameof(Seed), nameof(Steps),
        nameof(StepsOwn), nameof(Guidance), nameof(GuidanceOwn), nameof(Lora), nameof(LoraStrength), nameof(TransparentBackground),
        nameof(Sources), nameof(Masked), nameof(Area), nameof(Batch), nameof(Index), nameof(Count), nameof(Made), nameof(App),
    };

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Text(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
