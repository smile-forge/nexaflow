using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Interactivity;
using Avalonia.Media;
using Nexaflow.Icons;
using Nexaflow.Localization;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// A cloud file's sync status in a list row, as Explorer's Status column draws it: a mark for where the file stands (only
/// online, here, kept here, syncing, in error…) and a second when it is shared, named in full by its tooltip. What the
/// folder's listing said shows at once; the sync provider's own word — which alone knows of errors, transfers and sharing —
/// replaces it once read, for the rows on screen only. A recycled row asks afresh and is never handed its old row's answer.
/// It asks where its window says (<see cref="ShellPictures"/>), and with nowhere to ask shows what the listing said.
/// </summary>
public sealed class CloudStatusIcon : Control
{
    public static readonly StyledProperty<string> PathProperty = AvaloniaProperty.Register<CloudStatusIcon, string>(nameof(Path), string.Empty);

    public static readonly StyledProperty<CloudFileState> ListedProperty = AvaloniaProperty.Register<CloudStatusIcon, CloudFileState>(nameof(Listed), CloudFileState.None);

    public static readonly StyledProperty<long> RevisionProperty = AvaloniaProperty.Register<CloudStatusIcon, long>(nameof(Revision));

    public static readonly StyledProperty<double> GlyphSizeProperty = AvaloniaProperty.Register<CloudStatusIcon, double>(nameof(GlyphSize), 14.0);

    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<CloudStatusIcon>();

    static CloudStatusIcon()
    {
        AffectsRender<CloudStatusIcon>(PathProperty, ListedProperty, RevisionProperty, GlyphSizeProperty, ForegroundProperty);
        AffectsRender<CloudStatusIcon>(ShellPictures.CloudStatusesProperty);
        AffectsMeasure<CloudStatusIcon>(GlyphSizeProperty);
    }

    /// <summary>The row's path on disk.</summary>
    public string Path { get => GetValue(PathProperty); set => SetValue(PathProperty, value); }

    /// <summary>What the folder's listing said of the row — shown until, and unless, its provider says more.</summary>
    public CloudFileState Listed { get => GetValue(ListedProperty); set => SetValue(ListedProperty, value); }

    /// <summary>Moved on by the row's list when the shell says the file changed, so its provider is asked again.</summary>
    public long Revision { get => GetValue(RevisionProperty); set => SetValue(RevisionProperty, value); }

    /// <summary>Each mark's edge, in device-independent units.</summary>
    public double GlyphSize { get => GetValue(GlyphSizeProperty); set => SetValue(GlyphSizeProperty, value); }

    /// <summary>The colour of a mark whose theme token is missing.</summary>
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    /// <summary>The marks are Segoe's icon glyphs — Fluent on Windows 11, MDL2 (the same code points) before it.</summary>
    private static readonly Typeface MarkFace = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"));

    /// <summary>Each state's mark, the theme token it is drawn in, and the string that names it.</summary>
    private static readonly Dictionary<CloudFileState, Mark> StateMarks = new()
    {
        [CloudFileState.OnlineOnly]      = new("", "AccentBrush",    "Icons.CloudStatus.OnlineOnly"),
        [CloudFileState.Available]       = new("", "SuccessBrush",   "Icons.CloudStatus.Available"),
        [CloudFileState.AlwaysAvailable] = new("", "SuccessBrush",   "Icons.CloudStatus.AlwaysAvailable"),
        [CloudFileState.SyncPending]     = new("", "AccentBrush",    "Icons.CloudStatus.SyncPending"),
        [CloudFileState.PendingUpload]   = new("", "AccentBrush",    "Icons.CloudStatus.PendingUpload"),
        [CloudFileState.PendingDownload] = new("", "AccentBrush",    "Icons.CloudStatus.PendingDownload"),
        [CloudFileState.Transferring]    = new("", "AccentBrush",    "Icons.CloudStatus.Transferring"),
        [CloudFileState.Error]           = new("", "DangerBrush",    "Icons.CloudStatus.Error"),
        [CloudFileState.Warning]         = new("", "WarningBrush",   "Icons.CloudStatus.Warning"),
        [CloudFileState.Excluded]        = new("", "TextMutedBrush", "Icons.CloudStatus.Excluded"),
    };

