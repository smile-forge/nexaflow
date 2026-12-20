using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Font.ClientTools;
using Nexaflow.Features.Font.Models;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Font.ViewModels;

/// <summary>
/// The Font viewer page: an editable preview string set at once in every font on a compare list, and a details panel for the
/// selected one. Opens blank (a standalone compare) or with one or more font files read in and the first selected (the "As Font"
/// action). Fonts come from the installed set (the picker overlay), from files (the picker, a drop, a re-open), read by
/// <see cref="FontFileReader"/>. Owns the families on its list, and lets them go when it is disposed.
/// </summary>
public sealed partial class FontViewModel : ObservableObject, IPageViewModel, IContextPreview, IDisposable
{
    private readonly IShellServices _shell;
    private readonly InstalledFonts _installed;
    private bool _read;
    private readonly FontFileReader _reader = new();

    /// <summary>The runtime's file system the font files are read through — on disk, in an archive or on a location.</summary>
    private readonly IVirtualFileSystem _vfs;

    /// <summary>Shared preview settings (text and size) attached to every compare item.</summary>
    public FontPreviewOptions Options { get; } = new();

    public ObservableCollection<FontItemViewModel> Fonts { get; } = [];

    /// <summary>True once at least one font has been added — drives the empty-state hint.</summary>
    public bool HasFonts => Fonts.Count > 0;

    [ObservableProperty] private FontItemViewModel? _selectedFont;

