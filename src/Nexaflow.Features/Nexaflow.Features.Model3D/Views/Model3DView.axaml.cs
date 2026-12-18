using System.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Nexaflow.Features.Common;
using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.Features.Model3D.Models;
using Nexaflow.Features.Model3D.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Features.Model3D.Views;

/// <summary>
/// Draws a <see cref="Model3DViewModel"/>: its scene on the stage, through its camera. What it holds here is what only a view knows.
/// That is the theme's swatch colours the untinted materials are told apart by, read before the file is; when the page is first shown,
/// so the file is read then; the stage's picture, lent to the page for the assistant and the context preview; and the zoom keys. Made
/// once for its page and kept until the page closes.
/// </summary>
[ViewFor(typeof(Model3DViewModel))]
public partial class Model3DView : UserControl, IKeyboardHandler, IDisposable
{
    /// <summary>One press of a zoom key.</summary>
    private const double KeyZoom = 1.25;

    /// <summary>The theme's categorical bank, in the order untinted materials take it.</summary>
    private static readonly string[] SwatchKeys =
    [
        "Swatch.Blue", "Swatch.Orange", "Swatch.Green", "Swatch.Purple", "Swatch.Pink", "Swatch.Cyan",
        "Swatch.Amber", "Swatch.Teal", "Swatch.Lime", "Swatch.Red", "Swatch.Yellow", "Swatch.Slate",
    ];

    private Model3DViewModel? _page;

    public Model3DView() => InitializeComponent();

    public Model3DView(Model3DViewModel page) : this() => DataContext = page;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_page is not null) _page.CaptureViewportPngAsync = null;
        _page = DataContext as Model3DViewModel;
        if (_page is null) return;

        _page.CaptureViewportPngAsync = Stage.CaptureAsync;
        if (IsLoaded) _ = ShowAsync(_page);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_page is not null) _ = ShowAsync(_page);
    }

    /// <summary>Reads the file the first time the page is shown, then keeps a picture of the model as it was first framed.</summary>
    private async Task ShowAsync(Model3DViewModel page)
    {
        if (page.IsLoaded) return;
        page.CategoricalPalette = SwatchPalette();
        await page.EnsureLoadedAsync();
        await page.TakeSnapshotAsync(CancellationToken.None);
    }

    /// <summary>The theme's categorical <c>Swatch.*</c> bank, for tinting uncoloured materials; the literal set if the theme has none.</summary>
    private IReadOnlyList<SceneColour> SwatchPalette()
    {
        var colours = new List<SceneColour>(SwatchKeys.Length);
        foreach (var key in SwatchKeys)
        {
            if (!this.TryFindResource(key, ActualThemeVariant, out var found)) continue;
            switch (found)
            {
                case ISolidColorBrush brush: colours.Add(new SceneColour(brush.Color.R, brush.Color.G, brush.Color.B)); break;
                case Color colour:           colours.Add(new SceneColour(colour.R, colour.G, colour.B)); break;
            }
        }
        return colours.Count > 0 ? colours : CategoricalPalette.Fallback;
    }

    // ── IKeyboardHandler ─────────────────────────────────────────────────
    // The shell hands the active page its keys from the window. Ctrl with + and − zooms; Ctrl+0 glides home, as Reset view does.

    public bool CanProcessKey(ConsoleKey key, KeyModifiers modifiers)
        => modifiers == KeyModifiers.Control
        && key is ConsoleKey.Add or ConsoleKey.Subtract or ConsoleKey.OemPlus or ConsoleKey.OemMinus or ConsoleKey.D0 or ConsoleKey.NumPad0
        && _page is { Camera.HasHome: true };

    public bool ProcessKey(ConsoleKey key, KeyModifiers modifiers)
    {
        if (!CanProcessKey(key, modifiers)) return false;

        var camera = _page!.Camera;
        switch (key)
        {
            case ConsoleKey.Add or ConsoleKey.OemPlus:       camera.Zoom(KeyZoom);     break;
            case ConsoleKey.Subtract or ConsoleKey.OemMinus: camera.Zoom(1 / KeyZoom); break;
            default:                                         camera.GlideHome();       break;
        }
        return true;
    }

    // ── Lifetime ─────────────────────────────────────────────────────────

    /// <summary>The page closed: it stops borrowing this view's stage.</summary>
    public void Dispose()
    {
        if (_page is null) return;
        _page.CaptureViewportPngAsync = null;
        _page = null;
    }
}
