using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Nexaflow.Features.Solver.Palette;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Features.Solver.Views;

/// <summary>
/// A one-ring navigator: eight tiles packed around a central octagon that steps back up.
/// <para>
/// It fills a rectangle rather than inscribing a circle in one, because the panel it lives in is a rectangle and a circle throws
/// away the four corners — which in a band this short is most of the room a label had. The nine regions are a rectangle cut by an
/// octagon: four corner pentagons, four edge bars, and the centre. Every region is a straight-edged box you can write a whole word
/// in.
/// </para>
/// <para>
/// The proportions are not eyeballed. <see cref="Inset"/> is what makes the nine areas as near equal as the shape allows: exact
/// equality forces the mitre to zero (a plain 3×3 grid), so the cut is fixed at a size that reads, and the inset then minimises the
/// largest ratio between any two regions — about 1.5, against the 3:1 the obvious proportions give.
/// </para>
/// <para>
/// Each region is a real button (<see cref="OctagonRegion"/>) cut to its shape, so pressing, hovering, its tooltip and its place in
/// the automation tree — <c>{AutomationId}_Tile{n}</c> clockwise from the top, and <c>{AutomationId}_Centre</c> — are the
/// button's own. The ring is always drawn whole: a level with fewer than eight positions leaves the spare ones empty rather than
/// drawing eight-sevenths-sized tiles, so the shape never moves as you navigate. A tile keeps the same <c>Swatch.*</c> colour at the
/// same position on every level, which is what lets the ring be read by position once you know it.
/// </para>
/// </summary>
public sealed class OctagonNavigator : Control
{
    /// <summary>The positions to draw, clockwise from the top. Eight or fewer; more are ignored, and a gap draws nothing.</summary>
    public static readonly StyledProperty<IReadOnlyList<PaletteTile>?> TilesProperty =
        AvaloniaProperty.Register<OctagonNavigator, IReadOnlyList<PaletteTile>?>(nameof(Tiles));

    /// <summary>What the centre reads — where you are now.</summary>
    public static readonly StyledProperty<string> CentreLabelProperty =
        AvaloniaProperty.Register<OctagonNavigator, string>(nameof(CentreLabel), string.Empty);

    /// <summary>Whether the centre can step back up; it is not pressable, and has no arrow, when it cannot.</summary>
    public static readonly StyledProperty<bool> CanGoUpProperty =
        AvaloniaProperty.Register<OctagonNavigator, bool>(nameof(CanGoUp));

    /// <summary>Run with a tile's <see cref="PaletteTile.Id"/> when the tile is pressed.</summary>
    public static readonly StyledProperty<ICommand?> TileCommandProperty =
        AvaloniaProperty.Register<OctagonNavigator, ICommand?>(nameof(TileCommand));

    /// <summary>Run when the centre is pressed — step back up.</summary>
    public static readonly StyledProperty<ICommand?> CentreCommandProperty =
        AvaloniaProperty.Register<OctagonNavigator, ICommand?>(nameof(CentreCommand));

    /// <summary>Line colour between regions — normally the panel behind, so they read as separate.</summary>
    public static readonly StyledProperty<IBrush?> StrokeBrushProperty =
        AvaloniaProperty.Register<OctagonNavigator, IBrush?>(nameof(StrokeBrush));

    /// <summary>Fill for the centre.</summary>
    public static readonly StyledProperty<IBrush?> CentreFillProperty =
        AvaloniaProperty.Register<OctagonNavigator, IBrush?>(nameof(CentreFill));

    /// <summary>Text colour for the centre.</summary>
    public static readonly StyledProperty<IBrush?> CentreForegroundProperty =
        AvaloniaProperty.Register<OctagonNavigator, IBrush?>(nameof(CentreForeground));

    /// <summary>How many tiles the ring holds. The tree is authored to this.</summary>
    public const int MaxNodes = 8;

    /// <summary>
    /// Where the outer cuts sit, as a fraction of width and of height. See the class remarks: this is the inset that evens out the
    /// nine areas once the mitre is fixed at <see cref="BevelRatio"/>.
    /// </summary>
    private const double Inset = 0.365;

    /// <summary>
    /// The corner cut, as a fraction of the geometric mean of width and height — which is what makes it the same number of pixels
    /// across as down, so it reads as a mitre rather than as a line that has slipped.
    /// </summary>
    private const double BevelRatio = 0.05;