    public FontViewModel(IEnumerable<string>? paths, IShellServices shell, IVirtualFileSystem vfs, InstalledFonts installed)
    {
        _shell = shell;
        _vfs = vfs;
        _installed = installed;
        Fonts.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasFonts));
            // Search hits are list positions, so adding or removing a font invalidates them. Dropping the search is the honest
            // response — silently renumbering would step "next match" onto a row that never matched.
            ClearSearch();
        };

        var list = paths?.Where(p => !string.IsNullOrWhiteSpace(p)).ToList() ?? [];
        Loaded = LoadAllAsync(list);
    }

    /// <summary>The fonts the page opened on, read in — each one, or why it could not be. Started by the constructor, because a
    /// file may be on a location, where reading it is a round trip nothing should wait for.</summary>
    public Task Loaded { get; }

    private async Task LoadAllAsync(IReadOnlyList<string> paths)
    {
        try
        {
            foreach (var p in paths) await LoadFontsFromFileAsync(p, preselect: SelectedFont is null);
        }
        finally
        {
            _read = true;
            OnPropertyChanged(nameof(IsContextReady));
        }
    }

    /// <summary>The selection's faces are read (an installed family's, the first time) and its representative face picked.</summary>
    partial void OnSelectedFontChanged(FontItemViewModel? value) => _ = value?.LoadFacesAsync();

    // ── Commands ─────────────────────────────────────────────────────────────

    [RelayCommand]
    private void AddFont() =>
        _shell.ShowOverlay(new FontPickerViewModel(_shell, _installed, OnPickInstalled, OnPickFile));

    private void OnPickInstalled(string family) =>
        AddItem(new FontItemViewModel(LoadedFont.Installed(family, _installed)), select: true);

    private async void OnPickFile(string path) => await LoadFontsFromFileAsync(path, preselect: true);

    private void AddItem(FontItemViewModel item, bool select)
    {
        item.AttachOptions(Options);
        Fonts.Add(item);
        if (select) SelectedFont = item;
    }

    [RelayCommand]
    private void RemoveFont(FontItemViewModel? item)
    {
        if (item is null) return;
        var index = Fonts.IndexOf(item);
        if (index < 0) return;

        // Decided before the removal: a list showing the selection clears it as the row goes, which would read as "not selected".
        var wasSelected = SelectedFont == item;
        Fonts.RemoveAt(index);
        if (wasSelected)
            SelectedFont = Fonts.Count == 0 ? null : Fonts[Math.Min(index, Fonts.Count - 1)];
        item.Dispose();
    }

    [RelayCommand]
    private async Task CopyName()
    {
        if (SelectedFont is { } f) await SetClipboardAsync(f.DisplayName);
    }

    [RelayCommand]
    private async Task CopyPath()
    {
        if (SelectedFont?.SourcePath is { } p) await SetClipboardAsync(p);
    }

    /// <summary>Copies one cell of the selected face's glyph map; an empty cell has nothing to copy.</summary>
    [RelayCommand]
    private async Task CopyGlyph(string? glyph)
    {
        if (!string.IsNullOrEmpty(glyph)) await SetClipboardAsync(glyph);
    }

    private Task SetClipboardAsync(string text) => _shell.Clipboard.WriteAsync(ComposedPayload.OfText(text));

    // ── Loading ──────────────────────────────────────────────────────────────

    /// <summary>A re-open — an "As Font" open landing on this tab — loads the fonts it routes here, so they aren't silently dropped.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (pageParams.TryGetValue("paths", out var paths) && !string.IsNullOrWhiteSpace(paths))
            _ = OpenFilesAsync(paths.Split('|', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Loads the fonts at <paramref name="paths"/> into the compare list (one already listed is not read again) and
    /// selects the first.</summary>
    public async Task OpenFilesAsync(IEnumerable<string> paths)
    {
        FontItemViewModel? first = null;
        foreach (var path in paths.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            var existing = Fonts.FirstOrDefault(f => string.Equals(f.SourcePath, path, StringComparison.OrdinalIgnoreCase));
            first ??= existing ?? await LoadFontsFromFileAsync(path, preselect: false);
        }
        if (first is not null) SelectedFont = first;
    }

    /// <summary>Loads one file (which may yield several families, or one that says why it could not be read); returns the first.</summary>
    private async Task<FontItemViewModel?> LoadFontsFromFileAsync(string path, bool preselect)
    {
        FontItemViewModel? first = null;
        foreach (var font in await _reader.ReadAsync(_vfs, path))
        {
            var item = new FontItemViewModel(font);
            AddItem(item, select: false);
            first ??= item;
        }

        if (preselect && first is not null) SelectedFont = first;
        return first;
    }

    // ── AI resolution ────────────────────────────────────────────────────────

    /// <summary>
    /// Resolves a client-tool font reference to a list item: a 1-based index (matching <see cref="GetContext"/>'s numbering), an
    /// exact name, then a name substring — or the selected / first renderable font when the reference is blank. Null if nothing
    /// matches.
    /// </summary>
    public FontItemViewModel? ResolveFont(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
            return SelectedFont ?? Fonts.FirstOrDefault(f => f.CanRender);

        var r = reference.Trim();
        if (int.TryParse(r, out var idx) && idx >= 1 && idx <= Fonts.Count)
            return Fonts[idx - 1];

        return Fonts.FirstOrDefault(f => string.Equals(f.DisplayName, r, StringComparison.OrdinalIgnoreCase))
            ?? Fonts.FirstOrDefault(f => f.DisplayName.Contains(r, StringComparison.OrdinalIgnoreCase));
    }

    // ── IPageViewModel ───────────────────────────────────────────────────────

    /// <summary>False until the files the page opened on are read, so the model is never told of a compare list still filling.</summary>
    public bool IsContextReady => _read;

    public string GetContext()
    {
        // No style qualifier: the page has no bold/italic/underline toggles, so each row renders in its own selected face and
        // saying "regular" would misdescribe a face that is itself bold or italic.
        if (Fonts.Count == 0)
            return "Font viewer, empty (blank compare mode) — no fonts added yet. The user would render " +
                   $"the preview text \"{Options.PreviewText}\" at {Options.PreviewSizePt:0}pt.";

        var sb = new StringBuilder();
        sb.Append($"Font viewer comparing {Fonts.Count} font(s), each rendering the same sample text so the " +
                  "user can compare them. Fonts:");
        for (var i = 0; i < Fonts.Count; i++)
        {
            var f = Fonts[i];
            var mark = f == SelectedFont ? " (selected)" : "";
            var status = f.CanRender ? f.IsInstalled ? "installed" : f.IsDecoded ? "from WOFF file" : "from file"
                                     : "UNREADABLE";
            sb.Append($" {i + 1}. {f.DisplayName} [{status}]{mark};");
        }
        sb.Append($" Preview text (large line): \"{Options.PreviewText}\" at {Options.PreviewSizePt:0}pt, " +
                  "each in that font's selected face.");
        sb.Append($" Each row also shows this small specimen line: \"{Options.SpecimenText}\".");
        return sb.ToString();
    }

    // ── IContextPreview ──────────────────────────────────────────────────────

    /// <summary>
    /// A scrollable, read-only list of the compared fonts for the conversation context panel: each font's Identity rows above an
    /// "abcde" specimen set in that font, so the panel shows what the page shows without re-hosting the live compare list.
    /// </summary>
    /// <remarks>
    /// A fresh model every time the chip is selected, per the contract — its view binds to the page's <see cref="Fonts"/> items but
    /// owns none of them, and is discarded on deselect.
    /// </remarks>
    public object CreateContextPreview() => new PagePreview<FontViewModel>(this);

    /// <summary>
    /// The scope this page's tools act within — a signature of the compared font set, so two font pages pinned together don't
    /// collapse first-wins in the conversation hub. There's no single backing file (fonts are installed or loaded from files), so
    /// the scope is each font's source path — or its display name when installed (no path) — joined in list order, with a constant
    /// for the empty compare list. Deterministic for a given set.
    /// </summary>
    public string? GetSecurityContext() =>
        Fonts.Count == 0
            ? "font-viewer (empty)"
            : "fonts: " + string.Join(" | ", Fonts.Select(f => f.SourcePath ?? f.DisplayName));

    /// <summary>The font files this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFiles(Fonts.Select(f => f.SourcePath).OfType<string>());

    public IReadOnlyList<IClientTool> GetClientTools() =>
        [new FontDetailsTool(this), new FontRenderTool(this), .. ListTools()];

    public string? GetAiSystemPromptGuidance() =>
        "This is a font viewer/comparison page. Fonts are listed in the context by a 1-based index and " +
        "name. Use get_font_details to read any listed font's metadata, and render_font_preview to see a " +
        "listed font rendered as an image (you cannot otherwise see glyph shapes). Reference a font by its " +
        "index or name.";

    /// <summary>The page closed: every family on its list is let go, and with them whatever drew their faces.</summary>
    public void Dispose()
    {
        foreach (var font in Fonts) font.Dispose();
    }
}
