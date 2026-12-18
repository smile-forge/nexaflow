using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Interactivity;

using Nexaflow.Features.Common;
using Nexaflow.Features.Svg.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Features.Svg.Views;

/// <summary>
/// Draws an <see cref="SvgViewModel"/>: the artwork on the shared pan/zoom surface. What it holds here is what only a view knows — when
/// the page is first shown, so the file is read then; the overview drawn from the artwork once it arrives; the toolbar's Reset view, which
/// fits the surface; and the zoom keys. Made once for its page and kept until the page closes, when it lets the page's artwork go.
/// </summary>
[ViewFor(typeof(SvgViewModel))]
public partial class SvgView : UserControl, IKeyboardHandler, IDisposable
{
    /// <summary>One press of a zoom key — the surface's own chip step.</summary>
    private const double KeyStep = 1.25;

    private SvgViewModel? _page;

    public SvgView() => InitializeComponent();

    public SvgView(SvgViewModel page) : this() => DataContext = page;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_page is not null) _page.PropertyChanged -= OnPageChanged;
        _page = DataContext as SvgViewModel;
        if (_page is not null) _page.PropertyChanged += OnPageChanged;

        ShowOverview();
        if (IsLoaded) _ = _page?.EnsureLoadedAsync();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        _ = _page?.EnsureLoadedAsync();
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SvgViewModel.Artwork)) ShowOverview();
    }

    private void ShowOverview() =>
        Surface.Overview = _page?.Artwork is { IsEmpty: false } art ? new ArtworkOverview(new SvgArtworkImage(art)) : null;

    private void ResetView_Click(object? sender, RoutedEventArgs e) => Surface.FitToContent();

    // ── IKeyboardHandler ─────────────────────────────────────────────────
    // The shell hands the active page its keys from the window. Ctrl with + and − zooms about the middle; Ctrl+0 fits, as Reset view does.

    public bool CanProcessKey(ConsoleKey key, KeyModifiers modifiers)
        => modifiers == KeyModifiers.Control
        && key is ConsoleKey.Add or ConsoleKey.Subtract or ConsoleKey.OemPlus or ConsoleKey.OemMinus or ConsoleKey.D0 or ConsoleKey.NumPad0;

    public bool ProcessKey(ConsoleKey key, KeyModifiers modifiers)
    {
        if (!CanProcessKey(key, modifiers)) return false;

        switch (key)
        {
            case ConsoleKey.Add or ConsoleKey.OemPlus:       Surface.ZoomBy(KeyStep);     break;
            case ConsoleKey.Subtract or ConsoleKey.OemMinus: Surface.ZoomBy(1 / KeyStep); break;
            default:                                         Surface.FitToContent();      break;
        }
        return true;
    }

    // ── Lifetime ─────────────────────────────────────────────────────────

    /// <summary>The page closed: the artwork goes once the last frame drawing it is done.</summary>
    public void Dispose()
    {
        if (_page is null) return;
        _page.PropertyChanged -= OnPageChanged;
        Surface.Overview = null;
        _page.Dispose();
        _page = null;
    }
}