    /// <summary>Type size for a region that opens a level, and for the centre — a word, read left to right.</summary>
    private const double CategorySize = 11;

    /// <summary>Type size for a tile that types a symbol — a glyph, read as a shape.</summary>
    private const double SymbolSize = 17;

    /// <summary>Each position's colour from the shell's categorical bank, so the ring re-tints with the theme.</summary>
    private static readonly string[] Swatches =
    [
        "Swatch.Purple", "Swatch.Blue", "Swatch.Green", "Swatch.Cyan",
        "Swatch.Amber", "Swatch.Orange", "Swatch.Teal", "Swatch.Pink",
    ];

    private readonly OctagonRegion _centre = new() { LabelSize = CategorySize };
    private readonly OctagonRegion[] _tiles = new OctagonRegion[MaxNodes];

    /// <summary>A navigator with its nine regions made and empty.</summary>
    public OctagonNavigator()
    {
        for (var i = 0; i < MaxNodes; i++)
        {
            var tile = _tiles[i] = new OctagonRegion { IsVisible = false };
            tile.SetResourceReference(TemplatedControl.BackgroundProperty, Swatches[i]);
            Adopt(tile);
        }

        Adopt(_centre);
        NameRegions();
        ShowCentre();
    }

    /// <inheritdoc cref="TilesProperty"/>
    public IReadOnlyList<PaletteTile>? Tiles
    {
        get => GetValue(TilesProperty);
        set => SetValue(TilesProperty, value);
    }

    /// <inheritdoc cref="CentreLabelProperty"/>
    public string CentreLabel
    {
        get => GetValue(CentreLabelProperty);
        set => SetValue(CentreLabelProperty, value);
    }

    /// <inheritdoc cref="CanGoUpProperty"/>
    public bool CanGoUp
    {
        get => GetValue(CanGoUpProperty);
        set => SetValue(CanGoUpProperty, value);
    }

    /// <inheritdoc cref="TileCommandProperty"/>
    public ICommand? TileCommand
    {
        get => GetValue(TileCommandProperty);
        set => SetValue(TileCommandProperty, value);
    }

    /// <inheritdoc cref="CentreCommandProperty"/>
    public ICommand? CentreCommand
    {
        get => GetValue(CentreCommandProperty);
        set => SetValue(CentreCommandProperty, value);
    }

    /// <inheritdoc cref="StrokeBrushProperty"/>
    public IBrush? StrokeBrush
    {
        get => GetValue(StrokeBrushProperty);
        set => SetValue(StrokeBrushProperty, value);
    }

    /// <inheritdoc cref="CentreFillProperty"/>
    public IBrush? CentreFill
    {
        get => GetValue(CentreFillProperty);
        set => SetValue(CentreFillProperty, value);
    }

    /// <inheritdoc cref="CentreForegroundProperty"/>
    public IBrush? CentreForeground
    {
        get => GetValue(CentreForegroundProperty);
        set => SetValue(CentreForegroundProperty, value);
    }

    /// <summary>The centre region — for a test that presses it as a reader would.</summary>
    internal OctagonRegion CentreRegion => _centre;

