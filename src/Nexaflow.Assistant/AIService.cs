using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Search;
using Nexaflow.Search;
using Nexaflow.Providers.Common;
using System.IO;
using System.Text;
using System.Diagnostics;
using Nexaflow.AiHost.Client;

using System.Text.Json.Nodes;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.AiHost.Provisioning;
using Nexaflow.Providers.Local;
using Nexaflow.AiHost.Catalog;
using Nexaflow.Session.Localization;
using Nexaflow.Media.Audio;
using Nexaflow.Assistant.Requests;

namespace Nexaflow.Assistant;

public sealed class AIService : IWorkspaceAssistant, IAnswersRequests
{
    // ── Provider registry ─────────────────────────────────────────────────
    // Keyed by ability-grid column id: each entry is a model-bound execution instance for that column.

    private readonly Dictionary<string, IAiProvider> _providers = [];

    private AiConfig? _abilityConfig;

    /// <summary>Registers the execution provider for an ability-grid column. Called by WorkspaceManager.</summary>
    public void Register(string columnId, IAiProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (_providers.TryGetValue(columnId, out var replaced)) replaced.AvailabilityChanged -= OnProviderAvailabilityChanged;
        _providers[columnId] = provider;
        provider.AvailabilityChanged += OnProviderAvailabilityChanged;
    }

    /// <summary>Clears all registered execution providers (before a hot re-registration).</summary>
    public void ClearProviders()
    {
        foreach (var provider in _providers.Values) provider.AvailabilityChanged -= OnProviderAvailabilityChanged;
        _providers.Clear();
    }

    public void UseProviders(IReadOnlyDictionary<string, IAiProvider> execution)
    {
        ClearProviders();
        foreach (var (columnId, provider) in execution)
            Register(columnId, provider);
    }

    public void ReleaseProviders() => ClearProviders();

    /// <summary>Lets go of the providers it listened to: they are pooled, and outlive this assistant, so a provider another
    /// workspace still uses must not keep this one — and its runtime — alive.</summary>
    public void Dispose() => ClearProviders();

    private void OnProviderAvailabilityChanged(object? sender, EventArgs e) => _workspace.RaiseProvidersChanged();

    /// <summary>The speech-to-text model that serves Speech In now — the first available in its chain — or null.</summary>
    public ISpeechToTextProvider? SpeechToText => Candidates<ISpeechToTextProvider>(AiAbility.SpeechIn).FirstOrDefault();

    /// <summary>The Speech Out chain's first model that can speak now, or null.</summary>
    public ITextToSpeechProvider? TextToSpeech => Candidates<ITextToSpeechProvider>(AiAbility.SpeechOut).FirstOrDefault();

    /// <summary>The Image Generation chain's first model that can draw now, or null.</summary>
    public IImageGenerationProvider? ImageGenerator => Candidates<IImageGenerationProvider>(AiAbility.ImageGeneration).FirstOrDefault();

    /// <summary>The Image Generation (HQ) chain's first model that can draw now, or null.</summary>
    public IImageGenerationProvider? HighQualityImageGenerator => Candidates<IImageGenerationProvider>(AiAbility.HighQualityImageGeneration).FirstOrDefault();

    /// <summary>The Image Editing chain's first model that works from pictures now, or null.</summary>
    public IImageGenerationProvider? ImageEditor => Candidates<IImageGenerationProvider>(AiAbility.ImageEditing).FirstOrDefault(p => p.MaxSources > 0);

    /// <summary>The Video Generation chain's first model that can make a clip now, or null.</summary>
    public IVideoGenerationProvider? VideoGenerator => Candidates<IVideoGenerationProvider>(AiAbility.VideoGeneration).FirstOrDefault();

    public IVideoGenerationProvider? HighQualityVideoGenerator => Candidates<IVideoGenerationProvider>(AiAbility.HighQualityVideoGeneration).FirstOrDefault();

    public IReadOnlyList<int> PictureClipLengths
        => Generation.GenerateVideoTool.ForPictures(VideoGenerator, HighQualityVideoGenerator)?.Lengths ?? [];

    public void MakeClipFromPicture(ClipFromPicture clip)
    {
        if (Generation.GenerateVideoTool.ForPictures(VideoGenerator, HighQualityVideoGenerator) is null)
            throw new InvalidOperationException("This workspace has no model that makes a clip from a picture.");
        if (_workspace.ShellServices is not { } shell || _jobs is not { } jobs)
            throw new InvalidOperationException("This workspace runs no background jobs.");

        // The picture waits in a file of its own until the job has read it, and goes with the job.
        var picture = Path.Combine(Path.GetTempPath(), "Nexaflow", "clip-pictures", $"{Guid.NewGuid():N}.png");
        Directory.CreateDirectory(Path.GetDirectoryName(picture)!);
        File.WriteAllBytes(picture, clip.Png);

        // The call generate_video would be given, run as the assistant's slow calls run — but the user's, so nothing is asked.
        // It reads only its picture, and the clip opens as a draft for the user to save where they choose.
        var tool = new Generation.GenerateVideoTool(VideoGenerator, HighQualityVideoGenerator,
                                                    Generation.GeneratedFiles.For(shell, new PathScope([picture], [], _workspace.Vfs.GetNameComparison)), _framing);
        var arguments = new JsonObject
        {
            ["prompt"]      = clip.Description,
            ["seconds"]     = clip.Seconds,
            ["shape"]       = clip.Portrait ? "portrait" : "landscape",
            ["first_frame"] = picture,
        };
        jobs.Start(tool, arguments, origin: null).Ended.ContinueWith(_ =>
        {
            try { File.Delete(picture); } catch (IOException) { /* the temp folder's own clean-up has it */ }
        }, TaskScheduler.Default);
    }

    public PictureMaking? MakesPictures => ImageGenerator is null && HighQualityImageGenerator is null
        ? null
        : new(PictureChoicesOf(ImageGenerator, AllowsAdultContent), PictureChoicesOf(HighQualityImageGenerator, AllowsAdultContent));

    public PictureChoices? EditsPictures => PictureChoicesOf(ImageEditor, AllowsAdultContent);

        /// <summary>Whether the app allows adult content: not while Enhanced AI Protection Mode is on, as it is by default
        /// (<see cref="ShellConfig.EnhancedAiProtection"/>). Read where it is offered, so a change applies to the next choice made.</summary>
    private bool AllowsAdultContent => !_shell.EnhancedAiProtection;

        /// <summary>The check every picture made passes while Enhanced AI Protection Mode is on; null while it is off.</summary>
        private IPictureCheck? PictureCheck => _shell.EnhancedAiProtection ? _pool.Service<PictureChecking>() : null;

    /// <summary>What <paramref name="model"/> lets a picture be asked for with, as <c>generate_image</c> names it.</summary>
    private static PictureChoices? PictureChoicesOf(IImageGenerationProvider? model, bool allowsAdultContent)
    {
        if (model?.Settings is not { } offered) return null;
        var settings = Generation.GenerateImageTool.Offerable(offered, allowsAdultContent);
        return new([.. settings.Aspects.Select(a => a.ToString())])
        {
            Resolutions            = settings.Resolutions,
            Details                = [.. settings.Details.Select(Generation.GenerateImageTool.DetailName)],
            Seeds                  = settings.Seeds,
            NegativePrompts        = settings.NegativePrompts,
            TransparentBackgrounds = settings.TransparentBackgrounds,
            Loras                  = [.. settings.Loras.Select(l => new PictureLora(l.Id, l.Name, l.Description, l.NegativePrompts)
                                      {
                                          OwnSampler = l.OwnSampler,
                                          Strength   = RangeOf(l.Strength),
                                      })],
            Model                  = model.ModelName,
            Steps                  = RangeOf(settings.Steps),
            Guidance               = RangeOf(settings.Guidance),
            Sources                = model.MaxSources,
            Masks                  = model.Masks,
            KeepsSourceProportions = settings.KeepsSourceProportions,
            MaxPictures            = settings.MaxPictures,
        };
    }

    private static PictureRange? RangeOf(SettingRange? range) => range is null ? null : new(range.Min, range.Max, range.Default);

    public PictureJob MakePicture(PictureAsked picture)
    {
        if (ImageGenerator is null && HighQualityImageGenerator is null)
            throw new InvalidOperationException("This workspace has no model that draws pictures.");
        var (shell, jobs, target) = UsersJob(picture.Path);
        var landed = Landings(picture.Count);

        // The call generate_image would be given, run as the assistant's slow calls run — but the user's, so nothing is asked.
        // It saves only where the user named, and opens the picture once it is there unless whoever asked takes it in.
        var tool = new Generation.GenerateImageTool(ImageGenerator, HighQualityImageGenerator,
                                                    Generation.GeneratedFiles.For(shell, new PathScope([], [Path.GetDirectoryName(target)!], _workspace.Vfs.GetNameComparison), picture.OpensWhenMade, _history),
                                                    AllowsAdultContent, PictureCheck, picture.MadeAs, Landed(landed));
        var arguments = new JsonObject
        {
            ["prompt"]  = picture.Prompt,
            ["path"]    = target,
            ["quality"] = picture.HighQuality ? "high" : "standard",
        };
        if (picture.Aspect is { } aspect)                    arguments["shape"]                  = aspect;
        if (picture.Resolution is { } resolution)            arguments["resolution"]             = resolution;
        if (picture.Detail is { } detail)                    arguments["detail"]                 = detail;
        if (picture.Seed is { } seed)                        arguments["seed"]                   = seed;
        if (picture.NegativePrompt is { Length: > 0 } keep)  arguments["negative_prompt"]        = keep;
        if (picture.TransparentBackground)                   arguments["transparent_background"] = true;
        if (picture.Lora is { Length: > 0 } lora)            arguments["lora"]                   = lora;
        if (picture.Steps is { } steps)                      arguments["steps"]                  = steps;
        if (picture.Guidance is { } guidance)                arguments["guidance"]               = guidance;
        if (picture.LoraStrength is { } strength)            arguments["lora_strength"]          = strength;
        if (picture.Count > 1)                               arguments["count"]                  = picture.Count;
        var (_, job, ended) = jobs.Start(tool, arguments, origin: null);
        return PictureJobOf(job, ended, landed);
    }