    private static readonly Dictionary<CloudSharing, Mark> SharingMarks = new()
    {
        [CloudSharing.Shared] = new("", "TextMutedBrush", "Icons.CloudStatus.Shared"),
        [CloudSharing.Public] = new("", "TextMutedBrush", "Icons.CloudStatus.Public"),
    };

    private CloudFileStatus? _status;
    private IDisposable? _pending;
    private bool _stale = true;

    public CloudStatusIcon()
    {
        // Named when it is about to be shown, from what is drawn then; a row with nothing drawn shows no tooltip.
        ToolTip.SetTip(this, string.Empty);
        ToolTip.AddToolTipOpeningHandler(this, Naming);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PathProperty || change.Property == ListedProperty || change.Property == RevisionProperty
            || change.Property == ShellPictures.CloudStatusesProperty)
            Forget();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_stale) InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_pending is not null) Forget();
    }

    protected override Size MeasureOverride(Size availableSize) => new(GlyphSize * 2 + 2, GlyphSize);

    public override void Render(DrawingContext context)
    {
        // Asked here rather than on each property change: a recycled row changes several at once and asks only once,
        // and a row that is never drawn never asks.
        if (_stale) Ask();

        var (state, sharing) = Shown();
        double x = 0;
        if (StateMarks.TryGetValue(state, out var mark)) x += Draw(context, mark, x);
        if (SharingMarks.TryGetValue(sharing, out var shared)) Draw(context, shared, x);
    }

    private void Naming(object? sender, CancelRoutedEventArgs e)
    {
        var (state, sharing) = Shown();
        var named = new List<string>(2);
        if (StateMarks.TryGetValue(state, out var mark)) named.Add(Str.Get(mark.Name));
        if (SharingMarks.TryGetValue(sharing, out var shared)) named.Add(Str.Get(shared.Name));

        if (named.Count == 0) e.Cancel = true;
        else ToolTip.SetTip(this, string.Join(" · ", named));
    }

    /// <summary>What is drawn: the provider's word where it has one, the listing's otherwise.</summary>
    private (CloudFileState State, CloudSharing Sharing) Shown() =>
        _status is { State: not CloudFileState.None } status
            ? (status.State, status.Sharing)
            : (Listed, _status?.Sharing ?? CloudSharing.None);

    private double Draw(DrawingContext context, Mark mark, double x)
    {
        double size = GlyphSize;
        var brush = this.TryFindResource(mark.Brush, ActualThemeVariant, out var found) && found is IBrush token ? token : Foreground;
        var glyph = new FormattedText(mark.Glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, MarkFace, size, brush);
        context.DrawText(glyph, new Point(x + (size - glyph.Width) / 2, (Bounds.Height - glyph.Height) / 2));
        return size + 2;
    }

    private void Ask()
    {
        _stale  = false;
        _status = null;
        if (string.IsNullOrEmpty(Path) || ShellPictures.GetCloudStatuses(this) is not { } statuses) return;

        var lookup = statuses.Request(new CloudStatusQuery(Path, Listed, Revision), DispatcherAnswerThread.For(Dispatcher), Arrived);
        _status  = lookup.Status;
        _pending = lookup.Pending;
    }

    private void Arrived(CloudFileStatus status)
    {
        _pending = null;
        _status  = status;
        InvalidateVisual();
    }

    /// <summary>Stops waiting for the answer asked for, and asks afresh on the next drawing.</summary>
    private void Forget()
    {
        _pending?.Dispose();
        _pending = null;
        _stale   = true;
    }

    private sealed record Mark(string Glyph, string Brush, string Name);
}