    /// <summary>The tile at <paramref name="index"/>, clockwise from the top.</summary>
    internal OctagonRegion TileRegion(int index) => _tiles[index];

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == TilesProperty || change.Property == TileCommandProperty) PlaceTiles();
        else if (change.Property == CentreLabelProperty || change.Property == CanGoUpProperty || change.Property == CentreCommandProperty
                 || change.Property == CentreFillProperty || change.Property == CentreForegroundProperty) ShowCentre();
        else if (change.Property == StrokeBrushProperty)
        {
            _centre.Stroke = StrokeBrush;
            foreach (var tile in _tiles) tile.Stroke = StrokeBrush;
        }
        else if (change.Property == AutomationProperties.AutomationIdProperty) NameRegions();
    }

    /// <summary>Fills whatever it is given: its width is its host's to set, and its height is whatever the band leaves.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var region in Regions()) region.Measure(availableSize);
        return default;
    }

    /// <summary>Cuts the rectangle into its nine regions and puts each region's button over its own.</summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var (w, h) = (finalSize.Width, finalSize.Height);
        var a = w * Inset;
        var b = h * Inset;

        // One mitre length in pixels, applied to both axes so the cut comes out at 45 degrees. Capped at a third of the smaller
        // inset, or a very flat control would bevel the octagon away.
        var d = Math.Min(BevelRatio * Math.Sqrt(w * h), Math.Min(a, b) / 3);
        var (l, t) = (a - d, b - d);

        _centre.Cut(new Point(a, t), new Point(w - a, t), new Point(w - l, b), new Point(w - l, h - b),
                    new Point(w - a, h - t), new Point(a, h - t), new Point(l, h - b), new Point(l, b));

        // Clockwise from the top: 0 top, 1 top-right, 2 right, 3 bottom-right, 4 bottom, 5 bottom-left, 6 left, 7 top-left. Edge
        // tiles are rectangles; corner tiles are pentagons whose inner corner is the octagon's mitre.
        _tiles[0].Cut(new Point(a, 0), new Point(w - a, 0), new Point(w - a, t), new Point(a, t));
        _tiles[1].Cut(new Point(w - a, 0), new Point(w, 0), new Point(w, b), new Point(w - l, b), new Point(w - a, t));
        _tiles[2].Cut(new Point(w - l, b), new Point(w, b), new Point(w, h - b), new Point(w - l, h - b));
        _tiles[3].Cut(new Point(w - l, h - b), new Point(w, h - b), new Point(w, h), new Point(w - a, h), new Point(w - a, h - t));
        _tiles[4].Cut(new Point(a, h - t), new Point(w - a, h - t), new Point(w - a, h), new Point(a, h));
        _tiles[5].Cut(new Point(0, h - b), new Point(l, h - b), new Point(a, h - t), new Point(a, h), new Point(0, h));
        _tiles[6].Cut(new Point(0, b), new Point(l, b), new Point(l, h - b), new Point(0, h - b));
        _tiles[7].Cut(new Point(0, 0), new Point(a, 0), new Point(a, t), new Point(l, b), new Point(0, b));

        return finalSize;
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new OctagonNavigatorAutomationPeer(this);

    private void Adopt(OctagonRegion region)
    {
        LogicalChildren.Add(region);
        VisualChildren.Add(region);
    }

    private IEnumerable<OctagonRegion> Regions() => _tiles.Append(_centre);

    /// <summary>Puts each position of <see cref="Tiles"/> on its tile; a gap, or a position past the list, leaves its tile hidden.</summary>
    private void PlaceTiles()
    {
        var tiles = Tiles;
        for (var i = 0; i < MaxNodes; i++)
        {
            var region = _tiles[i];
            if (tiles is null || i >= tiles.Count || tiles[i].IsGap)
            {
                region.IsVisible = false;
                continue;
            }

            var tile = tiles[i];
            region.Label = tile.Label;
            region.LabelSize = tile.Opens ? CategorySize : SymbolSize;
            region.Command = TileCommand;
            region.CommandParameter = tile.Id;
            ToolTip.SetTip(region, string.IsNullOrEmpty(tile.Tooltip) ? null : tile.Tooltip);
            AutomationProperties.SetName(region, tile.Label);
            AutomationProperties.SetHelpText(region, tile.Tooltip);

            // Whether pressing it opens a ring or types a symbol — what a screen reader says, and what a journey walks by.
            AutomationProperties.SetItemType(region, tile.Opens ? "Group" : "Symbol");
            region.IsVisible = true;
        }
    }

    /// <summary>The centre reads where you are, with an arrow while it can step back out.</summary>
    private void ShowCentre()
    {
        _centre.Label = CanGoUp ? "▲ " + CentreLabel : CentreLabel;
        _centre.Background = CentreFill;
        _centre.LabelBrush = CentreForeground;
        _centre.Command = CentreCommand;
        _centre.IsEnabled = CanGoUp;
        AutomationProperties.SetName(_centre, CentreLabel);
    }

    /// <summary>Names each region after the navigator, so a journey reaches a tile by its position.</summary>
    private void NameRegions()
    {
        var id = AutomationProperties.GetAutomationId(this) is { Length: > 0 } own ? own : nameof(OctagonNavigator);
        AutomationProperties.SetAutomationId(_centre, id + "_Centre");
        for (var i = 0; i < MaxNodes; i++) AutomationProperties.SetAutomationId(_tiles[i], $"{id}_Tile{i}");
    }

    /// <summary>The navigator as UI Automation reads it: a group of the regions it shows.</summary>
    private sealed class OctagonNavigatorAutomationPeer(OctagonNavigator owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

        protected override string GetClassNameCore() => nameof(OctagonNavigator);
    }
}
