using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Nexaflow.Features.Code.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Code.Views;

/// <summary>
/// Draws a <see cref="CodeViewModel"/>: the As Code page. Thin: the surface draws the view-model's document through the view-model's editor,
/// and the map's links are the page's to follow. What it holds here is only what the controls cannot bind — the copy and paste written as
/// IO.Documents writes and reads them, Ctrl+wheel zooming the text rather than scrolling it, and the map's column: as wide as it was dragged
/// while the map is open, kept through a collapse, and only as wide as the tab that brings it back while it is collapsed.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes: the file is read the first time it is shown,
/// and the view-model let go of when the shell lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(CodeViewModel))]
public partial class CodeView : UserControl, IDisposable
{
    /// <summary>The map's width until it is dragged.</summary>
    private const double MapWidth = 380;

    private CodeViewModel? _model;

    /// <summary>How wide the map stands while open — as dragged, kept while it is collapsed.</summary>
    private double _mapWidth = MapWidth;

    public CodeView()
    {
        InitializeComponent();

        // Copying and pasting in this page's text, as IO.Documents writes a copy and reads a paste.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
        NexaTextSurface.AddPastingHandler(this, (_, e) => e.Pasted = ContentClipboard.ReadAsync(ClipboardRouter.ClipboardFor(this)));

        Surface.AddHandler(PointerWheelChangedEvent, OnSurfaceWheel, RoutingStrategies.Tunnel);
        Map.LinkNavigate += OnMapLink;
        Loaded += (_, _) => _ = _model?.EnsureLoadedAsync();
    }

    public CodeView(CodeViewModel model) : this() => DataContext = model;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_model is not null) _model.PropertyChanged -= OnModelChanged;

        _model = DataContext as CodeViewModel;
        FitMap();
        if (_model is null) return;

        _model.PropertyChanged += OnModelChanged;
        if (IsLoaded) _ = _model.EnsureLoadedAsync();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CodeViewModel.PanelVisible)) FitMap();
    }

    /// <summary>The map's column: the width the map was left at while it is open; sized to the reopen tab, or to nothing, while it is not.</summary>
    private void FitMap()
    {
        var column = Columns.ColumnDefinitions[2];

        if (_model?.PanelVisible == true)
        {
            column.Width = new GridLength(_mapWidth);
            return;
        }

        // The width it was dragged to, kept for when it opens again.
        if (column.Width.IsAbsolute && column.Width.Value > 1) _mapWidth = column.Width.Value;
        column.Width = GridLength.Auto;
    }

    /// <summary>A link in the map was followed: the page goes there — into this file, or another opened As Code.</summary>
    private void OnMapLink(object? sender, ContentLinkEventArgs e)
    {
        if (_model is not null) e.Handled = _model.FollowMapLink(e.Url);
    }

    /// <summary>Ctrl+wheel zooms the text rather than scrolling it.</summary>
    private void OnSurfaceWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_model is not null) e.Handled = _model.Zoom.TryWheel(e);
    }

    /// <summary>The page closed: the view-model lets go of the file, its watch and its search.</summary>
    public void Dispose()
    {
        Map.LinkNavigate -= OnMapLink;
        if (_model is null) return;

        _model.PropertyChanged -= OnModelChanged;
        _model.Dispose();
        _model = null;
    }
}
