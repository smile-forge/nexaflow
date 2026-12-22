using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Writing.ClientTools;
using Nexaflow.Features.Writing.Model;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Markdown.Packaging;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Features.Writing.ViewModels;

/// <summary>
/// Backing view-model for <see cref="Views.WritingView"/>: one document of a format a sub-feature supplies (<see cref="IWritingFormat"/>),
/// shown rendered and written in place, as raw source, or both side by side — whichever of those its format has (<see cref="WritingViewMode"/>).
/// Both surfaces hold the one <see cref="Document"/>, so what is written in either is in both. The file it is read from and saved to is the
/// session's (<see cref="WritingSession"/>), and what the footer says is the format's (<see cref="IWritingTally"/>); what is here is what the
/// page shows and what its buttons do.
/// </summary>
public sealed partial class WritingViewModel : ObservableObject, IPageViewModel, IContextPreview, IEditedPage
{
    // ── File state ────────────────────────────────────────────────────────

    /// <summary>The file the document is read from, held under and saved to, and where what it shows is read from.</summary>
    private readonly WritingSession _session;

    /// <summary>What kind of document it is: what it is read in, which views and panels it has, what its footer says.</summary>
    public IWritingFormat Format { get; }

    /// <summary>The runtime's file system the document is read and saved through — on disk, in an archive or on a location.</summary>
    private readonly IVirtualFileSystem _vfs;

    /// <summary>The file the document is: the one it was opened from, then the one it was last saved as.</summary>
    public string FilePath => _session.Path;

    public string FileName => _vfs.GetDisplayName(FilePath);

    /// <summary>
    /// Where the files the document shows or links to are read from: the file's own folder — or, for a package, the folder it is unpacked in
    /// while it is open, which a save packs up again.
    /// </summary>
    public string? DocumentFolder => _session.Folder;

    /// <summary>The pictures the document shows, read beside it — from <see cref="DocumentFolder"/>, so a document saved somewhere else
    /// shows the pictures beside that one.</summary>
    public IContentPictures Pictures => _pictures ??= new DocumentPictures(_vfs, DocumentFolder);

    private DocumentPictures? _pictures;

    /// <summary>The folder read from now — after the file is read or saved as another — said again, with the pictures read there.</summary>
    private void FolderMoved(string? was)
    {
        if (string.Equals(was, DocumentFolder, StringComparison.Ordinal)) return;

        _pictures = null;
        OnPropertyChanged(nameof(DocumentFolder));
        OnPropertyChanged(nameof(Pictures));
    }

    /// <summary>
    /// Where a draft is offered to be saved — a document made for the reader and kept in a temp folder, such as a page read
    /// into Markdown — or null for a file opened where it lives. A draft's Save asks where, starting here, and once saved it
    /// is that file.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string? _draftFolder;

    /// <summary>Raised, with the new file, once the document is saved as another file and is that file from then on.</summary>
    public event Action<string>? Moved;

    /// <summary>Raised when the tab, already showing its document, is asked to land at a saved reference in it (<c>heading:getting-started</c>).</summary>
    public event Action<string>? PlaceRequested;

    /// <summary>Raised when the tab, already showing its document, is asked to land at a heading in it, named by its titles, outermost first.</summary>
    public event Action<IReadOnlyList<string>>? HeadingRequested;

