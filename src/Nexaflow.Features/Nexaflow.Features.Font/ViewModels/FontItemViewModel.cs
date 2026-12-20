using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Font.Models;
using Nexaflow.Localization;

namespace Nexaflow.Features.Font.ViewModels;

/// <summary>
/// One family on the compare list: its row (the preview text set in the chosen face, the specimen beneath), and — while it is
/// the selection — the details panel's face chips, detail rows and paged glyph map. Alike for an installed family, a family read
/// from a file and a file that could not be read; what each is lives in its <see cref="Font"/>. An installed family's faces are read
/// only when it is first selected, so a long list stays cheap.
/// </summary>
public sealed partial class FontItemViewModel : ObservableObject, IDisposable
{
    private const int GlyphPageSize = 500;

    public FontItemViewModel(LoadedFont font)
    {
        Font = font;
        if (font.KnownFaces is { Count: > 0 } known) _faces = [.. known.Select(f => new FontFaceViewModel(f))];
    }

    public LoadedFont Font { get; }

    public string DisplayName => Font.DisplayName;
    public string? SourcePath => Font.SourcePath;
    public bool IsDecoded => Font.IsDecoded;
    public bool CanRender => Font.CanRender;
    public string? LoadError => Font.LoadError;

    /// <summary>True for a family installed on this machine, which has no file of its own to copy.</summary>
    public bool IsInstalled => Font.IsInstalled;

    public string SourceLabel => FontDetailRows.SourceLabel(Font);

    /// <summary>True when a "?" page search matched this font's name. Marks rather than filters: the compare list exists to be
    /// compared, so hiding the rows that didn't match would defeat the page.</summary>
    [ObservableProperty] private bool _isSearchHit;

    // ── Faces ────────────────────────────────────────────────────────────────

