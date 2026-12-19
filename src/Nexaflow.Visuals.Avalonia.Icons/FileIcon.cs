using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Icons;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// A file's or a folder's icon in a list row, as Explorer draws it. The row's glyph shows first; the shell's icon replaces
/// it at once when that kind of file has been drawn before, otherwise as soon as the shared shell worker reaches it — which
/// waits for a scroll to settle and draws the rows on screen first. Only a row that is drawn asks, so a virtualised list
/// asks for what is in view; a recycled row asks again under its new path and is never handed its old path's icon. It asks
/// where its window says (<see cref="ShellPictures"/>), and with nowhere to ask keeps its glyph.
/// </summary>
public sealed class FileIcon : Control
{
    public static readonly StyledProperty<string> PathProperty = AvaloniaProperty.Register<FileIcon, string>(nameof(Path), string.Empty);

    public static readonly StyledProperty<bool> IsFolderProperty = AvaloniaProperty.Register<FileIcon, bool>(nameof(IsFolder));

    public static readonly StyledProperty<bool> NameOnlyProperty = AvaloniaProperty.Register<FileIcon, bool>(nameof(NameOnly));

    public static readonly StyledProperty<DateTime> StampProperty = AvaloniaProperty.Register<FileIcon, DateTime>(nameof(Stamp), DateTime.MinValue);

    public static readonly StyledProperty<double> IconSizeProperty = AvaloniaProperty.Register<FileIcon, double>(nameof(IconSize), 16.0);

    public static readonly StyledProperty<string?> FallbackProperty = AvaloniaProperty.Register<FileIcon, string?>(nameof(Fallback));

    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<FileIcon>();

    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<FileIcon>();

    static FileIcon()
    {
        AffectsRender<FileIcon>(PathProperty, IsFolderProperty, NameOnlyProperty, StampProperty, IconSizeProperty, FallbackProperty,
                                ForegroundProperty, FontFamilyProperty);
        AffectsRender<FileIcon>(ShellPictures.FileIconsProperty);
        AffectsMeasure<FileIcon>(IconSizeProperty);
    }

    /// <summary>The row's path. For a <see cref="NameOnly"/> row, anything ending in its name.</summary>
    public string Path { get => GetValue(PathProperty); set => SetValue(PathProperty, value); }

    public bool IsFolder { get => GetValue(IsFolderProperty); set => SetValue(IsFolderProperty, value); }

    /// <summary>The row is not on disk — an entry inside an archive or a disk image — so it wears its kind's icon, read from its name.</summary>
    public bool NameOnly { get => GetValue(NameOnlyProperty); set => SetValue(NameOnlyProperty, value); }

    /// <summary>The row's last-write time: a file that changed (a program rebuilt) is asked about again.</summary>
    public DateTime Stamp { get => GetValue(StampProperty); set => SetValue(StampProperty, value); }

    /// <summary>The icon's edge in device-independent units.</summary>
    public double IconSize { get => GetValue(IconSizeProperty); set => SetValue(IconSizeProperty, value); }

    /// <summary>The glyph shown until the shell's icon arrives, and if it never does. Unset, a folder's or a document's.</summary>
    public string? Fallback { get => GetValue(FallbackProperty); set => SetValue(FallbackProperty, value); }

    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    private readonly ShellIconRequest _request;

    public FileIcon()
    {
        _request = new ShellIconRequest(this);
        // A large icon drawn small on a monitor finer than the system's.
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PathProperty || change.Property == IsFolderProperty || change.Property == NameOnlyProperty
            || change.Property == StampProperty || change.Property == IconSizeProperty || change.Property == ShellPictures.FileIconsProperty)
            _request.Forget();
    }

    protected override Size MeasureOverride(Size availableSize) => new(IconSize, IconSize);

    public override void Render(DrawingContext context)
    {
        // Asked here rather than on each property change: a recycled row changes several at once and asks only once,
        // and a row that is never drawn never asks.
        if (_request.IsStale) Ask();

        double size = IconSize;
        var bounds = Bounds.Size;
        if (_request.Icon is { } icon)
        {
            context.DrawImage(icon, new Rect((bounds.Width - size) / 2, (bounds.Height - size) / 2, size, size));
            return;
        }

        var glyph = new FormattedText(Fallback ?? (IsFolder ? "📁" : "📄"), CultureInfo.CurrentUICulture, FlowDirection,
                                      new Typeface(FontFamily), size * 0.8, Foreground);
        context.DrawText(glyph, new Point((bounds.Width - glyph.Width) / 2, (bounds.Height - glyph.Height) / 2));
    }

    private void Ask()
    {
        if (string.IsNullOrEmpty(Path) || ShellPictures.GetFileIcons(this) is not { } icons)
        {
            _request.Ask(null);
            return;
        }

        var size  = icons.SizeFor(IconSize * _request.Scaling);
        var query = new FileIconQuery(Path, IsFolder, NameOnly, Stamp.Ticks, size);
        _request.Ask(arrived => icons.Request(query, DispatcherAnswerThread.For(Dispatcher), arrived));
    }
}