    /// <summary>Shown again with a saved reference or a heading: lands there, a reference before a heading.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (pageParams.GetValueOrDefault(WritingTabRegistration.PlaceParameter) is { Length: > 0 } place)
            PlaceRequested?.Invoke(place);
        else if (pageParams.GetValueOrDefault("heading") is { Length: > 0 } heading)
            HeadingRequested?.Invoke(heading.Split('>', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Heading title-path to scroll to once rendered (set when opened from a snaplink), or null.</summary>
    public IReadOnlyList<string>? InitialHeading { get; }

    /// <summary>
    /// A saved reference to land on once rendered (<c>heading:getting-started</c>) — set when a link leads into the document at a
    /// place, as a summary's heading leads back to its section — or null.
    /// </summary>
    public string? InitialPlace { get; }

    /// <summary>
    /// The language the rendered surface reads, draws and edits the document in, as its format names it for the file — null for Markdown, what a
    /// document is written in where nothing names a language. A file of one notation, a tune, is handed straight to the editor, which then owns
    /// the fence: <see cref="Source"/> holds the tune exactly as the file does, so a save writes what was read.
    /// </summary>
    public string WrittenIn { get; }

    private readonly IShellServices _shell;

    /// <summary>The workspace's AI, which works through the whole document; null where the page was made without one.</summary>
    private readonly IAIService? _ai;

    /// <summary>The gate on the workspace's Documents model, which both whole-document buttons stand behind; null without an AI service.</summary>
    private readonly IAiAbilityGate? _documentModel;

    /// <summary>
    /// Whether Summarise works now, and why not where it does not — the document not one it works on, a summary of it under way
    /// already, no Documents model — for the button to bind; null without an AI service.
    /// </summary>
    public DocumentWorkGate? SummaryWork { get; }

    /// <summary>Whether Translate works now, and why not where it does not, as <see cref="SummaryWork"/> says it for Summarise.</summary>
    public DocumentWorkGate? TranslationWork { get; }

    /// <summary>The whole-document work under way on this document, from here or by the assistant; null without an AI service.</summary>
    private IDocumentWorkWatch? _work;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isDirty;

    // ── Document ──────────────────────────────────────────────────────────

    /// <summary>
    /// The document: shown and written in by both halves of the page, saved from here. It says itself what changed and whether that
    /// is what was saved, so nothing is compared to know either.
    /// </summary>
    public EditedDocument Document { get; } = new();

    /// <summary>
    /// The page's hold on the document as the rendered half shows it, in the document's own language: what the footer asks what the document
    /// comes to (<see cref="ContentEditor.Stats"/>), of the parser that holds it.
    /// </summary>
    public ContentEditor Editor { get; }

    /// <summary>The whole document as one string — what is saved, and what the assistant reads.</summary>
    public string Source => Document.ToString();

    /// <summary>Which of the three surfaces the tab is showing: the rendered document (the default), both side
    /// by side, or the raw source.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ViewModeIndex))]
    [NotifyPropertyChangedFor(nameof(ShowRendered))]
    [NotifyPropertyChangedFor(nameof(ShowSource))]
    [NotifyPropertyChangedFor(nameof(IsSplit))]
    [NotifyPropertyChangedFor(nameof(ShowOutline))]
    [NotifyCanExecuteChangedFor(nameof(ToggleOutlineCommand))]
    private WritingViewMode _viewMode;

    /// <summary>The rendered surface is on screen - alone, or as the right half of the split.</summary>
    public bool ShowRendered => ViewMode is WritingViewMode.Rendered or WritingViewMode.Split;

    /// <summary>The raw-source surface is on screen - alone, or as the left half of the split.</summary>
    public bool ShowSource => ViewMode is WritingViewMode.Source or WritingViewMode.Split;

    /// <summary>Both surfaces are on screen, with a drag handle between them.</summary>
    public bool IsSplit => ViewMode is WritingViewMode.Split;

    /// <summary>
    /// The mode as the toolbar slider's position, 0 to 2. The slider snaps to whole ticks, so a value between
    /// two stops only ever arrives mid-drag; it is read as the stop it is nearest.
    /// </summary>
    public double ViewModeIndex
    {
        get => (double)(int)ViewMode;
        set => ViewMode = (WritingViewMode)Math.Clamp((int)Math.Round(value), 0, 2);
    }

    // ── Outline ───────────────────────────────────────────────────────────────

    /// <summary>Whether the reader has opened the outline panel: collapsed until they ask for it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOutline))]
    private bool _isOutlineOpen;

    /// <summary>
    /// The outline panel is on screen: offered by the format, opened, beside the rendered document whose headings it lists. The raw source alone
    /// is not laid out, so it has no outline to list.
    /// </summary>
    public bool ShowOutline => OffersOutline && IsOutlineOpen && ShowRendered;

    /// <summary>Whether the format has an outline to offer — a document of headings; one without has neither the panel nor its toggle.</summary>
    public bool OffersOutline => Format.HasOutline;

    /// <summary>Whether the format offers more than one view, so the page has a view switch.</summary>
    public bool HasViewChoice => System.Numerics.BitOperations.PopCount((uint)Format.Views) > 1;

    /// <summary>The document's headings, in the order written, as the outline panel lists them.</summary>
    public ObservableCollection<WritingOutlineItem> Outline { get; } = [];

    /// <summary>Whether the document has any heading to list.</summary>
    [ObservableProperty] private bool _hasOutline;

    /// <summary>
    /// The heading whose section the reader is in — the row the outline marks, following them down the document as they read or go to one;
    /// null above the first heading.
    /// </summary>
    [ObservableProperty] private WritingOutlineItem? _outlineAt;

    /// <summary>Opens the outline panel, or closes it.</summary>
    [RelayCommand(CanExecute = nameof(CanToggleOutline))]
    private void ToggleOutline() => IsOutlineOpen = !IsOutlineOpen;

    /// <summary>Whether there is an outline to open: the format has one, and the rendered document it lists is on screen.</summary>
    private bool CanToggleOutline => OffersOutline && ShowRendered;

    /// <summary>Lists <paramref name="headings"/> — the rendered document's, as it was last laid out — as the outline.</summary>
    public void TakeOutline(IReadOnlyList<OutlineHeading> headings)
    {
        OutlineAt = null;
        Outline.Clear();

        var highest = headings.Count > 0 ? headings.Min(heading => heading.Rank) : 1;
        foreach (var heading in headings) Outline.Add(new WritingOutlineItem(heading, highest));

        HasOutline = Outline.Count > 0;
    }

    /// <summary>
    /// The reader stands at <paramref name="at"/> in the source — the top of the rendered page — so the outline marks the heading whose section
    /// that is: the last that starts there or before it. The headings are listed in the order written, so they are halved to find it, and a
    /// scroll costs a handful of look-ups however long the outline; one that no longer answers, as the outline is about to change, is passed.
    /// </summary>
    /// <param name="at">Where the reader stands, as a place in the source; nothing moves for less than nought, a page not laid out.</param>
    /// <param name="startOf">Where a heading now starts in the source, or null where none answers to it any more.</param>
    public void Reading(int at, Func<OutlineHeading, int?> startOf)
    {
        if (at < 0) return;

        var (low, high) = (0, Outline.Count - 1);
        WritingOutlineItem? within = null;

        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (StartNear(middle, startOf) is not { } probe)
            {
                high = middle - 1;
                continue;
            }

            if (probe.Start <= at)
            {
                within = Outline[probe.Index];
                low = probe.Index + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        OutlineAt = within;
    }

    /// <summary>The start of the heading listed at <paramref name="index"/>, or of the nearest after it that still answers, up to the end.</summary>
    private (int Index, int Start)? StartNear(int index, Func<OutlineHeading, int?> startOf)
    {
        for (var at = index; at < Outline.Count; at++)
            if (startOf(Outline[at].Heading) is { } start) return (at, start);

        return null;
    }

    // ── Footer stats ──────────────────────────────────────────────────────────

    /// <summary>What the footer says, as the format says it: kept in step with the document rather than worked out on demand, so the footer is a
    /// binding like everything else.</summary>
    [ObservableProperty] private IReadOnlyList<WritingStatusItem> _statusItems = [];

    /// <summary>
    /// The footer said again: what the document's parser counts — its words and lines, its paragraphs, whatever its language says — and how long
    /// the file is. Nothing is counted while nothing shows the document, since only what shows it holds its parser.
    /// </summary>
    private void Counted() =>
        StatusItems = [.. (Editor.Stats()?.Said ?? []).Select(stat => new WritingStatusItem(Str.Format(stat.What, stat.Count))),
                       new WritingStatusItem(SizeFormatter.FormatBytes(_session.Bytes))];

    /// <summary>The footer said again once a run of changes, or of caret moves, has settled — not at every key.</summary>
    private readonly IUiTimer _recount;

    /// <summary>How long changes have to stop for before the footer is counted again.</summary>
    private static readonly TimeSpan CountPause = TimeSpan.FromMilliseconds(300);

    /// <summary>This tab's zoom over the shell's text size. The rendered surface takes it as its body size
    /// (the rest of the document is proportional to that); the source box takes it directly.</summary>
    public TextZoom Zoom { get; } = new();

    // ── Construction ──────────────────────────────────────────────────────

    /// <param name="time">What the page waits on time with — a clock a test moves, for one.</param>
    public WritingViewModel(IWritingFormat format, string filePath, IShellServices shell, IVirtualFileSystem vfs, IReadOnlyList<string>? initialHeading = null,
                            string? draftFolder = null, IAIService? ai = null, string? initialPlace = null, IPrinting? printing = null,
                            TimeProvider? time = null)
    {
        Format         = format;
        _session       = new WritingSession(vfs, format, filePath);
        _recount       = shell.CreateUiDelay(CountPause, Counted);
        Editor         = new ContentEditor(Document);
        Editor.ShownBy    += (_, _) => Counted();
        Editor.CaretMoved += (_, _) => _recount.Restart();
        _time          = time ?? TimeProvider.System;
        _shell         = shell;
        _vfs           = vfs;
        _ai            = ai;
        _printing      = printing;
        _documentModel = ai?.Gate(AiAbility.Documents);
        if (_documentModel is { } documents)
        {
            SummaryWork     = new DocumentWorkGate(documents);
            TranslationWork = new DocumentWorkGate(documents);
        }
        InitialHeading = initialHeading;
        InitialPlace   = initialPlace;
        _draftFolder   = draftFolder;
        WrittenIn      = format.WrittenIn(filePath);
        _viewMode      = format.Views.HasFlag(WritingViews.Rendered) ? WritingViewMode.Rendered : WritingViewMode.Source;
        Document.Changed += (_, change) => Wrote(change);
        Document.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditedDocument.IsDirty)) IsDirty = Document.IsDirty;
        };
        WatchWork();
        Loaded = LoadAsync();
    }

