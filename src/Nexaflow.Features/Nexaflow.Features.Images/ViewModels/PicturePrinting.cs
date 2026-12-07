using System.ComponentModel;
using System.IO;

using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Features.Images.Editing.Screen;
using Nexaflow.Features.Images.Services.Printing;
using Nexaflow.Localization;
using Nexaflow.Markdown.Layout.Printing;
using SkiaSharp;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// Print: the picture shown — a photo as edited, or a layered picture's composite — laid on paper as set here (fit, fill,
/// actual size or a width; which way up; margins; centred) and rendered at full size for the printer's resolution. Offered while
/// there is something to print.
/// </summary>
public sealed partial class PicturePrinting : ObservableObject
{
    private readonly PictureStage _stage;
    private readonly ImageEditingServices _editing;
    private readonly IShellServices? _shell;
    private readonly IPrinting? _printing;

    /// <param name="printing">The platform's printer; none where the page is made without one, when there is nothing to print with.</param>
    internal PicturePrinting(PictureStage stage, ImageEditingServices editing, IShellServices? shell, IPrinting? printing)
    {
        _stage    = stage;
        _editing  = editing;
        _shell    = shell;
        _printing = printing;
        stage.PropertyChanged += OnStageChanged;
    }

    private void OnStageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PictureStage.CurrentSession) or nameof(PictureStage.CurrentDocument)
                           or nameof(PictureStage.Canvas) or nameof(PictureStage.CurrentImage))
        {
            OnPropertyChanged(nameof(CanPrint));
            OnPropertyChanged(nameof(ActualNote));
            OpenCommand.NotifyCanExecuteChanged();
            if (!CanPrint) IsOpen = false;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SetsWidth), nameof(IsActual))]
    private PrintSize _size = PrintSize.Fit;

    public bool SetsWidth => Size == PrintSize.Width;

    public bool IsActual => Size == PrintSize.Actual;

    /// <summary>The printed width, with <see cref="PrintSize.Width"/>.</summary>
    [ObservableProperty] private double _widthMillimetres = 150;

    [ObservableProperty] private PrintOrientation _orientation = PrintOrientation.Auto;

    [ObservableProperty] private double _marginMillimetres = 10;

    [ObservableProperty] private bool _centre = true;

    /// <summary>The print options are open.</summary>
    [ObservableProperty] private bool _isOpen;

    /// <summary>Something is shown to print: a photo decoded, or a layered picture.</summary>
    public bool CanPrint => _stage.CurrentDocument is not null || _stage.CurrentSession?.Proxy is not null;

    /// <summary>Opens the print options, or closes them.</summary>
    [RelayCommand(CanExecute = nameof(CanPrint))]
    private void Open() => IsOpen = !IsOpen;

    [RelayCommand]
    private void Close() => IsOpen = false;

    internal PrintOptions Options => new(Size, WidthMillimetres, Orientation, MarginMillimetres, Centre);

    /// <summary>The picture's resolution: a layered picture's own; a photo's, at the resolution pictures are taken to have.</summary>
    internal double Dpi => _stage.CurrentDocument?.Picture.Dpi ?? LayeredPicture.DefaultDpi;

    /// <summary>What actual size means for this picture.</summary>
    public string ActualNote => Str.Format("Images.Print.ActualNote", Dpi);

    /// <summary>The picture's size in pixels, as it prints; null while there is none.</summary>
    internal SKSizeI? PictureSize => _stage.CurrentDocument is { } document
        ? new SKSizeI(document.Picture.Width, document.Picture.Height)
        : _stage.CurrentSession is { } session ? session.OutputSize(session.Recipe) : null;

    /// <summary>Whether the page is turned landscape for this picture.</summary>
    public bool PrintsLandscape => PictureSize is { } size && PicturePrintLayout.Landscape(size, Options);

    /// <summary>What the print job is called: the picture's file name.</summary>
    public string Title => _editing.FileSystem.GetDisplayName(_stage.CurrentDocument?.Path ?? _stage.CurrentSession?.Path ?? string.Empty);

    /// <summary>
    /// The picture through the printer: laid out as set for the sheet the printer is given, and rendered at full size for its resolution.
    /// A picture tool it waits on, the user is told so.
    /// </summary>
    [RelayCommand]
    private async Task PrintAsync()
    {
        IsOpen = false;
        if (_printing is null || PictureSize is not { } size) return;

        var outcome = await _printing.PrintAsync(new PicturePrint(Title, PrintsLandscape, size, Dpi, Options, RenderAsync), CancellationToken.None);
        switch (outcome)
        {
            case { End: PrintEnd.NothingToPrint }:
                _shell?.ShowNotification(Str.Get("Images.Print.WaitForTools"));
                break;
            case { End: PrintEnd.Failed, Why: { } why }:
                Failed(why);
                break;
        }
    }

    // The picture at full size, through the same path a save takes; null where a picture tool it needs has not made its part yet.
    private async Task<SKImage?> RenderAsync()
    {
        if (_stage.CurrentDocument is { } document)
        {
            using var renderer = await document.RendererForAsync(document.Picture);
            return renderer?.Composite(1);
        }
        if (_stage.CurrentSession is not { } session || !session.Made.Serves(session.Recipe)) return null;
        return await _editing.Exporter.RenderAsync(session.Path, session.Recipe, session.Made);
    }

    /// <summary>A print that failed, told to the user.</summary>
    internal void Failed(string reason) => _shell?.ShowError(Str.Format("Images.Print.FailedFormat", Title, reason));
}