    public PictureJob EditPicture(PictureEditAsked edit)
    {
        if (ImageEditor is not { } editor) throw new InvalidOperationException("This workspace has no model that works from pictures.");
        var (shell, jobs, target) = UsersJob(edit.Path);
        var landed = Landings(edit.Count);

        // The call edit_image would be given, the user's: it reads only the pictures the user gave it and saves only where they named.
        string[] given = [.. edit.Sources, .. edit.Mask is { } stencil ? [stencil] : Array.Empty<string>()];
        var tool = new Generation.EditImageTool(editor, Generation.GeneratedFiles.For(shell, new PathScope(given, [Path.GetDirectoryName(target)!], _workspace.Vfs.GetNameComparison), edit.OpensWhenMade, _history),
                                                PictureCheck, edit.MadeAs, edit.Area, Landed(landed));
        var arguments = new JsonObject
        {
            ["instruction"] = edit.Instruction,
            ["path"]        = target,
            ["sources"]     = new JsonArray([.. edit.Sources.Select(s => JsonValue.Create(s))]),
        };
        if (edit.Mask is { } mask) arguments["mask"] = mask;
        if (edit.Seed is { } seed) arguments["seed"] = seed;
        if (edit.Steps is { } steps) arguments["steps"] = steps;
        if (edit.Guidance is { } guidance) arguments["guidance"] = guidance;
        if (edit.Count > 1) arguments["count"] = edit.Count;
        var (_, job, ended) = jobs.Start(tool, arguments, origin: null);
        return PictureJobOf(job, ended, landed);
    }