    /// <summary>The document read in — done once <see cref="Source"/> holds what is saved. Started by the constructor, because
    /// the file may be on a location, where reading it is a round trip nothing should wait for.</summary>
    public Task Loaded { get; }

    /// <summary>The file has been read into the page, or refused: until then the assistant has nothing to be told.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isDocumentRead;

    public bool IsContextReady => IsDocumentRead;

    private async Task LoadAsync()
    {
        try { await OpenFileAsync(); }
        finally { IsDocumentRead = true; }
    }

    /// <summary>
    /// Reads the document in (<see cref="WritingSession.ReadAsync"/>), then watches the file. A file that cannot be read says why, and leaves the
    /// page empty, clean and read-only. A document with no file of the reader's behind it yet — a new one, or a draft made for them in the app's
    /// own temp folder, which what made it may still be writing — opens being edited, and holds nothing: there is nothing on disk to keep safe
    /// from a stray keystroke.
    /// </summary>
    private async Task OpenFileAsync()
    {
        var folder = DocumentFolder;
        ContentDocument? text;
        try
        {
            text = await _session.ReadAsync();
        }
        catch (WritingTooLongException ex)
        {
            _shell.ShowError(Str.Format("Writing.Error.TooLongFormat", FileName, ex.Characters));
            return;
        }
        catch (WritingRefusedException ex)
        {
            _shell.ShowError(ex.Message);
            return;
        }
        catch (Exception ex) when (Unreadable(ex))
        {
            _shell.ShowError(Str.Format("Writing.Error.OpenFailedFormat", FileName, ex.Message));
            return;
        }

        if (text is not null) Document.Load(text);
        FolderMoved(folder);
        Counted();

        if (OffersEditing && (text is null || DraftFolder is not null)) IsEditing = true;

        await WatchAsync();
    }

