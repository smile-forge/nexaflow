using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Icons;
using Nexaflow.IO.Common.Shell;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// Draws an icon that may be a picture in a Windows file's resources: <see cref="Resource"/> when it names one the shell
/// can draw, otherwise <see cref="Icon"/>'s glyph. The glyph shows at once and until the picture arrives — at once when
/// that picture has been drawn before, else when the shared shell worker reaches it — so nothing waits on the disk, and
/// a control that is never drawn never asks.
/// <para>
/// Sized and tinted like <see cref="IconGlyph"/>, by <c>FontSize</c> and <c>Foreground</c>: the picture is
/// <c>FontSize</c> wide, and the control takes the glyph's room whichever it shows, so a picture arriving never moves
/// the layout.
/// </para>
/// </summary>
public sealed class ResourceIcon : Control
{
    public static readonly StyledProperty<IconRef> IconProperty = AvaloniaProperty.Register<ResourceIcon, IconRef>(nameof(Icon));

    public static readonly StyledProperty<ShellIconRef?> ResourceProperty = AvaloniaProperty.Register<ResourceIcon, ShellIconRef?>(nameof(Resource));

    public static readonly StyledProperty<double> FontSizeProperty = TextElement.FontSizeProperty.AddOwner<ResourceIcon>();

    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<ResourceIcon>();

    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<ResourceIcon>();

    static ResourceIcon()
    {
        AffectsRender<ResourceIcon>(IconProperty, ResourceProperty, FontSizeProperty, FontFamilyProperty, ForegroundProperty);
        AffectsMeasure<ResourceIcon>(IconProperty, FontSizeProperty, FontFamilyProperty);
    }

    /// <summary>The glyph shown until the picture arrives, if it never does, and when there is no picture to draw.</summary>
    public IconRef Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }

    /// <summary>The picture to draw instead of the glyph, or null for the glyph alone.</summary>
    public ShellIconRef? Resource { get => GetValue(ResourceProperty); set => SetValue(ResourceProperty, value); }

    /// <summary>The glyph's size, and the picture's edge, in device-independent units.</summary>
    public double FontSize { get => GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }

    /// <summary>The family an emoji glyph is drawn in; a Fluent glyph is always drawn in the bundled font.</summary>
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    private readonly ShellIconRequest _request;

    public ResourceIcon()
    {
        _request = new ShellIconRequest(this);
        // A picture drawn for one scaling shown on a monitor finer than it.
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ResourceProperty || change.Property == FontSizeProperty) _request.Forget();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var glyph = Glyph();
        return new Size(Math.Max(glyph.WidthIncludingTrailingWhitespace, FontSize), Math.Max(glyph.Height, FontSize));
    }

    public override void Render(DrawingContext context)
    {
        // Asked here rather than on each property change: a recycled control changes several at once and asks only once.
        if (_request.IsStale) Ask();

        var bounds = Bounds.Size;
        if (_request.Icon is { } picture)
        {
            double size = FontSize;
            context.DrawImage(picture, new Rect((bounds.Width - size) / 2, (bounds.Height - size) / 2, size, size));
            return;
        }

        var glyph = Glyph();
        context.DrawText(glyph, new Point((bounds.Width - glyph.WidthIncludingTrailingWhitespace) / 2, (bounds.Height - glyph.Height) / 2));
    }

    private void Ask()
    {
        if (Resource is not { } resource)
        {
            _request.Ask(null);
            return;
        }

        int pixels = (int)Math.Ceiling(FontSize * _request.Scaling);
        _request.Ask(arrived => ShellResourceIcons.Shared.Request(resource, pixels, DispatcherAnswerThread.For(Dispatcher), arrived));
    }

    private FormattedText Glyph() => new(
        IconCatalog.GlyphFor(Icon), CultureInfo.CurrentUICulture, FlowDirection,
        new Typeface(IconFonts.FontFor(Icon) ?? FontFamily), FontSize, Foreground);
}