    /// <summary>The family's faces: a file's from the start, an installed family's once <see cref="LoadFacesAsync"/> has read them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Representative), nameof(SpecimenLook), nameof(Details), nameof(IdentityRows))]
    private IReadOnlyList<FontFaceViewModel> _faces = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Look), nameof(Details), nameof(IdentityRows))]
    private FontFaceViewModel? _selectedFace;

    /// <summary>The face the family is represented by: its regular one, or its first.</summary>
    public FontFaceViewModel? Representative => Faces.FirstOrDefault(f => f.Face.IsRegular) ?? Faces.FirstOrDefault();

    /// <summary>
    /// Reads the faces if they are not known yet, and picks the representative one when none is picked. Called when the family
    /// becomes the selection. An installed family whose faces cannot be read keeps its row, set in the family's own regular face.
    /// </summary>
    public async Task LoadFacesAsync()
    {
        if (!CanRender) return;
        if (Faces.Count == 0)
        {
            IReadOnlyList<FontFace> read;
            try { read = await Font.ReadFacesAsync(); }
            catch (Exception) { read = []; }
            if (Faces.Count == 0 && read.Count > 0) Faces = [.. read.Select(f => new FontFaceViewModel(f))];
        }
        SelectedFace ??= Representative;
    }

    partial void OnSelectedFaceChanged(FontFaceViewModel? oldValue, FontFaceViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null) newValue.IsSelected = true;
        GlyphPage = 0;
        RaiseGlyphState();
    }

    /// <summary>Sets the row, the details and the glyph map in another face (a chip's click).</summary>
    [RelayCommand]
    private void SelectFace(FontFaceViewModel? face)
    {
        if (face is not null) SelectedFace = face;
    }

    // ── How the row is set ───────────────────────────────────────────────────

    /// <summary>The page's shared preview settings (text and size), attached when the family joins a compare list.</summary>
    public FontPreviewOptions? Options { get; private set; }

    public void AttachOptions(FontPreviewOptions options)
    {
        Options = options;
        OnPropertyChanged(nameof(Options));
    }

    /// <summary>
    /// What the preview text is set in: the chosen face exactly as it is designed — there are no bold or italic overrides, so a
    /// different weight or slant is chosen by its chip. Null for a file that could not be read.
    /// </summary>
    public FontLook? Look =>
        !CanRender ? null
        : (SelectedFace ?? Representative)?.Face is { } face ? LookOf(face)
        : IsInstalled ? FontLook.Installed(DisplayName)
        : null;

    /// <summary>What the small specimen line is set in: the family's representative face, whichever face the row shows.</summary>
    public FontLook? SpecimenLook =>
        !CanRender ? null
        : IsInstalled ? FontLook.Installed(DisplayName)
        : Representative?.Face is { } face ? LookOf(face)
        : null;

    private FontLook LookOf(FontFace face) => IsInstalled ? FontLook.Installed(DisplayName, face) : FontLook.Of(face, Font.Lifetime);

    // ── Details ──────────────────────────────────────────────────────────────

    private IReadOnlyList<FontFace> FaceModels => [.. Faces.Select(f => f.Face)];

    /// <summary>Every detail group for the chosen face.</summary>
    public IReadOnlyList<DetailRow> Details => FontDetailRows.For(Font, FaceModels, SelectedFace?.Face);

    /// <summary>The identity rows alone, with no heading — what the context preview lists above the font's sample.</summary>
    public IReadOnlyList<DetailRow> IdentityRows => FontDetailRows.Identity(Font, FaceModels, SelectedFace?.Face);

    // ── Glyph map (paged) ────────────────────────────────────────────────────

    [ObservableProperty] private int _glyphPage;

    private IReadOnlyList<int>? _shown;

    /// <summary>The characters the chosen face maps that can be shown — no control codes, no surrogate halves — read once per face.</summary>
    private IReadOnlyList<int> ShownCodePoints =>
        _shown ??= [.. ((SelectedFace ?? Representative)?.Face.CodePoints ?? []).Where(IsShowable)];

    private static bool IsShowable(int cp) =>
        cp >= 0x20 && cp != 0x7F && cp is not (>= 0x80 and <= 0x9F) && cp <= 0x10FFFF && cp is not (>= 0xD800 and <= 0xDFFF);

    /// <summary>The current page of the map; Prev and Next walk through them all.</summary>
    public IReadOnlyList<GlyphCell> GlyphSamples =>
        GlyphsOnPage(GlyphPage);

            /// <summary>One page of the map, counted from 0 — what the assistant reads without turning the page.</summary>
            public IReadOnlyList<GlyphCell> GlyphsOnPage(int page) =>
                [.. ShownCodePoints.Skip(page * GlyphPageSize).Take(GlyphPageSize).Select(cp => new GlyphCell(cp))];

            /// <summary>How many characters the chosen face maps that can be shown.</summary>
            public int GlyphCount => ShownCodePoints.Count;

    public int GlyphPageCount => Math.Max(1, (ShownCodePoints.Count + GlyphPageSize - 1) / GlyphPageSize);
    public bool HasGlyphPages => ShownCodePoints.Count > GlyphPageSize;
    public bool CanPrevGlyphPage => GlyphPage > 0;
    public bool CanNextGlyphPage => GlyphPage < GlyphPageCount - 1;

    public string GlyphPageLabel
    {
        get
        {
            var total = ShownCodePoints.Count;
            if (total == 0) return Str.Get("Font.Glyphs.None");
            var start = GlyphPage * GlyphPageSize + 1;
            var end = Math.Min(start + GlyphPageSize - 1, total);
            return Str.Format("Font.Glyphs.PageFormat", start, end, total);
        }
    }

    [RelayCommand(CanExecute = nameof(CanPrevGlyphPage))]
    private void PrevGlyphPage() => GlyphPage--;

    [RelayCommand(CanExecute = nameof(CanNextGlyphPage))]
    private void NextGlyphPage() => GlyphPage++;

    partial void OnGlyphPageChanged(int value) => RaiseGlyphState();

    partial void OnFacesChanged(IReadOnlyList<FontFaceViewModel> value)
    {
        OnPropertyChanged(nameof(Look));
        RaiseGlyphState();
    }

    private void RaiseGlyphState()
    {
        _shown = null;
        OnPropertyChanged(nameof(GlyphSamples));
        OnPropertyChanged(nameof(GlyphPageLabel));
        OnPropertyChanged(nameof(GlyphPageCount));
        OnPropertyChanged(nameof(HasGlyphPages));
        OnPropertyChanged(nameof(CanPrevGlyphPage));
        OnPropertyChanged(nameof(CanNextGlyphPage));
        PrevGlyphPageCommand.NotifyCanExecuteChanged();
        NextGlyphPageCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The list let the family go: so does whatever drew its faces.</summary>
    public void Dispose() => Font.Dispose();
}