    // ── Commands ──────────────────────────────────────────────────────────

    // ── Printing ──────────────────────────────────────────────────────────

    /// <summary>The platform's printer; none where the page is made without one, when there is nothing to print with.</summary>
    private readonly IPrinting? _printing;

    /// <summary>
    /// The document as it is drawn, as something to print. Set by the view: the surface knows the faces, pictures and data it is drawn with
    /// (public because the view's hooks are page surface, like <see cref="FindInRendered"/>).
    /// </summary>
    public Func<IPrintable>? Printable { get; set; }

    /// <summary>Whether there is a printer to print with.</summary>
    public bool CanPrint => _printing is not null;

    /// <summary>
    /// The document on paper: the printer and its sheet are asked for, then the whole document is laid out for that sheet and printed as it
    /// is drawn — whichever surface is showing, since both hold the one document.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanPrint))]
    private async Task PrintAsync()
    {
        if (_printing is null || Printable is not { } printable) return;

        var outcome = await _printing.PrintAsync(printable(), CancellationToken.None);
        if (outcome is { End: PrintEnd.Failed, Why: { } why }) PrintFailed(why);
    }

    /// <summary>Says printing the document failed, and why — the printer would not take it, or went away.</summary>
    public void PrintFailed(string why) => _shell.ShowError(Str.Format("Writing.Error.PrintFormat", why));