    /// <summary>
    /// A user's picture job: one task for each picture asked for, each completed by the tool as its picture lands, and every one
    /// still waiting completed with nothing once the job ends — stopped, failed or refused.
    /// </summary>
    private static PictureJob PictureJobOf(BackgroundJobs.Job job, Task ended, TaskCompletionSource<string?>[] landed)
    {
        _ = ended.ContinueWith(_ => { foreach (var picture in landed) picture.TrySetResult(null); }, TaskScheduler.Default);
        var made = new PictureJob([.. landed.Select(l => l.Task)], () => { if (job.Task.StopCommand.CanExecute(null)) job.Task.StopCommand.Execute(null); })
        {
            Progress = job.Task.Detail,
        };
        void Follow(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(BackgroundTask.Detail)) made.Progress = job.Task.Detail;
        }
        job.Task.PropertyChanged += Follow;
        _ = made.Made.ContinueWith(_ => job.Task.PropertyChanged -= Follow, TaskScheduler.Default);
        return made;
    }

    /// <summary>A task for each of <paramref name="count"/> pictures, completed as each lands.</summary>
    private static TaskCompletionSource<string?>[] Landings(int count) =>
        [.. Enumerable.Range(0, Math.Max(1, count)).Select(_ => new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously))];

    private static Action<int, string?> Landed(TaskCompletionSource<string?>[] landed) =>
        (index, path) => { if (index < landed.Length) landed[index].TrySetResult(path); };

    public ClipChoices? MakesClips => Generation.GenerateVideoTool.FromDescriptionOf(VideoGenerator, HighQualityVideoGenerator) is not { } model
        ? null
        : new([.. model.Settings.Aspects.Select(a => a.ToString())], model.Lengths)
        {
            Resolutions     = [.. model.Settings.Resolutions.Select(r => new ClipResolution(r.Name, r.OnlyLengths))],
            Seeds           = model.Settings.Seeds,
            NegativePrompts = model.Settings.NegativePrompts,
        };

    public void MakeClip(ClipAsked clip)
    {
        if (Generation.GenerateVideoTool.FromDescriptionOf(VideoGenerator, HighQualityVideoGenerator) is null)
            throw new InvalidOperationException("This workspace has no model that makes clips.");
        var (shell, jobs, target) = UsersJob(clip.Path);

        // The call generate_video would be given for a clip from a description, run as the user's: nothing is asked.
        var tool = new Generation.GenerateVideoTool(VideoGenerator, HighQualityVideoGenerator,
                                                    Generation.GeneratedFiles.For(shell, new PathScope([], [Path.GetDirectoryName(target)!], _workspace.Vfs.GetNameComparison)), _framing);
        var arguments = new JsonObject
        {
            ["prompt"]  = clip.Prompt,
            ["path"]    = target,
            ["seconds"] = clip.Seconds,
        };
        if (clip.Aspect is { } aspect)                   arguments["shape"]           = aspect;
        if (clip.Resolution is { } resolution)           arguments["resolution"]      = resolution;
        if (clip.Seed is { } seed)                       arguments["seed"]            = seed;
        if (clip.NegativePrompt is { Length: > 0 } keep) arguments["negative_prompt"] = keep;
        jobs.Start(tool, arguments, origin: null);
    }

    /// <summary>What a job the user sets going to make a file at <paramref name="path"/> runs with, and the file's full path.</summary>
    /// <exception cref="InvalidOperationException">The workspace runs no background jobs, or the file's folder is not there.</exception>
    private (IShellServices Shell, BackgroundJobs Jobs, string Target) UsersJob(string path)
    {
        if (_workspace.ShellServices is not { } shell || _jobs is not { } jobs)
            throw new InvalidOperationException("This workspace runs no background jobs.");
        var target = Path.GetFullPath(path);
        if (!Directory.Exists(Path.GetDirectoryName(target)))
            throw new InvalidOperationException($"There is no folder to save '{Path.GetFileName(target)}' in.");
        return (shell, jobs, target);
    }

    // ── Whole documents ────────────────────────────────────────────────────

    public void SummarizeDocument(DocumentAsked document) => StartDocumentJob(document, tools => tools.Summary, []);

    public void TranslateDocument(DocumentAsked document, string language) =>
        StartDocumentJob(document, tools => tools.Translation, new JsonObject { [Documents.TranslateDocumentTool.LanguageParameter] = language });

    /// <summary>
    /// The call a whole-document tool would be given, run as the assistant's slow calls run — but the user's, so nothing is asked,
    /// and the document is what their editor holds now, edits not yet saved included.
    /// </summary>
    private void StartDocumentJob(DocumentAsked document, Func<Documents.DocumentTools, IClientTool> tool, JsonObject arguments)
    {
        if (_jobs is not { } jobs) throw new InvalidOperationException("This workspace runs no background jobs.");

        var path = Path.GetFullPath(document.Path);
        if (DocumentToolsFor(new PathScope([path], [], _workspace.Vfs.GetNameComparison), asked => string.Equals(asked, path, StringComparison.OrdinalIgnoreCase) ? document with { Path = path } : null) is not { } tools)
            throw new InvalidOperationException("This workspace has no model in its Documents row.");

        arguments[Documents.DocumentJob.DocumentParameter] = path;
        jobs.Start(tool(tools), arguments, origin: null);
    }

    /// <summary>The whole-document work under way in this workspace, by document — whoever set it going.</summary>
    private readonly Documents.DocumentWorkLedger _documentWork = new();

    public IDocumentWorkWatch WatchDocumentWork(string path) => _documentWork.Watch(path);

    /// <summary>
    /// The whole-document tools, working on what <paramref name="scope"/> holds — a document saying what <paramref name="written"/>
    /// says of it where that is not null — or null where the workspace's Documents row has no model now, or there is no shell to
    /// open what they make in.
    /// </summary>
    private Documents.DocumentTools? DocumentToolsFor(PathScope scope, Func<string, DocumentAsked?> written)
    {
        if (GetProvider(AiAbility.Documents) is null || _workspace.ShellServices is not { } shell) return null;

        return new Documents.DocumentTools(new Documents.DocumentJob(DocumentModelAsync, _workspace.Workspace.DocumentNotesDir, scope, written,
                                                                     Generation.GeneratedFiles.For(shell, scope), _pool.ActivityManager,
                                                                                                                                  _documentWork));
    }

    /// <summary>
    /// The Documents model, held for one job: the first of its row available now, with what it reads at once — what it says, or
    /// what Nexaflow's own models are taken to read where it says nothing. Null where none is available.
    /// </summary>
    private async Task<Nexaflow.IO.Documents.Processing.IDocumentModel?> DocumentModelAsync(CancellationToken ct)
    {
        if (CandidateColumns<ILlmProvider>(AiAbility.Documents).FirstOrDefault() is not ({ } column, { } provider)) return null;

        // A document's passages are work nobody is watching: asked as such, where the model gives such work room of its own.
        var info = await InfoOfAsync(provider, ct);
        string key = $"{column.ProviderName}/{column.Model}";
        return info?.Background is { } background
            ? new Documents.WorkspaceDocumentModel(provider, key, background.ContextTokens, _shell, background.RepliesAtOnce, sharesContext: false)
            : new Documents.WorkspaceDocumentModel(provider, key, info?.ContextWindowTokens is > 0 and var tokens ? tokens : OwnedFallbackContext,
                                                   _shell, info?.RepliesAtOnce);
    }

    /// <summary>
    /// Whether a spoken conversation can be held now in <paramref name="language"/>: something listens, a voice speaks the language,
    /// and a model answers. Where it cannot, the mic is not offered.
    /// </summary>
    public bool CanConverse(string language)
        => CandidateColumns<ISpeechToTextProvider>(AiAbility.SpeechIn).FirstOrDefault() is { Column: not null }
           && TextToSpeech is { } voice && voice.Speaks(language) && GetProvider(AiAbility.GeneralIntelligence) is not null;

    /// <summary>The language a spoken conversation is held in: the app's, as its two-letter code.</summary>
    public string ConversationLanguage => _language.Current[..2].ToLowerInvariant();

    /// <summary>
    /// Whether the mic can start a spoken conversation now: Speech In has a model to listen with — one still to download counts, the
    /// first press offering it — and the workspace's models can hold a conversation in <see cref="ConversationLanguage"/>
    /// (<see cref="CanConverse"/>).
    /// </summary>
    public bool CanHoldSpokenConversation => StatusOf(AiAbility.SpeechIn).IsUsable && CanConverse(ConversationLanguage);

    /// <summary>Whether the model that holds the conversation has made way on its GPU for a picture being drawn: a reply
    /// waits for it until the picture is done.</summary>
    public bool ConversationMakingWay => GetProvider(AiAbility.GeneralIntelligence) is { IsMakingWay: true };

    /// <summary>Raised, on whichever thread it happened, when the workspace's models change, or one becomes available,
    /// stops being, or makes way for a picture.</summary>
    public event EventHandler? ProvidersChanged
    {
        add => _workspace.ProvidersChanged += value;
        remove => _workspace.ProvidersChanged -= value;
    }

    /// <summary>Raised, on whichever thread it happened, when <see cref="CanHoldSpokenConversation"/> or <see cref="OwnModelsUnreachable"/>
    /// may have changed: the workspace's models changed, or the host Nexaflow's own models run in came into or went out of reach.</summary>
    public event EventHandler? ReadinessChanged
    {
        add
        {
            _workspace.ProvidersChanged += value;
            if (_pool.Service<IAiHost>() is { } host) host.ReachabilityChanged += value;
        }
        remove
        {
            _workspace.ProvidersChanged -= value;
            if (_pool.Service<IAiHost>() is { } host) host.ReachabilityChanged -= value;
        }
    }

    public AiAbilityStatus StatusOf(AiAbility ability) => _readiness.StatusOf(ability);

    public event EventHandler? AbilitiesChanged
    {
        add => _workspace.ProvidersChanged += value;
        remove => _workspace.ProvidersChanged -= value;
    }

    public Task<bool> MakeReadyAsync(AiAbility ability, CancellationToken ct = default) => _readiness.MakeReadyAsync(ability, ct);

    public IAiAbilityGate Gate(params AiAbility[] abilities) => new AiAbilityGate(this, abilities);

    /// <summary>Loads the ability-to-column mapping. Called once per context when providers are ready.</summary>
    public void LoadAbilityConfig(AiConfig config) => _abilityConfig = config;

    /// <summary>
    /// The providers that can serve <paramref name="ability"/> now, in its chain's order: each column the chain
    /// names whose provider is registered, of the ability's kind, and available. Unavailability moves a chain
    /// on; a request that fails does not — it has cost its whole latency already.
    /// </summary>
    private IEnumerable<T> Candidates<T>(AiAbility ability) where T : class, IAiProvider
        => CandidateColumns<T>(ability).Select(c => c.Provider);

    /// <summary>The providers that can serve <paramref name="ability"/> now, as <see cref="Candidates"/> gives them, each with
    /// the column that holds it.</summary>
    private IEnumerable<(ProviderModelPair Column, T Provider)> CandidateColumns<T>(AiAbility ability) where T : class, IAiProvider
    {
        if (_abilityConfig is null || !_abilityConfig.Assignments.TryGetValue(ability.ToString(), out var chain))
            yield break;

        foreach (var columnId in chain.ColumnIds)
            if (_providers.TryGetValue(columnId, out var p) && p is T served && p.IsAvailable
                && _abilityConfig.Columns.FirstOrDefault(c => c.Id == columnId) is { } column)
                yield return (column, served);
    }

    /// <summary>The language model that serves <paramref name="ability"/>: the first available in its chain, or null.</summary>
    private ILlmProvider? GetProvider(AiAbility ability) => Candidates<ILlmProvider>(ability).FirstOrDefault();

    /// <summary>
    /// The Image Recognition model when it is not the conversation's own — null when none is set or it is the same.
    /// The SAME pooled instance serves two abilities on the same (config, model), so reference equality means "the
    /// image model and the conversation model are the same model".
    /// </summary>
    private ILlmProvider? SeparateImageModel(ILlmProvider conversation)
        => GetProvider(AiAbility.ImageRecognition) is { } image && !ReferenceEquals(image, conversation) ? image : null;

    /// <summary>
    /// Where a request to <paramref name="ability"/> goes, or null when no model serves it now. A row of models of one kind —
    /// all on this machine, or all elsewhere — gives it to the first available. A row holding both has it judged
    /// (<see cref="RequestTriage"/>): light work goes to the machine's model, with the larger one to hand it over to should it get
    /// stuck; the rest goes to the larger model, which may hand reading to the machine's.
    /// </summary>
    private async Task<ModelRoute?> RouteAsync(AiAbility ability, string request, IReadOnlyList<LlmMessage> history, CancellationToken ct)
    {
        var models = Candidates<ILlmProvider>(ability).ToList();
        if (models.Count == 0) return null;

        var local  = models.FirstOrDefault(m => m.Residency == DataResidency.StaysOnMachine);
        var larger = models.FirstOrDefault(m => m.Residency == DataResidency.LeavesMachine);
        if (local is null || larger is null) return new(models[0]);

        var suits = await RequestTriage.SuitsAsync(GetProvider(AiAbility.Disambiguation), local, request, history, ct);
        return (suits ?? ReferenceEquals(models[0], local)) ? new(local, HandOverTo: larger) : new(larger, Reader: local);
    }

    /// <summary>Whether a spoken request needs thought before its answer, as the Disambiguation model judges it.</summary>
    public Task<bool> NeedsThoughtAsync(string request, IReadOnlyList<LlmMessage> history, CancellationToken ct)
        => RequestTriage.NeedsThoughtAsync(GetProvider(AiAbility.Disambiguation), request, history, ct);

    /// <summary>
    /// The tools a page itself offers the model: its own, and the search a searchable page gets for declaring it. What the agent offers for
    /// a page, and what a suite names as a page's tools, are this one answer.
    /// </summary>
    internal static List<IClientTool> PageToolsOf(IPageViewModel? page)
    {
        var tools = new List<IClientTool>(page?.GetClientTools() ?? []);

        // A searchable page gets its search tools automatically — declaring ISearchable is the whole
        // opt-in, so no feature has to remember to hand them out in GetClientTools.
        if (page is ISearchable searchable)
            tools.AddRange(new SearchClientTools(searchable).Tools);
        return tools;
    }

    /// <summary>
    /// The tools the workspace offers on every page, beside the page's own: the shell's (local time, open windows and tabs, the shell tools),
    /// what the workspace can make — a picture, text read aloud, a clip — where it has a model for each now, or one of Nexaflow's own waiting
    /// on its download, and what it can work through as a whole — a document summarised or translated — where its Documents row has a model now.
    /// </summary>
    internal List<IClientTool> WorkspaceTools(PathScope scope, IPageViewModel? page = null)
    {
        var tools = new List<IClientTool>(new ShellAi.ShellAiContext(_workspace, _features, _security).BuildTools(scope, page));

        if (_workspace.ShellServices is { } shell)
        {
            var made = Generation.GeneratedFiles.For(shell, scope, history: _history);
            tools.AddRange(new Generation.GenerationTools(ImageGenerator, HighQualityImageGenerator, ImageEditor, TextToSpeech, VideoGenerator,
                                                          HighQualityVideoGenerator, made, _framing, AllowsAdultContent, PictureCheck).Tools);
            tools.AddRange(AwaitingMakingTools(made));
        }

        if (DocumentToolsFor(scope, _ => null) is { } documents) tools.AddRange(documents.Tools);
        return tools;
    }

    /// <summary>
    /// The context and tools a run offers the model: the shell's (time, workspace, open tabs, its tools, the help the
    /// app ships) and the page's own, when <paramref name="includeContext"/>; nothing when not.
    /// </summary>
    private (string Context, List<IClientTool> Tools, PathScope Scope) GatherContext(IPageViewModel? page, bool includeContext)
    {
        if (!includeContext) return ("No specific context.", [], PathScope.None);

        var pageContext = page?.GetContext() ?? "No specific context.";
        // Every tool that takes a path is held to what the user has shown the assistant: the page's files and folders.
        var scope       = Agent.RunScope.Of(page, _workspace.Vfs);
        var tools       = PageToolsOf(page);

        // Fold in shell-level context + tools (local time, workspace, open windows/tabs, and the shell tools, what the workspace
        // can make and work through) alongside the active page's.
        var shellCtx = new ShellAi.ShellAiContext(_workspace, _features, _security);
        tools.AddRange(WorkspaceTools(scope, page));

        // What the features offer on every page — the help the app ships among it. A model that was not trained on Nexaflow otherwise has to
        // guess at what a document can hold or what a page can do, and a guess reads exactly like knowing.
        tools.AddRange(_standingTools ??= _features.GetStandingClientTools(_workspace));

        // The page first — it is what the request is about — then where it sits.
        return (pageContext + "\n\n" + shellCtx.BuildContext(), [.. tools.Select(Offered).OfType<IClientTool>()], scope);
    }

    /// <summary>
    /// <paramref name="tool"/> as it is offered: left out where an ability it needs has no model to serve it, offering the
    /// download first where one waits on it (<see cref="DownloadFirstTool"/>), and as it is otherwise.
    /// </summary>
    private IClientTool? Offered(IClientTool tool)
    {
        if (tool.Needs.Count == 0) return tool;
        var waiting = tool.Needs.Where(a => !ServedNow(a)).ToList();
        if (waiting.Count == 0) return tool;
        if (!waiting.All(a => StatusOf(a).IsUsable)) return null;
        return new DownloadFirstTool(tool, waiting, MakeReadyAsync);
    }

    /// <summary>
    /// Whether a model serves <paramref name="ability"/> now, as a tool needs it: Image Recognition is met too by a General
    /// Intelligence model that sees pictures itself, and Speech In by one that hears — a tool's picture or recording reaches the
    /// model either way (<see cref="ResolveToolImagesAsync"/>, <see cref="ResolveToolAudioAsync"/>).
    /// </summary>
    private bool ServedNow(AiAbility ability) => ability switch
    {
        AiAbility.ImageRecognition when GetProvider(AiAbility.GeneralIntelligence) is { SupportsImages: true } => true,
        AiAbility.SpeechIn when GetProvider(AiAbility.GeneralIntelligence) is { SupportsAudio: true } => true,
        _ => StatusOf(ability).State == AiAbilityState.Ready,
    };

    /// <summary>
    /// The making tools of rows that no model serves now but whose model of Nexaflow's own waits on its download: each made from
    /// the waiting model, and offering its download when called. One family at a time, so a call offers only its own downloads.
    /// </summary>
    private IEnumerable<IClientTool> AwaitingMakingTools(Generation.GeneratedFiles made)
    {
        if (ImageGenerator is null && HighQualityImageGenerator is null)
            foreach (var tool in Awaiting(made, [AiAbility.ImageGeneration, AiAbility.HighQualityImageGeneration],
                                          p => new(p[0] as IImageGenerationProvider, p[1] as IImageGenerationProvider, null, null, null, null, made, _framing)))
                yield return tool;
        if (ImageEditor is null)
            foreach (var tool in Awaiting(made, [AiAbility.ImageEditing], p => new(null, null, p[0] as IImageGenerationProvider, null, null, null, made, _framing)))
                yield return tool;
        if (TextToSpeech is null)
            foreach (var tool in Awaiting(made, [AiAbility.SpeechOut], p => new(null, null, null, p[0] as ITextToSpeechProvider, null, null, made, _framing)))
                yield return tool;
        if (VideoGenerator is null && HighQualityVideoGenerator is null)
            foreach (var tool in Awaiting(made, [AiAbility.VideoGeneration, AiAbility.HighQualityVideoGeneration],
                                          p => new(null, null, null, null, p[0] as IVideoGenerationProvider, p[1] as IVideoGenerationProvider, made, _framing)))
                yield return tool;
    }

    /// <summary>The tools <paramref name="build"/> makes from the waiting models of <paramref name="rows"/>, each offering their
    /// downloads first; none where no row waits on one.</summary>
    private IEnumerable<IClientTool> Awaiting(Generation.GeneratedFiles made, AiAbility[] rows, Func<IAiProvider?[], Generation.GenerationTools> build)
    {
        var waiting = rows.Where(r => StatusOf(r).State is AiAbilityState.NeedsDownload or AiAbilityState.Downloading).ToList();
        if (waiting.Count == 0) return [];
        var providers = rows.Select(r => waiting.Contains(r) ? Registered(r) : null).ToArray();
        return build(providers).Tools.Select(t => new DownloadFirstTool(t, waiting, MakeReadyAsync));
    }

    /// <summary>The first provider registered for a column of <paramref name="ability"/>'s chain, available or not.</summary>
    private IAiProvider? Registered(AiAbility ability)
        => _abilityConfig?.Assignments.GetValueOrDefault(ability.ToString()) is { } chain
            ? chain.ColumnIds.Select(id => _providers.GetValueOrDefault(id)).FirstOrDefault(p => p is not null)
            : null;

    /// <summary>
    /// Context window (in tokens) for the model assigned to General Intelligence,
    /// or null if no provider is configured or the provider doesn't expose model info.
    /// </summary>
    public async Task<int?> GetConversationContextWindowAsync(CancellationToken ct = default)
    {
        var provider = GetProvider(AiAbility.GeneralIntelligence);
        if (provider is null) return null;
        try
        {
            var info = await provider.GetModelInfoAsync(ct);
            return info?.ContextWindowTokens;
        }
        catch { return null; }
    }

    // ── Nexaflow's own models ──────────────────────────────────────────────

    /// <summary>The workspace's models of Nexaflow's own: each column whose provider runs its model in the AI host, once
    /// per model.</summary>
    private IReadOnlyList<OwnedModelInUse> OwnedModelsInUse()
    {
        if (_abilityConfig is null) return [];
        var used = new List<OwnedModelInUse>();
        foreach (var column in _abilityConfig.Columns)
            if (_providers.TryGetValue(column.Id, out var provider) && provider.Harness == ModelHarness.Owned && provider is IHostModelCatalog catalog
                && used.All(u => u.ModelId != column.Model))
                used.Add(new OwnedModelInUse(column.Model, NameOf(provider, column.Model), column.Kind, provider, catalog));
        return used;

        static string NameOf(IAiProvider provider, string model)
            => provider is ILocalModelCatalog local && local.Catalog.FirstOrDefault(m => m.Id == model) is { } entry ? entry.DisplayName : model;
    }

    /// <summary>Whether the workspace's ability grid names any model of Nexaflow's own — what the host being out of reach takes away.</summary>
    public bool UsesOwnModels => OwnedModelsInUse().Count > 0;

    /// <summary>Why the workspace's models of Nexaflow's own cannot run now — the host they run in is out of reach, or the machine's
    /// AI host service has stopped — where the workspace uses any; null otherwise. A request that needs one is answered with it.</summary>
    public string? OwnModelsUnreachable => _pool.Service<IAiHost>() is { Unreachable: { } why } && UsesOwnModels ? why : null;

    public Task<LocalAiSetup?> DescribeLocalAiAsync(CancellationToken ct = default)
    => _pool.Service<HostHolds>() is { } holds
    ? LocalAiSetupReader.DescribeAsync(holds, OwnedModelsInUse(),
                                               ModelPlacement.Expected(_pool.Service<MachineCards>() ?? MachineCards.Probe()), ct)
            : Task.FromResult<LocalAiSetup?>(null);

    public Task<LocalAiCheck> CheckLocalAiAsync(IProgress<LocalAiCheckProgress> progress, CancellationToken ct = default)
        => _pool.Service<HostHolds>() is { } holds
            ? new LocalAiChecker(holds, OwnedModelsInUse(), Path.Combine(LocalAiFolder.Root(), "reports")).RunAsync(progress, ct)
            : throw new InvalidOperationException("Nexaflow's own models are not set up in this session.");

    // ── Persistence ───────────────────────────────────────────────────────

    private readonly WorkspaceRuntime _workspace;
    private readonly string _baseDir;

    /// <summary>Where calls that run on in the background are set going; null where there is no list of them to show.</summary>
    private readonly BackgroundJobs? _jobs;

    /// <summary>Fits a starting picture to the frame a video model begins its clip from.</summary>
    private readonly IPictureFitting _framing;

    /// <summary>The microphone and speakers a spoken conversation is held through, as the platform opens them.</summary>
    internal ISpeechDevices SpeechDevices { get; }

    /// <summary>The tools the features offer on every page (<see cref="FeatureManager.GetStandingClientTools"/>), made the first time a request gathers its tools.</summary>
    private IReadOnlyList<IClientTool>? _standingTools;

    /// <summary>The session's feature system: the query handlers it scores, and the pages a conversation reopens.</summary>
    private readonly FeatureManager _features;

    /// <summary>The session's provider pool: the app-wide services on this machine — the AI host, the picture check — and the
    /// background tasks a document job reports to.</summary>
    private readonly ProviderManager _pool;

    /// <summary>The shell's settings: whether Enhanced AI Protection Mode frames every prompt and keeps adult content out.</summary>
    private readonly ShellConfig _shell;

    /// <summary>The security settings: whether the assistant may see the open windows.</summary>
    private readonly SecurityConfig _security;

    /// <summary>The UI language, which a spoken conversation is held in.</summary>
    private readonly LanguageManager _language;

    /// <summary>Where each ability stands, and the offer of a download it waits on.</summary>
    private readonly AbilityReadiness _readiness;

    private List<ConversationRecord> _conversations = [];

    public ConversationRecord? ActiveConversation { get; }

    /// <param name="workspace">The runtime this assistant serves.</param>
    /// <param name="features">The session's feature system, which builds the runtime's query handlers and reopens a conversation's pages.</param>
    /// <param name="pool">The session's provider pool, whose app-wide services the assistant uses.</param>
    /// <param name="shell">The shell's settings, whose Enhanced AI Protection Mode frames every prompt the assistant makes.</param>
    /// <param name="security">The security settings, which say whether the assistant may see the open windows.</param>
    /// <param name="language">The UI language, which a spoken conversation is held in.</param>
    /// <param name="conversationsDir">Full path to the directory where this workspace's conversations are stored.</param>
    
    /// <summary>The workspace's generation history, which every picture its models make is added to.</summary>
    private readonly Generation.GenerationHistory _history;

    public IGenerationHistory History => _history;

    /// <param name="speech">The microphone and speakers a spoken conversation is held through, as the platform opens them.</param>
    /// <param name="jobs">Where slow tool calls run on in the background; without it, every call is waited for.</param>
    public AIService(WorkspaceRuntime workspace, FeatureManager features, ProviderManager pool, ShellConfig shell, SecurityConfig security,
                     LanguageManager language, string conversationsDir, string generationsDir, GenerationHistoryConfig generations, IPictureFitting framing,
                     ISpeechDevices speech, BackgroundJobs? jobs = null)
    {
        _workspace = workspace;
        _features  = features;
        _pool      = pool;
        _shell     = shell;
        _security  = security;
        _language  = language;
        _baseDir   = conversationsDir;
        
        _jobs      = jobs;
        _framing   = framing;
        _history   = new Generation.GenerationHistory(generationsDir, generations, framing);
        SpeechDevices = speech;
        _readiness = new(() => _abilityConfig, id => _providers.GetValueOrDefault(id), () => workspace.Providers, pool, () => workspace.ShellServices);
    }

    public IReadOnlyList<Page> RestoreContextPages(ConversationRecord conversation)
    {
        var pages = new List<Page>();
        foreach (var ctx in conversation.Context)
        {
            if (string.IsNullOrEmpty(ctx.PageKind)) continue;
            if (_features.CreateTab(ctx.PageKind, _workspace, ctx.PageParams) is { } page)
                pages.Add(page);
        }
        return pages;
    }

    public void SetConversationContext(ConversationRecord conversation, IEnumerable<Page> contextPages)
    {
        conversation.Context = contextPages
            .Where(p => !string.IsNullOrEmpty(p.PageKind))
            .Select(p => new ContextRef
            {
                PageKind        = p.PageKind!,
                PageParams      = p.PageParams,
                AssemblyVersion = _features.GetPageKindVersion(p.PageKind!),
            })
            .ToList();
    }

    public Task<IEnumerable<ConversationRecord>> LoadConversationsAsync()
    {
        _conversations = ConversationStore.Load(_baseDir);
        return Task.FromResult<IEnumerable<ConversationRecord>>(_conversations);
    }

    public Task SaveConversationAsync(ConversationRecord activeConversation)
    {
        try { ConversationStore.Save(_baseDir, activeConversation); }
        catch { /* never crash on persistence failures */ }
        return Task.CompletedTask;
    }

    /// <summary>Saves what was said in a spoken conversation as a conversation of the workspace's, its first messages, so a conversation
    /// page carries it on: the new conversation's id. A save that fails still gives the id, of a conversation that holds nothing yet.</summary>
    public async Task<string> SaveSpokenConversationAsync(IReadOnlyList<LlmMessage> said)
    {
        var now = DateTime.Now;
        var record = new ConversationRecord
        {
            Id        = Guid.NewGuid().ToString(),
            StartedAt = now,
            Messages  = [.. said.Select(m => new ConversationMessage { Text = m.Text, IsUser = m.Role == LlmRole.User, Timestamp = now })],
        };
        record.DeriveTitle();
        await SaveConversationAsync(record);
        return record.Id;
    }

    public event Action<string>? ConversationArtifactSaved;

    public Task DeleteConversationAsync(string conversationId)
    {
        try
        {
            ConversationStore.Delete(_baseDir, conversationId);
            _conversations.RemoveAll(c => c.Id == conversationId);
        }
        catch { /* never crash on delete failures */ }
        return ForgetConversationAsync(conversationId);
    }

    /// <summary>Has every language model of the workspace let go of what it keeps of the conversation: its turns may have gone
    /// to any model its row routes to, the larger one a run was handed over to among them. A model that keeps nothing, or never kept
    /// this conversation, has nothing to let go.</summary>
    public Task ForgetConversationAsync(string conversationId)
        => Task.WhenAll(_providers.Values.OfType<ILlmProvider>().Distinct().ToList().Select(model => model.ForgetConversationAsync(conversationId)));

    public async Task SaveConversationArtifactAsync(string conversationId, string name, string json)
    {
        try
        {
            var dir = Path.Combine(_baseDir, conversationId);
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, ArtifactFileName(name));
            await File.WriteAllTextAsync(file, json);
            ConversationArtifactSaved?.Invoke(conversationId);
        }
        catch { /* never crash on persistence failures */ }
    }

    public async Task<string?> LoadConversationArtifactAsync(string conversationId, string name)
    {
        try
        {
            var file = Path.Combine(_baseDir, conversationId, ArtifactFileName(name));
            return File.Exists(file) ? await File.ReadAllTextAsync(file) : null;
        }
        catch { return null; }
    }

    /// <summary>Maps an artifact name to a safe <c>{name}.json</c> file name.</summary>
    private static string ArtifactFileName(string name)
    {
        var safe = string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_'));
        if (safe.Length == 0) safe = "artifact";
        return safe + ".json";
    }

    // ── AI routing ────────────────────────────────────────────────────────

    public (IReadOnlyList<(IQueryHandler Handler, float Score)> Scored,
            IQueryHandler? ClearWinner,
            string EffectiveText,
            bool Prefixed)
        ScoreHandlers(string text, IPageViewModel? pageVm)
        => RankHandlers(_features.GetQueryHandlers(_workspace).ToList(), text, pageVm);

    /// <summary>
    /// <see cref="ScoreHandlers"/> over the handlers given. A leading symbol character routes to the handlers that own it,
    /// scored as prefixed on the stripped text. When none of them claims the line the character was no prefix —
    /// <c>/usr/bin/env</c> and <c>$HOME/bin/deploy</c> on a console — so whoever claims the line as typed has it.
    /// </summary>
    internal static (IReadOnlyList<(IQueryHandler Handler, float Score)> Scored,
                     IQueryHandler? ClearWinner,
                     string EffectiveText,
                     bool Prefixed)
        RankHandlers(IReadOnlyList<IQueryHandler> allHandlers, string text, IPageViewModel? pageVm)
    {
        var symbolMatches = allHandlers
            .Where(h => h.Symbol is { Length: 1 } s && text.StartsWith(s))
            .ToList();
        var prefixed      = symbolMatches.Count > 0;
        var effectiveText = prefixed ? text[1..].TrimStart() : text;
        var scored        = Score(prefixed ? symbolMatches : allHandlers, effectiveText, prefixed);

        if (prefixed && scored.Count == 0 && Score(allHandlers, text, false) is { Count: > 0 } asTyped)
        {
            scored        = asTyped;
            prefixed      = false;
            effectiveText = text;
        }

        IQueryHandler? clearWinner = null;
        if (scored.Count > 0)
        {
            var top    = scored[0].Score;
            var second = scored.Count > 1 ? scored[1].Score : 0f;
            if (top >= 0.8f && (scored.Count == 1 || top - second > 0.2f))
                clearWinner = scored[0].Handler;
        }

        return (scored, clearWinner, effectiveText, prefixed);

        List<(IQueryHandler Handler, float Score)> Score(IReadOnlyList<IQueryHandler> handlers, string line, bool asPrefixed)
            => handlers.Select(h => (Handler: h, Score: h.CanProcess(line, asPrefixed, pageVm)))
                       .Where(x => x.Score > 0f)
                       .OrderByDescending(x => x.Score)
                       .ToList();
    }

    public async Task<IQueryHandler?> DisambiguateToolSelection(
        IPageViewModel? page, string input,
        IReadOnlyList<(IQueryHandler Handler, float Score)> candidates)
    {
        var provider = GetProvider(AiAbility.Disambiguation);
        if (provider is null) return null;

        var context  = page?.GetContext() ?? "No specific context.";
        var toolList = string.Join("\n", candidates.Select((c, i) =>
            $"{i + 1}. [confidence {c.Score:P0}] {c.Handler.Description}"));

        var systemPrompt = "You are a routing assistant. Reply with only a single digit — the number of the best tool, or 0 if none apply.";
        var userPrompt   =
            $"Context: {context}\n" +
            $"User typed: \"{input}\"\n\n" +
            $"Tools:\n0. None of these apply\n{toolList}\n\n" +
            "Which tool number should handle this request?";

        var response = await provider.CompleteAsync(
            [new(LlmRole.System, systemPrompt), new(LlmRole.User, userPrompt)]);
        var raw      = response?.RawText?.Trim() ?? string.Empty;

        var digit = raw.FirstOrDefault(char.IsDigit);
        if (digit == default) return null;

        var idx = digit - '0';
        return (idx >= 1 && idx <= candidates.Count) ? candidates[idx - 1].Handler : null;
    }

    public async Task<int?> DisambiguateOptionAsync(
        string contextDescription,
        string question,
        IReadOnlyList<(string Label, string Detail)> options,
        CancellationToken ct = default)
    {
        if (options is null || options.Count == 0) return null;

        var provider = GetProvider(AiAbility.Disambiguation);
        if (provider is null) return null;

        var optionList = string.Join("\n", options.Select((o, i) =>
            $"{i + 1}. {o.Label} — {o.Detail}"));

        var systemPrompt =
            "You are a disambiguation assistant. Reply with only a single number — the index of the best option, or 0 if none apply.";
        var userPrompt =
            $"Context:\n{contextDescription}\n\n" +
            $"Question: {question}\n\n" +
            $"Options:\n0. None of these apply\n{optionList}\n\n" +
            "Reply with only the number of your chosen option.";

        var response = await provider.CompleteAsync(
            [new(LlmRole.System, systemPrompt), new(LlmRole.User, userPrompt)]);
        var raw = response?.RawText?.Trim() ?? string.Empty;

        // Allow multi-digit answers (e.g. "12") so we don't cap at 9 options.
        int i = 0;
        while (i < raw.Length && !char.IsDigit(raw[i])) i++;
        int start = i;
        while (i < raw.Length && char.IsDigit(raw[i])) i++;
        if (start == i) return null;
        if (!int.TryParse(raw.AsSpan(start, i - start), out var picked)) return null;

        if (picked <= 0 || picked > options.Count) return null;
        return picked - 1;
    }

    public async Task<string?> RunAnalysisAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
    {
        if (await RouteAsync(AiAbility.GeneralIntelligence, systemPrompt + "\n\n" + userPrompt, [], ct) is not { Model: var provider }) return null;

        // Nobody is watching an analysis: on a GPU shared with a reply, it waits its turn behind each token.
        var response = await provider.CompleteAsync(
            [new(LlmRole.System, Framed(systemPrompt)), new(LlmRole.User, userPrompt)], LlmUrgency.Background, ct);
        return response?.RawText;
    }

    public async Task<string?> AskAboutPictureAsync(string instruction, ContextImage picture, CancellationToken ct = default)
    {
        if (Candidates<ILlmProvider>(AiAbility.ImageRecognition).FirstOrDefault(m => m.SupportsImages) is not { } model) return null;

        // Nobody is watching: on a GPU shared with a reply, it waits its turn behind each token.
        var response = await model.CompleteAsync(
            [new(LlmRole.User, instruction) { Attachments = [new LlmAttachment(picture.Label ?? "picture", picture.MimeType, picture.Bytes)] }],
            LlmUrgency.Background, ct);
        return response?.RawText;
    }

    /// <summary>When the conversation a run continues has grown past this share of the model's context, its older part is
    /// condensed before the run: the page, the tools and the reply need the rest.</summary>
    internal const double CondenseAt = 0.5;

    /// <summary>How much of the model's context the newest of the conversation, kept word for word, may fill once the rest is
    /// condensed.</summary>
    internal const double KeptWhole = 0.25;

    /// <summary>The most of one message condensing reads: enough to know what it held — a long tool result is mostly detail.</summary>
    private const int CondensedMessageChars = 4000;

    /// <summary>Where condensed notes stand in the conversation, before the request they precede.</summary>
    internal const string CondensedLead = "Notes on our conversation before this, condensed to make room:";

    private const string Condensing =
        "You condense a conversation between a user and an assistant into notes the assistant carries on from, in place of the " +
        "conversation itself. Keep what the user asked for and decided, the facts, names and numbers that came up, what was " +
        "acted on — files, pages, settings — and what was done to it, and anything left open or promised. Leave out pleasantries " +
        "and anything later superseded. Write plain notes, as short as they can be without losing any of that.";

    public async Task<string?> CondenseConversationAsync(IReadOnlyList<(string Speaker, string Text)> messages, string? earlier, CancellationToken ct = default)
    {
        if (messages.Count == 0) return earlier;
        if (GetProvider(AiAbility.GeneralIntelligence) is not { } model) return null;

        // A part at a time, each half of what the model reads, the notes so far carried into the next.
        int window = await ContextOfAsync(model, ct) ?? OwnedFallbackContext;
        int partChars = Math.Max(CondensedMessageChars * 2, window / 2 * RequestTriage.CharsPerToken);
        var notes = earlier;
        var part = new StringBuilder();
        foreach (var (speaker, text) in messages)
        {
            var said = text.Length <= CondensedMessageChars ? text : text[..CondensedMessageChars] + " …";
            var line = $"{speaker}: {said}\n\n";
            if (part.Length > 0 && part.Length + line.Length > partChars)
            {
                if ((notes = await FoldAsync(notes, part.ToString())) is null) return null;
                part.Clear();
            }
            part.Append(line);
        }
        return part.Length > 0 ? await FoldAsync(notes, part.ToString()) : notes;

        async Task<string?> FoldAsync(string? sofar, string stretch)
        {
            var asked = sofar is null
                ? $"The conversation:\n\n{stretch}Write the notes."
                : $"Notes on the conversation so far:\n{sofar}\n\nIt continues:\n\n{stretch}Write the notes again, covering all of it.";
            try
            {
                var response = await model.CompleteAsync([new(LlmRole.System, Condensing), new(LlmRole.User, asked)],
                                                         LlmUrgency.Interactive, LlmThinking.Off, ct);
                return response?.RawText.Trim() is { Length: > 0 } written ? written : null;
            }
            catch (OperationCanceledException) { throw; }
            catch (LlmProviderException) { return null; }
        }
    }

    /// <summary>What a model reads, in tokens, as it says; null when it does not.</summary>
    private static async Task<int?> ContextOfAsync(ILlmProvider model, CancellationToken ct)
        => (await InfoOfAsync(model, ct))?.ContextWindowTokens is > 0 and var tokens ? tokens : null;

    /// <summary>What <paramref name="model"/> says of itself, or null where it says nothing or cannot be asked.</summary>
    private static async Task<ModelInfo?> InfoOfAsync(ILlmProvider model, CancellationToken ct)
    {
        try { return await model.GetModelInfoAsync(ct); }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    /// <summary>What a model that does not say how much it reads is taken to read, when condensing for it.</summary>
    private const int OwnedFallbackContext = 8192;

    /// <summary>
    /// The run's conversation, its older part condensed into notes when it has grown past <see cref="CondenseAt"/> of what
    /// <paramref name="model"/> reads: the newest of it is kept word for word, from a request on — a call never parted from
    /// what came of it — and the notes stand before that request. The caller is told the conversation as condensed, to keep
    /// in place of its own. One that fits, or a model that does not say what it reads, is left as it is.
    /// </summary>
    private async Task<AgentRunOptions> CondensedAsync(ILlmProvider model, AgentRunOptions options, string input, CancellationToken ct)
    {
        var history = options.History;
        if (history.Count < 2 || await ContextOfAsync(model, ct) is not { } window) return options;
        if (TokensOf(history) + input.Length / RequestTriage.CharsPerToken <= window * CondenseAt) return options;

        int keep = history.Count;
        long kept = 0;
        for (int i = history.Count - 1; i > 0; i--)
        {
            kept += TokensOf([history[i]]);
            if (kept > window * KeptWhole && keep < history.Count) break;
            if (history[i].Role == LlmRole.User) keep = i;
        }
        if (keep >= history.Count) return options;   // no request after the first to keep from: nothing older to condense

        var older = history.Take(keep).Select(m => (Speaker(m), Said(m))).ToList();
        if (await CondenseConversationAsync(older, null, ct) is not { } notes) return options;

        IReadOnlyList<LlmMessage> condensed = [history[keep] with { Text = $"{CondensedLead}\n{notes}\n\n{history[keep].Text}" }, .. history.Skip(keep + 1)];
        options.HistoryCondensed?.Invoke(condensed);
        return options with { History = condensed };

        static long TokensOf(IEnumerable<LlmMessage> messages) => messages.Sum(m => (long)Said(m).Length) / RequestTriage.CharsPerToken;

        static string Speaker(LlmMessage m) => m.Role switch
        {
            LlmRole.User      => "User",
            LlmRole.Assistant => "Assistant",
            LlmRole.Tool      => "What came of the call",
            _                 => "Note",
        };

        static string Said(LlmMessage m) => m.ToolCalls is { Count: > 0 } calls
            ? $"{m.Text} [called {string.Join(", ", calls.Select(c => $"{c.Name} {c.Arguments.ToJsonString()}"))}]".Trim()
            : m.Text;
    }

    public async Task<string?> RunProblemSolvingAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
    {
        if (await RouteAsync(AiAbility.GeneralIntelligence, systemPrompt + "\n\n" + userPrompt, [], ct) is not { Model: var provider })
        {
            await MakeReadyAsync(AiAbility.GeneralIntelligence, ct);   // the user asked: a model waiting on its download offers it
            return null;
        }

        var response = await provider.CompleteAsync(
            [new(LlmRole.System, Framed(systemPrompt)), new(LlmRole.User, userPrompt)], ct);
        return response?.RawText;
    }

    // ── Client-side agent loop ───────────────────────────────────────────────

    /// <summary>Generous hard ceiling on automated tool turns — a final backstop. Real loops are caught
    /// earlier by repeated-batch detection, and the user can always cancel.</summary>
    private const int MaxAgentSteps = 20;

    /// <summary>Stop once the model emits the same tool batch (tool + args) this many times — it's spinning.</summary>
    private const int MaxIdenticalBatches = 3;

    public Task<AiResponse?> RunAgentAsync(IPageViewModel? page, string input, bool includeContext, IAIResponseHandler approval,
                                          CancellationToken ct = default)
        => RunAgentAsync(page, input, includeContext, approval, AgentRunOptions.Typed with { Conversation = approval.ConversationName, MaxSteps = approval.StepLimit }, ct);

    /// <summary>
    /// Runs a request through the agent loop on the model its row routes it to (<see cref="RouteAsync"/>). The machine's model,
    /// stuck on a request — repeating itself, or out of steps — or failing outright, hands it over to the larger model, which
    /// carries it on from where it stands with what was done before it; the larger model may hand reading to the machine's
    /// (<see cref="ReadingTool"/>). The larger model failing reaches the caller as its exception.
    /// </summary>
    public async Task<AiResponse?> RunAgentAsync(
        IPageViewModel? page, string input, bool includeContext,
        IAIResponseHandler approval, AgentRunOptions options, CancellationToken ct = default)
    {
        // What the user is looking at as they asked, read on the caller's thread before anything is awaited.
        var (context, pageTools, scope) = GatherContext(page, includeContext);

        // A folder open in a tab gives the files in it, each through its own page, as a tab of it would: the pages are this run's.
        var filePages = FilePagesFor(page, includeContext);
        if (filePages is not null) pageTools.AddRange(filePages.Tools);

        ModelRoute? route;
        try { route = await RouteAsync(AiAbility.GeneralIntelligence, input, options.History, ct); }
        catch (OperationCanceledException) { return null; }
        if (route is null)
        {
            // Nothing answers now: where General Intelligence waits on a download, this is its first use, and offers it.
            await MakeReadyAsync(AiAbility.GeneralIntelligence, ct);
            return null;
        }
        try { options = await CondensedAsync(route.Model, options, input, ct); }
        catch (OperationCanceledException) { return null; }
        var ran = new List<LlmMessage>();
        try
        {
            StepsEnded run;
            try
            {
                run = await RunStepsAsync(route.Model, page, context, includeContext, pageTools, filePages, input, null, approval, options,
                                          Delegates(route.Reader, approval, scope), ran, ct);
            }
            catch (LlmProviderException failed) when (route.HandOverTo is not null)
            {
                // The machine's model failed outright: the larger one takes the request over, as it does one that got stuck. The
                // larger model failing is the user's to hear about — a request is never handed down to the smaller one.
                run = new StepsEnded(null, [], new StepsStuck(failed.Message, $"it failed: {failed.Message}"));
            }

            if (run.Stuck is { } stuck && route.HandOverTo is { } larger)
            {
                approval.ReportProgress(Str.Format("Shell.AiResponse.HandingOverFormat", larger.Name));
                var taken = new List<LlmMessage>();
                run = await RunStepsAsync(larger, page, context, includeContext, pageTools, filePages, input, HandOver(stuck.Why), approval,
                                          options with { History = [.. options.History, .. ran] }, Delegates(route.Model, approval, scope), taken, ct);
                ran.AddRange(taken.Skip(1));   // the first is the hand-over, said to the model and not by the user
            }

            if (run.Stuck is { } unfinished)
            {
                // Stopped before it finished: edits it left unsaved go with its pages, and the answer says so.
                var message = filePages?.Close() is { Count: > 0 } discarded
                    ? unfinished.Message + "\n\n" + FilePages.RunPages.DiscardedNote(discarded)
                    : unfinished.Message;
                ran.Add(new(LlmRole.Assistant, message));
                approval.ShowFinal(message);
                return AiResponse.AsMessage(message, run.Artifacts);
            }
            return run.Response;
        }
        finally
            {
                options.Ran?.Invoke(ran);

                // The run's pages close with it. One stopped by the user, or refused, has no answer to say so in: the user is told.
                if (filePages?.Close() is { Count: > 0 } lost)
                    _workspace.ShellServices?.ShowNotification(FilePages.RunPages.DiscardedNote(lost));
            }

        static string HandOver(string why) =>
            $"A smaller model began the request above, and what it did and what came of it are above too. It stopped because {why}. " +
            "Take the request over from where it stands: what it did has been done.";
    }

    /// <summary>
    /// The pages a run works on files through, for a page whose files can be worked on so (a folder tab, a conversation with one
    /// pinned); null for any other. Each file's page is the tab already showing it, or one made without a tab as a conversation's
    /// context pages are, and offers its tools as it does in a tab.
    /// </summary>
    private FilePages.RunPages? FilePagesFor(IPageViewModel? page, bool includeContext)
        => includeContext && page is IFilePageSource { OffersFilePages: true } source && _workspace.ShellServices is { } shell
            ? new FilePages.RunPages(source,
                                     opening => shell.FindTab(opening.PageKind, opening.Parameters),
                                     opening => _features.CreateTab(opening.PageKind, _workspace, opening.Parameters),
                                     shell.AdoptTab,
    viewModel => [.. PageToolsOf(viewModel).Select(Offered).OfType<IClientTool>()],
                                     _workspace.Vfs.GetNameComparison)
            : null;

    /// <summary>The models a run on a larger model may hand work to: the machine's own, to read for it.</summary>
    private IReadOnlyList<IClientTool> Delegates(ILlmProvider? reader, IAIResponseHandler approval, PathScope scope)
        => reader is null ? []
         : [new ReadingTool(reader, path => _workspace.ShellServices?.GetFileTextExtractor(path), approval.ReportProgress, scope)];

    /// <summary>How a run of the loop on one model ended: its response, or nothing when it was stopped or refused; the files
    /// its tools touched; and, when it got stuck, what to tell the user and why, for a model to take it over.</summary>
    private sealed record StepsEnded(AiResponse? Response, IReadOnlyList<string> Artifacts, StepsStuck? Stuck = null);

    /// <summary>A run that stopped short of an answer: <paramref name="Message"/> for the user, <paramref name="Why"/> for a model
    /// that takes it over.</summary>
    private sealed record StepsStuck(string Message, string Why);

    /// <summary>Why a step that ended with nothing to say did not answer, as the user and a model taking over are told.</summary>
    private static StepsStuck Unanswered(LlmReplyEnd? reason) => reason switch
    {
        LlmReplyEnd.ContextFull => new(Str.Get("Shell.AiResponse.Stuck.ContextFull"),
                                       "the conversation filled its context before it answered"),
        LlmReplyEnd.LengthLimit => new(Str.Get("Shell.AiResponse.Stuck.LengthLimit"),
                                       "its reply reached the most it may be before it answered"),
        LlmReplyEnd.Circling    => new(Str.Get("Shell.AiResponse.Stuck.Circling"),
                                       "it went round in circles, thinking the same thing over and over, before it answered"),
        _                       => new(Str.Get("Shell.AiResponse.Stuck.NoAnswer"),
                                       "it ended its reply without answering"),
    };

    /// <summary>
    /// The loop on one model: its steps until it answers, is stopped, or gets stuck. <paramref name="handOver"/> is what the
    /// model is told in place of <paramref name="input"/> when it takes a request over, the request itself being in the history.
    /// Every message the run adds to the conversation goes to <paramref name="added"/>, however it ends.
    /// </summary>
    private async Task<StepsEnded> RunStepsAsync(
        ILlmProvider provider, IPageViewModel? page, string context, bool includeContext, List<IClientTool> pageTools,
        FilePages.RunPages? filePages, string input, string? handOver, IAIResponseHandler approval, AgentRunOptions options,
        IReadOnlyList<IClientTool> delegates, List<LlmMessage> added, CancellationToken ct)
    {
        var ranker = ToolChooser.Picks(pageTools.Count) ? GetProvider(AiAbility.Disambiguation) : null;
        var artifacts = new List<string>();   // files the tools read/created, for conversation context

        // A page whose contents are high-risk sends them off this machine only when the user agrees: every model
        // that would read them and sends what it reads elsewhere is named, and a refusal cancels the request.
        var risk = includeContext ? page?.GetContextSecurityRisk() ?? ContextSecurityRisk.Low : ContextSecurityRisk.Low;
        if (risk == ContextSecurityRisk.High)
        {
            // A recording a tool captures reaches a model that cannot hear as a transcript, so the speech model
            // that would make it reads it too.
            var leaving = new IAiProvider?[] { provider, ranker, SeparateImageModel(provider), provider.SupportsAudio ? null : SpeechToText }
                .OfType<IAiProvider>()
                .Where(p => p.Residency == DataResidency.LeavesMachine)
                .Select(p => p.Name).Distinct().ToList();
            try
            {
                if (leaving.Count > 0 && !await approval.RequestContextReleaseAsync(leaving, ct))
                    return new(null, artifacts);
            }
            catch (OperationCanceledException) { return new(null, artifacts); }
        }

        // The tools offered are chosen again as the work moves on; any of them, offered or not, is run when called.
        var getCommands = BuildGetClientCommandsTool(pageTools);
        var chooser     = new ToolChooser(pageTools, getCommands, [.. options.Tools, .. delegates, .. _jobs?.Tools ?? []], ranker, context, input);
        var toolNames   = chooser.All.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The model is offered its tools in its own protocol where it has one; otherwise its instructions describe them, so
        // its instructions are written for each step's tools.
        var protocol = ToolProtocol.For(provider);
        var messages = new List<LlmMessage> { new(LlmRole.System, "") };
        messages.AddRange(options.History);
        messages.Add(new(LlmRole.User, handOver ?? input));

        var transcript = RunTranscript.Begin(input);   // off unless NEXAFLOW_AI_TRANSCRIPTS names a folder
        var window     = await ContextOfAsync(provider, ct);   // what the model reads, for how full each step leaves it
        var batchCounts = new Dictionary<string, int>();   // tool-batch signature → times seen (loop guard)
        AgentStep? awaiting = null;   // a step said whose calls are not yet answered

        try
        {
            var planMode = false;
            for (var step = 0; step < (options.MaxSteps ?? MaxAgentSteps); step++)
            {
                ct.ThrowIfCancellationRequested();

                var exposed = await chooser.ChooseAsync(ct);
                messages[0] = new(LlmRole.System, BuildSystemPrompt(page, context, protocol.Instructions(exposed), options.ReplyStyle));

                var taken = await protocol.StepAsync(provider, messages, exposed, toolNames, approval, options.Thinking, options.Conversation, ct);
                transcript?.Step(messages, exposed, taken.Written);
                if (taken.Ended?.ContextTokens is { } used && window is { } read) approval.ReportContextUse(used, read);

                // A call the model meant but wrote so it cannot run is written again in a context of its own, and takes the
                // attempt's place: the conversation goes on as if it had been written so, rather than holding the attempt and its
                // correction. One that still cannot be read is told why, below.
                if (protocol.Misread(taken).Count > 0 && await protocol.RepairAsync(provider, taken, chooser.All, toolNames, ct) is { } repaired)
                {
                    transcript?.Repaired(repaired.Written);
                    taken = repaired;
                }
                var turn = taken.Turn;

                // 1. A plan was proposed and not yet approved — approve once, then run unattended.
                if (turn.Plan is not null && !planMode)
                {
                    messages.Add(protocol.Said(taken));
                    KeepNarration(approval, turn);
                    planMode = await approval.RequestPlanApprovalAsync(turn.Plan, ct);
                    var decided = new ToolOutcome(planMode
                        ? "The plan is approved: carry out its steps."
                        : "The plan was declined: stop, or suggest a different approach.");
                    messages.AddRange(protocol.Answer(taken, [decided, .. taken.Calls.Select(_ => NotRun("the plan comes first"))], null, null));
                    continue;
                }

                // 2. Pure prefill.
                if (turn.Prefill is not null && turn.ToolCalls.Count == 0)
                {
                    approval.EndReplyDraft(keep: false);
                    return new(AiResponse.AsPrefill(turn.Prefill), artifacts);
                }

                // 3. No tool calls.
                if (turn.ToolCalls.Count == 0)
                {
                    if (turn.ParseErrors.Count > 0)
                    {
                        // The model tried to act but emitted something malformed — let it self-correct.
                        approval.EndReplyDraft(keep: false);
                        messages.Add(protocol.Said(taken));
                        messages.Add(new(LlmRole.User,
                            "TOOL RESULTS\n" + string.Join('\n', turn.ParseErrors) +
                            "\nFix the block and try again, or just answer."));
                        continue;
                    }
                    // Before finalizing, deliver anything the user submitted while we generated this
                    // answer: feed the model its draft + the interjection and let it reconsider.
                    var lateInterjections = approval.TakeInterjections();
                    if (lateInterjections.Count > 0)
                    {
                        chooser.Asked(lateInterjections);
                        KeepNarration(approval, turn);
                        messages.Add(protocol.Said(taken));
                        messages.Add(new(LlmRole.User, FormatInterjections(lateInterjections)));
                        continue;
                    }

                    var final = turn.ExplanationMarkdown.Length > 0 ? turn.ExplanationMarkdown : taken.Written;

                    // A reply with nothing in it has not answered — it ran out of room, its length gone on reasoning, or the
                    // model gave up — and is never shown as an answer: the run is stuck, and is handed over or says why.
                    if (string.IsNullOrWhiteSpace(final))
                    {
                        approval.EndReplyDraft(keep: false);
                        return new(null, artifacts, Unanswered(taken.Ended?.Reason));
                    }

                    // Edits the run made through a file's page and left unsaved: the model is told once, before it finishes, to
                    // save them or show them to the user. Still unsaved when it finishes again, they are discarded, and the
                    // answer says so.
                    if (filePages?.Unsaved is { Count: > 0 } unsaved)
                    {
                        if (!filePages.ToldOfUnsaved)
                        {
                            filePages.ToldOfUnsaved = true;
                            KeepNarration(approval, turn);
                            messages.Add(protocol.Said(taken));
                            messages.Add(new(LlmRole.User, FilePages.RunPages.UnsavedNotice(unsaved)));
                            continue;
                        }
                        final += "\n\n" + FilePages.RunPages.DiscardedNote(filePages.Close());
                    }
                    messages.Add(new(LlmRole.Assistant, final));
                    approval.ShowFinal(final);
                    return new(AiResponse.AsMessage(final, artifacts), artifacts);
                }

                // 4. A batch of tool calls.
                messages.Add(protocol.Said(taken));
                awaiting = taken;

                var calls = turn.ToolCalls
                    .Select(c => (Call: c, Tool: FindTool(chooser.All, c.Tool)))
                    .ToList();

                // Loop guard: if the model keeps emitting the SAME batch (tool + args), it's spinning
                // without progress — stop rather than burn the whole step budget. Tools whose identical
                // repeats are purposeful (e.g. "scroll the page") opt out; the step cap still bounds them.
                var guardedBatch = !calls.All(c => c.Tool is { ExemptFromRepeatGuard: true });
                if (guardedBatch)
                {
                    var signature = string.Join("|", turn.ToolCalls.Select(c => $"{c.Tool}:{c.Arguments.ToJsonString()}"));
                    batchCounts.TryGetValue(signature, out var seen);
                    batchCounts[signature] = seen + 1;
                    if (seen + 1 >= MaxIdenticalBatches)
                    {
                        KeepNarration(approval, turn);
                        messages.AddRange(protocol.Answer(taken, [.. taken.Calls.Select(_ => NotRun("it repeats a call already made"))], null, null));
                        awaiting = null;
                        return new(null, artifacts, new(
                            "I've stopped because I kept repeating the same action without making progress. Let me know how you'd " +
                            "like to proceed. _(stopped: repeated tool call)_",
                            "it kept making the same call without getting anywhere"));
                    }
                }

                var needApproval = !planMode &&
                    calls.Any(rc => rc.Tool?.SafetyOf(rc.Call.Arguments) == ToolSafety.RequiresApproval);

                // An approval request carries the step's prose as its explanation, so the draft gives way to it;
                // a batch that runs unasked leaves the prose standing as the account of what it is doing.
                if (needApproval) approval.EndReplyDraft(keep: false);
                else              KeepNarration(approval, turn);

                // Each call as it is put to the user: what it does, in the tool's own words where it gives them.
                IReadOnlyList<ToolCall> batch = [.. calls.Select(c => c.Call with { Announcement = c.Tool?.Announce(c.Call.Arguments) })];
                if (needApproval && !await approval.RequestToolBatchApprovalAsync(turn.ExplanationMarkdown, batch, ct))
                {
                    // What the user said while deciding is part of the answer.
                    var meanwhile = approval.TakeInterjections();
                    chooser.Asked(meanwhile);
                    var stopped   = NotRun("the user chose not to. Do not try it again — ask what they would prefer, or finish");
                    messages.AddRange(protocol.Answer(taken, [.. taken.Calls.Select(_ => stopped)],
                                                      meanwhile.Count > 0 ? FormatInterjections(meanwhile) : null, null));
                    awaiting = null;
                    continue;
                }

                approval.OnToolBatchStarting(batch);
                var results = await ExecuteBatchAsync(calls, approval, page, ct);

                approval.OnToolBatchFinished([.. results.Select(r => new ToolRunResult(r.Tool, r.Result))]);
                foreach (var (_, r) in results)
                    if (r.Attachments is { } att)
                        foreach (var p in att)
                            if (!artifacts.Contains(p)) artifacts.Add(p);

                // What each call did moves the work on, so the next step's tools are chosen again; the tools get_client_commands has
                // just listed are all offered from the next step on.
                foreach (var ((call, _), (_, result)) in calls.Zip(results))
                    chooser.Did(call.Tool, call.Arguments, result.ModelText);
                if (results.Any(r => r.Tool == getCommands.Name))
                    chooser.Listed();

                var besides = new List<string>();

                // A tool may have captured an image for the model to see (e.g. the web view screenshot).
                // How it reaches the conversation model depends on the Image Recognition ability: same model
                // → attach the image directly; a different model → that model describes it and we pass text.
                var toolAttachments = new List<LlmAttachment>();
                var toolImages = results.SelectMany(x => x.Result.Images ?? []).ToList();
                if (toolImages.Count > 0)
                {
                    var (atts, note) = await ResolveToolImagesAsync(provider, toolImages, approval, ct);
                    toolAttachments.AddRange(atts ?? []);
                    if (note is not null) besides.Add(note);
                }

                // A tool may have produced a recording to hear (the audio player's listen_to_track): attached for a
                // model that hears, transcribed by the Speech In model for one that does not.
                var toolAudio = results.SelectMany(x => x.Result.Audio ?? []).ToList();
                if (toolAudio.Count > 0)
                {
                    var (atts, note) = await ResolveToolAudioAsync(provider, toolAudio, approval, ct);
                    toolAttachments.AddRange(atts ?? []);
                    if (note is not null) besides.Add(note);
                }

                // Fold in any messages the user interjected while the batch ran, so the model can steer.
                var interjections = approval.TakeInterjections();
                chooser.Asked(interjections);
                if (interjections.Count > 0) besides.Add(FormatInterjections(interjections));

                var outcomes = results.Select(r => new ToolOutcome(r.Result.ModelText, r.Result.IsError)).ToList();
                messages.AddRange(protocol.Answer(taken, outcomes, besides.Count > 0 ? string.Join("\n\n", besides) : null, toolAttachments));
                awaiting = null;
            }

            return new(null, artifacts, new(
                "I've reached the maximum number of automated steps, so I've stopped here. _(stopped: max steps reached)_",
                "it took as many steps as a request is given without finishing"));
        }
        catch (OperationCanceledException) { return new(null, artifacts); }
        finally
        {
            // A step stopped while its calls ran: what came of them is not known, and the conversation says so rather
            // than leaving them unanswered.
            if (awaiting is { } cut)
                messages.AddRange(protocol.Answer(cut, [.. cut.Calls.Select(_ => new ToolOutcome("Interrupted: the run was stopped before what came of it was known."))], null, null));
            added.AddRange(messages.Skip(1 + options.History.Count));
        }

        static ToolOutcome NotRun(string why) => new($"Not run: {why}.");
    }

    /// <summary>Ends a step's draft as narration: the step's prose stands in full, as the parser read it, or —
    /// when it wrote none — nothing does.</summary>
    private static void KeepNarration(IAIResponseHandler handler, ParsedAssistantTurn turn)
    {
        var keep = turn.ExplanationMarkdown.Length > 0;
        if (keep) handler.ShowReplyDraft(turn.ExplanationMarkdown);
        handler.EndReplyDraft(keep);
    }

    private static IClientTool? FindTool(IReadOnlyList<IClientTool> catalog, string name)
        => catalog.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

    private async Task<IReadOnlyList<(string Tool, ToolResult Result)>> ExecuteBatchAsync(
        IReadOnlyList<(ToolCall Call, IClientTool? Tool)> calls,
        IAIResponseHandler approval, IPageViewModel? page, CancellationToken ct)
    {
        var results     = new (string Tool, ToolResult Result)[calls.Count];
        var parallelIdx = new List<int>();

        for (var i = 0; i < calls.Count; i++)
        {
            var (call, tool) = calls[i];
            if (tool is null)
            {
                results[i] = (call.Tool, ToolResult.Error(
                    $"Unknown tool '{call.Tool}'",
                    $"There is no client tool named '{call.Tool}'. Call get_client_commands to see what's available."));
                continue;
            }

            // Slow work runs on in the background, where it is listed for the user; the model hears that it has started.
            if (_jobs is { } jobs && tool.RunsInBackground(call.Arguments))
            {
                results[i] = (call.Tool, jobs.Start(tool, call.Arguments, approval, page).Result);
                continue;
            }
            if (tool.Parallelizable) { parallelIdx.Add(i); continue; }

            approval.ReportProgress(Str.Format("Shell.AiResponse.RunningFormat", tool.Name));
            results[i] = (call.Tool, await InvokeSafelyAsync(tool, call, ct));
        }

        if (parallelIdx.Count > 0)
        {
            approval.ReportProgress(parallelIdx.Count == 1
                ? Str.Format("Shell.AiResponse.RunningFormat", calls[parallelIdx[0]].Tool!.Name)
                : Str.Format("Shell.AiResponse.RunningToolsFormat", parallelIdx.Count));

            var tasks = parallelIdx.Select(i => InvokeSafelyAsync(calls[i].Tool!, calls[i].Call, ct)).ToArray();
            var done  = await Task.WhenAll(tasks);
            for (var p = 0; p < parallelIdx.Count; p++)
                results[parallelIdx[p]] = (calls[parallelIdx[p]].Call.Tool, done[p]);
        }

        // Work a call could not wait out and handed off carries on as one of the assistant's background tasks; the model hears
        // that it does. With nowhere to carry it on, the call waits it out after all.
        for (var i = 0; i < results.Length; i++)
            if (results[i].Result.HandedOff is { } work)
                results[i] = (results[i].Tool, _jobs is { } jobs
                    ? jobs.TakeOver(results[i].Result, approval, page).Result
                    : await work.Finish(ct));

        return results;
    }

    private static async Task<ToolResult> InvokeSafelyAsync(IClientTool tool, ToolCall call, CancellationToken ct)
    {
        try { return await tool.InvokeAsync(call.Arguments, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return ToolResult.Error($"{tool.Name} failed: {ex.Message}"); }
    }

    /// <summary>
    /// Frames user messages that arrived mid-response so the model can decide whether to change course.
    /// The interjections are also in the conversation, so nothing is lost if the model finishes first.
    /// </summary>
    private static string FormatInterjections(IReadOnlyList<string> interjections)
    {
        var sb = new StringBuilder(
            "USER INTERJECTION\nWhile you were working, the user sent the following. If it changes the " +
            "task, adjust now; otherwise finish the current step and address it next — it stays in the " +
            "conversation either way:\n");
        foreach (var msg in interjections)
            sb.Append("- ").Append(msg).Append('\n');
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Decides how a tool-captured image reaches the conversation model, honouring the grid's Image
    /// Recognition ability:
    /// <list type="bullet">
    /// <item>No image model set, or it's the SAME model as Conversation → attach the image directly when
    /// that model is multimodal; otherwise return a note that it can't be shown.</item>
    /// <item>A DIFFERENT image model → ask it to describe the image(s) and return that text for the
    /// conversation model, so a text-only conversation model still gets the gist. No image is attached.</item>
    /// </list>
    /// Returns the attachments to carry on the message (or null), plus an optional note to append to the text.
    /// </summary>
    private async Task<(IReadOnlyList<LlmAttachment>? Attachments, string? Note)> ResolveToolImagesAsync(
        ILlmProvider convProvider, IReadOnlyList<ContextImage> images,
        IAIResponseHandler approval, CancellationToken ct)
    {
        var atts = images
            .Select(i => new LlmAttachment(i.Label ?? "image", i.MimeType, i.Bytes))
            .ToList();

        var imageProvider = SeparateImageModel(convProvider);
        if (imageProvider is null)
        {
            return convProvider.SupportsImages
                ? (atts, null)
                : (null, "(An image was captured, but the current model can't view images, so it wasn't attached.)");
        }

        // A separate image-recognition model is configured — have it describe each image, then pass the
        // description as text so the (possibly text-only) conversation model can still use it.
        approval.ReportProgress(Str.Get("Shell.AiResponse.AnalysingImage"));
        var descriptions = new List<string>();
        foreach (var image in atts)
        {
            var desc = await DescribeImageAsync(imageProvider, image, ct);
            if (!string.IsNullOrWhiteSpace(desc)) descriptions.Add(desc!.Trim());
        }

        return descriptions.Count > 0
            ? (null, "Description of the captured image (from the image-recognition model):\n\n"
                     + string.Join("\n\n", descriptions))
            : (null, "(An image was captured, but it couldn't be described.)");
    }

    /// <summary>
    /// How a recording a tool produced reaches the conversation model: as audio when it can hear, otherwise as what the
    /// Speech In model hears in it — or, with no speech model, a note that it could not be passed on.
    /// </summary>
    private async Task<(IReadOnlyList<LlmAttachment>? Attachments, string? Note)> ResolveToolAudioAsync(
        ILlmProvider convProvider, IReadOnlyList<ContextAudio> audio, IAIResponseHandler approval, CancellationToken ct)
    {
        if (convProvider.SupportsAudio)
            return ([.. audio.Select(a => new LlmAttachment(a.Label ?? "recording.wav", "audio/wav", a.Wav))], null);

        if (SpeechToText is not { } transcriber)
            return (null, "(A recording was captured, but the current model can't hear audio and no Speech In model is set up to transcribe it, so it wasn't passed on.)");

        approval.ReportProgress(Str.Get("Shell.AiResponse.Transcribing"));
        var transcripts = new List<string>();
        foreach (var clip in audio)
        {
            string heard;
            try
            {
                heard = await SpeechTranscription.TranscribeAsync(transcriber, clip.Wav, ct);
                if (heard.Length == 0) heard = "(no speech was heard in it)";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                heard = $"(it couldn't be transcribed: {ex.Message})";
            }
            transcripts.Add(clip.Label is { } label ? $"{label}: {heard}" : heard);
        }
        return (null, "Transcript of the recording (the current model can't hear audio, so the Speech In model transcribed it; "
                    + "sounds other than speech are not in it):\n\n" + string.Join("\n\n", transcripts));
    }

    /// <summary>
    /// Asks the image-recognition model to describe one image. Returns null if that model can't process
    /// images or the call fails (cancellation propagates).
    /// </summary>
    private async Task<string?> DescribeImageAsync(
        ILlmProvider imageProvider, LlmAttachment image, CancellationToken ct)
    {
        if (!imageProvider.SupportsImages) return null;

        const string system =
            "You are an image analyst. Describe the image thoroughly and factually so someone who can't see " +
            "it understands what's there: overall layout, any visible text (transcribe it), UI elements, " +
            "charts/figures, and anything notable. Be complete but concise; don't speculate beyond what's shown.";

        try
        {
            var resp = await imageProvider.CompleteAsync(
                [new(LlmRole.System, Framed(system)),
                 new(LlmRole.User, "Describe this image.") { Attachments = [image] }],
                ct);
            return resp?.RawText;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private static IClientTool BuildGetClientCommandsTool(IReadOnlyList<IClientTool> pageTools)
        => new DelegateClientTool(
            "get_client_commands",
            "List every client tool available here, with descriptions and parameters.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => Task.FromResult(ToolResult.Ok(
                $"{pageTools.Count} tool(s) available", Agent.ToolCatalog.Describe(pageTools))),
            parallelizable: true);

    /// <summary>
    /// What the model is told, in the order it matters: who it is and what its replies can draw; how to reply in this
    /// mode; what the user is looking at; and, for a model offered no tools of its own, how to act. Nothing it cannot use —
    /// approval is the app's business, not the
    /// model's, and what it does is shown from the calls themselves, so it is never asked to explain before acting.
    /// </summary>
    private string BuildSystemPrompt(IPageViewModel? page, string context, string? acting, string? replyStyle)
    {
        var persona = _workspace.Workspace.Persona;
        var aiName  = string.IsNullOrWhiteSpace(persona?.Name) ? "Aria" : persona!.Name!.Trim();

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(persona?.SystemPrompt))
            sb.Append(persona!.SystemPrompt!.Trim()).Append("\n\n");

        sb.Append($"You are {aiName}, the assistant built into Nexaflow, a desktop application for working with the files, ")
          .Append("documents and programs on the user's machine. Your replies are shown as Markdown, which here draws far ")
          .Append("more than text — tables, maths, diagrams, charts, codes and music among it: get_markdown_syntaxes lists ")
          .Append("what it can draw, and get_markdown_syntax shows how to write one.\n\n");

        // How to reply here — spoken, or written in a small panel — comes straight after who it is.
        if (replyStyle is { Length: > 0 }) sb.Append(replyStyle.Trim()).Append("\n\n");


        sb.Append("# What the user is looking at\n").Append(context.Trim()).Append("\n\n");

        // Page-specific guidance (what the model can usefully do on this page).
        var guidance = page?.GetAiSystemPromptGuidance();
        if (!string.IsNullOrWhiteSpace(guidance))
            sb.Append(guidance!.Trim()).Append("\n\n");

        // How to act — only for a model with no tool calling of its own; any other is offered its tools in it.
        if (acting is { Length: > 0 }) sb.Append(acting);
        // Enhanced AI Protection Mode, while on, frames all of it: ahead of the persona, which cannot set it aside.
        return Framed(sb.ToString().TrimEnd());
    }

    /// <summary><paramref name="systemPrompt"/>, opening with the protected-audience policy while Enhanced AI Protection Mode is on
    /// (<see cref="ProtectedAudience"/>), as the shell's settings say when it is made.</summary>
    private string Framed(string systemPrompt) => ProtectedAudience.Framed(systemPrompt, _shell.EnhancedAiProtection);
}
