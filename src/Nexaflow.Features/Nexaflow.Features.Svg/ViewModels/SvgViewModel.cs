using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Svg.ClientTools;
using Nexaflow.Features.Svg.Loaders;
using Nexaflow.Features.Svg.Models;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Svg.ViewModels;

/// <summary>
/// The SVG viewer page's view-model: what the view shows of the <see cref="SvgFile"/> it stands over — the artwork, the footer's
/// figures, the error that replaces a drawing, and whether the checkerboard is behind it — plus what the assistant is told and given.
/// The file reads itself once, off the UI thread, when the view first asks; the figures are published here as it finishes.
/// </summary>
public sealed partial class SvgViewModel : ObservableObject, IPageViewModel, IContextPreview, IDisposable, ILoadsWhenUsed
{
    public SvgViewModel(string filePath, IVirtualFileSystem vfs, SvgLoader? loader = null) =>
        File = new SvgFile(filePath, vfs, loader ?? new SvgLoader());

    /// <summary>The file this page shows, and everything it says of itself.</summary>
    public SvgFile File { get; }

    public string FilePath => File.Path;
    public string FileName => File.Name;

    /// <summary>The artwork the view draws. Null until loaded, and when the file could not be drawn.</summary>
    [ObservableProperty] private SvgArtwork? _artwork;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isLoaded;

    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _errorMessage = string.Empty;

    [ObservableProperty] private string _dimensionsText = string.Empty;
    [ObservableProperty] private string _viewBoxText = string.Empty;
    [ObservableProperty] private bool _hasViewBox;
    [ObservableProperty] private int _elementCount;
    [ObservableProperty] private string _elementCountText = string.Empty;
    [ObservableProperty] private string _fileSizeText = string.Empty;

    /// <summary>Whether the transparency checkerboard shows behind the art, else the plain canvas colour.</summary>
    [ObservableProperty] private bool _showCheckerboard = true;

    private Task? _firstRead;

    /// <inheritdoc/>
    public Task EnsureLoadedAsync() => _firstRead ??= LoadAsync();

    /// <summary>Reads the file (once, however often asked) and publishes what it came to. Its continuation runs on the caller's thread.</summary>
    public async Task LoadAsync()
    {
        if (IsLoaded) return;
        await File.ReadAsync();
        if (IsLoaded) return;

        Artwork          = File.Artwork;
        FileSizeText     = File.SizeText;
        DimensionsText   = File.DimensionsText;
        ViewBoxText      = File.ViewBoxText;
        HasViewBox       = File.HasViewBox;
        ElementCount     = File.ElementCount;
        ElementCountText = Str.Format("Svg.Footer.ElementCountFormat", File.ElementCount);
        HasError         = File.Failure is not null;
        ErrorMessage     = File.Failure ?? string.Empty;
        IsLoaded         = true;   // releases the AI send gate even on failure
    }

    /// <summary>Multi-line summary for the AI's <c>get_svg_info</c> tool.</summary>
    public string DescribeInfo() => File.Describe();

    /// <summary>
    /// A reminder of the artwork for the conversation context panel: the drawing itself and its size — what the conversation is about,
    /// not the viewer. The panel's header names the file. A fresh control each time the chip is selected, per the contract; it draws
    /// this page's artwork and owns none of it.
    /// </summary>
    public object CreateContextPreview() => new PagePreview<SvgViewModel>(this);

    // ── IPageViewModel ──────────────────────────────────────────────────────────────────────────
    public bool IsContextReady => IsLoaded;

    public string GetContext() => IsLoaded ? File.Context() : $"SVG \"{FileName}\": still loading…";

    public IReadOnlyList<IClientTool> GetClientTools() => SvgTools.For(this);

    public string? GetSecurityContext() => FilePath;

    /// <summary>The drawing this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(FilePath);

    public string? GetAiSystemPromptGuidance() =>
        "This is a static SVG (vector image) viewer. Use render_svg_image to see the artwork and get_svg_info " +
        "for its dimensions, viewBox and element count; set_checkerboard shows or hides the transparency checkerboard on the user's screen.";

    /// <summary>The page closed: the artwork goes, once no frame still drawing it holds it.</summary>
    public void Dispose() => File.Dispose();
}