    /// <summary>Tells the reader the document was saved without the files it links to that could not be found, naming the first few.</summary>
    private void NotFound(IReadOnlyList<string> missing)
    {
        if (missing.Count == 0) return;
        const int Named = 5;
        var named = string.Join(", ", missing.Take(Named)) + (missing.Count > Named ? ", …" : "");
        _shell.ShowError(Str.Format("Writing.Error.AttachmentsNotFoundFormat", missing.Count, named));
    }

    /// <summary>
    /// Lets go of what follows the workspace's models, of the watch on the file, of the hold on it and of the folder a package was unpacked in,
    /// once the document is closed.
    /// </summary>
    public void Release()
    {
        _released = true;
        if (_work is { } work)
        {
            work.PropertyChanged -= OnWorkChanged;
            work.Dispose();
        }
        SummaryWork?.Dispose();
        TranslationWork?.Dispose();
        _documentModel?.Dispose();

        _recount.Dispose();
        Editor.Dispose();
        _watch?.Dispose();
        _watch = null;
        _session.Dispose();
    }

    // ── Links ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Follows a link out of the document: the shell routes it to whichever feature claims it — a web page to the
    /// browser, a path to the viewer for that kind of file — and nothing claiming it leaves it to open the way any
    /// other link does. A link into the document never reaches here; the surface answers those itself, being the
    /// only thing that knows where they go.
    ///
    /// <para>
    /// A link into another markdown document at a place (<see cref="PlaceLink"/>) opens that document, or brings forward the tab showing it,
    /// at the place: the reference is markdown's own, so it is followed here rather than handed to a shell that cannot read it.
    /// </para>
    /// </summary>
    public bool FollowLink(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;

        if (PlaceLink.Read(url) is { } link)
        {
            _shell.OpenTab(WritingTabRegistration.StaticPageKind, new Dictionary<string, string>
            {
                ["path"] = link.Path,
                [WritingTabRegistration.PlaceParameter] = link.Place,
            });
            return true;
        }

        return _shell.HandleObject(url);
    }

    // ── The whole document, with the workspace's AI ───────────────────────

    /// <summary>
    /// Whether the document can be worked through as a whole: a Markdown document — a file, or a package as a .docx is one — saved
    /// where it is, not a draft, nor a file of one fenced language drawn whole.
    /// </summary>
    public bool WorksOnDocument => DocumentRefusal is null;

    /// <summary>Why the document cannot be worked through as a whole, as the buttons' tooltips say it; null where it can.</summary>
    private string? DocumentRefusal =>
        WrittenIn != ContentLanguages.MarkdownLanguage || !MarkdownDocuments.Names(FilePath) ? Str.Format("Writing.DocumentWork.NotADocumentFormat", FileName)
      : DraftFolder is not null                                     ? Str.Get("Writing.DocumentWork.SaveFirst")
      : null;

    /// <summary>Whether the document is being summarised now, from here or by the assistant.</summary>
    public bool IsSummarizing => Underway(DocumentWorkKind.Summary).Count > 0;

    /// <summary>Whether the document is being translated now, into any language, from here or by the assistant.</summary>
    public bool IsTranslating => Underway(DocumentWorkKind.Translation).Count > 0;

    /// <summary>What Translate's tooltip says: what it does, or each translation of the document under way and how far it has got.</summary>
    public string TranslateTip => Underway(DocumentWorkKind.Translation) is { Count: > 0 } translating
        ? string.Join("\n\n", translating.Select(Saying))
        : Str.Get("Writing.Toolbar.Translate.Tip");

    /// <summary>The work of <paramref name="kind"/> under way on the document now.</summary>
    private IReadOnlyList<DocumentWorkUnderway> Underway(DocumentWorkKind kind) =>
        _work is null ? [] : [.. _work.Underway.Where(work => work.Kind == kind)];

    /// <summary>Work under way, as a tooltip says it: what is being done, then how far it has got.</summary>
    private static string Saying(DocumentWorkUnderway work)
    {
        var doing = work.Kind == DocumentWorkKind.Translation
            ? Str.Format("Writing.DocumentWork.TranslatingFormat", work.Language ?? string.Empty)
            : Str.Get("Writing.DocumentWork.Summarizing");
        return work.Progress is { } progress ? $"{doing}\n{progress}" : doing;
    }

    /// <summary>Follows the work under way on the document where it is now — again after it is saved somewhere else.</summary>
    private void WatchWork()
    {
        if (_work is { } watched)
        {
            watched.PropertyChanged -= OnWorkChanged;
            watched.Dispose();
        }
        _work = _ai?.WatchDocumentWork(FilePath);
        if (_work is not null) _work.PropertyChanged += OnWorkChanged;
        RefreshDocumentWork();
    }

    private void OnWorkChanged(object? sender, PropertyChangedEventArgs e) => RefreshDocumentWork();

    partial void OnDraftFolderChanged(string? value) => RefreshDocumentWork();

    /// <summary>
    /// Says again whether each whole-document button works, and why not: the document's reason first, then — for Summarise — a
    /// summary of it under way already. Translate stays open while it translates, into any other language.
    /// </summary>
    private void RefreshDocumentWork()
    {
        var refusal = DocumentRefusal;
        if (SummaryWork is { } summary)
            summary.Refusal = refusal ?? (Underway(DocumentWorkKind.Summary) is [var summarizing, ..] ? Saying(summarizing) : null);
        if (TranslationWork is { } translation) translation.Refusal = refusal;

        OnPropertyChanged(nameof(IsSummarizing));
        OnPropertyChanged(nameof(IsTranslating));
        OnPropertyChanged(nameof(TranslateTip));
        SummarizeCommand.NotifyCanExecuteChanged();
        OpenTranslateCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Whether the language to translate into is being chosen.</summary>
    [ObservableProperty]
    private bool _isTranslateOpen;

    /// <summary>The language to translate into, named in English; the reader's own to start with.</summary>
    [ObservableProperty]
    private string _translateInto = TranslationLanguages.ReadersOwn();

    /// <summary>Languages offered to translate into, named in English as the model is asked them; any other may be typed.</summary>
    public IReadOnlyList<string> Languages => TranslationLanguages.Offered;

    /// <summary>
    /// Summarises the whole document — as it stands, edits not yet saved included — with the workspace's Documents model: a
    /// background job, listed with the others and stoppable there; the summary opens beside it when made.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSummarize))]
    private Task Summarize() => StartDocumentWorkAsync(SummaryWork, ai => ai.SummarizeDocument(new DocumentAsked(FilePath, Source, DocumentFolder)));

    /// <summary>Whether Summarise sets anything going: the document is one it works on, and no summary of it is under way.</summary>
    private bool CanSummarize => WorksOnDocument && !IsSummarizing;

    /// <summary>Asks which language to translate the document into.</summary>
    [RelayCommand(CanExecute = nameof(WorksOnDocument))]
    private void OpenTranslate() => IsTranslateOpen = true;

    /// <summary>Leaves the document untranslated.</summary>
    [RelayCommand]
    private void CancelTranslate() => IsTranslateOpen = false;

    /// <summary>
    /// Translates the whole document into the language chosen with the workspace's Documents model, a background job as
    /// <see cref="Summarize"/> is; the translation opens beside it when made.
    /// </summary>
    [RelayCommand]
    private async Task Translate()
    {
        if (TranslateInto.Trim() is not { Length: > 0 } language) return;

        IsTranslateOpen = false;
        await StartDocumentWorkAsync(TranslationWork, ai => ai.TranslateDocument(new DocumentAsked(FilePath, Source, DocumentFolder), language));
    }

    /// <summary>
    /// Sets the work going once <paramref name="gate"/> opens on it: where the Documents model waits on a download, its first use
    /// offers it and the work waits for it to land (<see cref="IAiAbilityGate.MakeReadyAsync"/>).
    /// </summary>
    private async Task StartDocumentWorkAsync(DocumentWorkGate? gate, Action<IAIService> start)
    {
        if (_ai is not { } ai || gate is null || !await gate.MakeReadyAsync()) return;

        try { start(ai); }
        catch (InvalidOperationException ex) { _shell.ShowError(ex.Message); }
    }

    // ── Changes ───────────────────────────────────────────────────────────

    /// <summary>
    /// The document changed — written in either half, taken back, loaded: the footer counted again once changes settle, a search under way found
    /// again, and said again.
    /// </summary>
    private void Wrote(ContentSourceChange change)
    {
        _recount.Restart();

        RefoundInSource();
        OnPropertyChanged(nameof(Source));
    }

    // ── AI surface helpers (used by the client tools) ─────────────────────
    // Mutating tools run off the UI thread, and the document and the view mode are what the page's surfaces show, so every write is
    // marshalled through IShellServices.RunOnUiAsync.

    /// <summary>Switches which surface(s) are showing (parity with the toolbar slider).</summary>
    internal Task SetViewModeAsync(WritingViewMode mode) => _shell.RunOnUiAsync(() => { ViewMode = mode; });

    /// <summary>Saves through the same command the toolbar uses; false when there was nothing to save.</summary>
    internal async Task<bool> SaveFromToolAsync()
    {
        if (!IsDirty) return false;
        // Awaited through to the write, so the tool answers once the document is saved, not once a save was asked for.
        return await _shell.RunOnUiAsync(async () =>
        {
            if (SaveCommand.CanExecute(null)) await SaveCommand.ExecuteAsync(null);
            return true;
        });
    }

    /// <summary>The document holds edits not yet written to its file.</summary>
    public bool HoldsUnsavedEdits => IsDirty;

    /// <summary>Writes the document's edits to its file, as its save does: true when nothing is left unsaved.</summary>
    public async Task<bool> SaveEditsAsync(CancellationToken ct)
    {
        if (IsDirty) await SaveFromToolAsync();
        return !IsDirty;
    }

    /// <summary>
    /// Saves the picture of a rendered block where the reader picks, as a PNG: named after the document and the language the
    /// block is written in, and offered beside the document to start with. Whether it was saved.
    /// </summary>
    /// <param name="png">The picture, encoded.</param>
    /// <param name="language">The language of the block's fence, or null where it is in none.</param>
    public async Task<bool> SavePictureAsync(byte[] png, string? language)
    {
        var name = $"{Path.GetFileNameWithoutExtension(FilePath)}-{language ?? "block"}.png";
        var path = await _shell.PickSaveFileAsync(name, [".png"], Path.GetDirectoryName(FilePath), png.Length);
        if (string.IsNullOrEmpty(path)) return false;

        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) path += ".png";

        try
        {
            await _vfs.WriteAllBytesAsync(path, png);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _shell.ShowError(Str.Format("Writing.Error.PictureSaveFailedFormat", path, e.Message));
            return false;
        }
    }

    // ── IPageViewModel ────────────────────────────────────────────────────

    public string GetContext()
    {
        // The most of what is on screen told, so a tall screen of short paragraphs does not crowd out the conversation.
        const int ShownCap = 4000;

        var units = Units;
        var unit  = Format.Unit.Named();
        var dirty = IsDirty ? " (unsaved changes)" : string.Empty;
        var editing = IsEditing ? "being edited" : OffersEditing ? "read-only until editing starts" : "read-only: this kind of document cannot be edited here";

        var sb = new StringBuilder();
        sb.Append($"{Format.DisplayName} document '{FileName}' at '{FilePath}'{dirty}, {editing}. ");
        if (HasViewChoice)
        {
            var mode = ViewMode switch
            {
                WritingViewMode.Source => "raw source",
                WritingViewMode.Split  => "split (raw source beside rendered inline-edit)",
                _                       => "rendered (inline-edit)",
            };
            sb.Append($"Showing the {mode} view. ");
        }
        sb.Append($"{units.Count} {unit}(s), {Source.Length} char(s).");
        if (IsChangedOnDisk) sb.Append($" {ChangedOnDiskMessage}");

        if (OffersOutline)
        {
            var outline = DocumentHeadings.Indented(Source);
            sb.Append(outline.Length > 0 ? $"\nOutline:\n{outline}" : " No headings.");
        }

        if (UnitsShown(units) is (var first, var last))
        {
            sb.Append($"\nOn screen, {unit}s {first + 1}–{last + 1}:\n");
            var told = 0;
            for (var index = first; index <= last; index++)
            {
                if (told > ShownCap)
                {
                    sb.Append($"(and on to {unit} {last + 1})\n");
                    break;
                }

                var line = $"{index + 1}: {units[index]}\n";
                sb.Append(line);
                told += line.Length;
            }
        }

        sb.Append($"\n(Use read_document for the whole document, read_{unit}s for a stretch of it.)");
        return sb.ToString();
    }

    public string? GetSecurityContext() => FilePath;

    /// <summary>The document this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(FilePath);

    public IReadOnlyList<IClientTool> GetClientTools() => WritingTools.For(this);

    public IContext? GetContextObject()
    {
        if (string.IsNullOrEmpty(FilePath)) return null;
        var dir = Path.GetDirectoryName(FilePath);
        if (string.IsNullOrEmpty(dir)) return null;
        return new FileSystemContext
        {
            RootPath      = dir,
            CurrentPath   = dir,
            SelectedItems = [FilePath]
        };
    }

    // ── IContextPreview ───────────────────────────────────────────────────

    /// <summary>A rendered, read-only snapshot of the current document for the conversation context panel.</summary>
    public object CreateContextPreview() => new WritingContextPreview(Source, WrittenIn, Pictures);
}
