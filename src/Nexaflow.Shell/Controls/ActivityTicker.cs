using System.Collections.ObjectModel;
using System.Collections.Specialized;

using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

using Nexaflow.Localization;
using Nexaflow.Session.Models;

using TaskStatus = Nexaflow.Session.Models.TaskStatus;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The latest background task on one line, faded in on each change. A line wider than the ticker scrolls slowly left, dwells at
/// its end and starts again, so the whole of it can be read.
/// </summary>
public sealed class ActivityTicker : Control
{
    public static readonly StyledProperty<ObservableCollection<BackgroundTask>?> ItemsSourceProperty =
        AvaloniaProperty.Register<ActivityTicker, ObservableCollection<BackgroundTask>?>(nameof(ItemsSource));

    /// <summary>How fast an overflowing line scrolls, in pixels a second.</summary>
    private const double ScrollSpeed = 18;

    /// <summary>How long the line rests at its start and at its end.</summary>
    private static readonly TimeSpan Dwell = TimeSpan.FromSeconds(1.5);

    private static readonly Animation FadeIn = new()
    {
        Duration = TimeSpan.FromMilliseconds(400),
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d) } },
        },
    };

    private readonly TextBlock _label = new() { FontSize = 11 };
    private readonly Canvas _surface = new();
    private readonly TranslateTransform _scroll = new();
    private ObservableCollection<BackgroundTask>? _watched;
    private CancellationTokenSource? _scrolling;
    private IDisposable? _tint;

    public ActivityTicker()
    {
        Tint("TextMutedBrush");
        _label.RenderTransform = _scroll;
        Canvas.SetTop(_label, 2);   // centres the ~14px line in the 18px strip

        // A canvas measures its child at the child's full width, so the whole line renders and the clip and the scroll reveal what
        // lies past the edge.
        _surface.Children.Add(_label);
        LogicalChildren.Add(_surface);
        VisualChildren.Add(_surface);

        Height       = 18;
        ClipToBounds = true;
    }

    public ObservableCollection<BackgroundTask>? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty && IsAttachedToVisualTree()) Watch(ItemsSource);
        else if (change.Property == BoundsProperty) Scroll();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(ItemsSource);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Watch(null);
        StopScrolling();
    }

    private bool IsAttachedToVisualTree() => VisualRoot is not null;

    private void Watch(ObservableCollection<BackgroundTask>? tasks)
    {
        if (_watched is not null) _watched.CollectionChanged -= OnTasksChanged;
        _watched = tasks;
        if (_watched is not null) _watched.CollectionChanged += OnTasksChanged;
        Refresh();
    }

    private void OnTasksChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess()) Refresh();
        else Dispatcher.UIThread.Post(Refresh);
    }

    private void Refresh()
    {
        if (_watched is not { Count: > 0 })
        {
            _label.Text = string.Empty;
            Scroll();
            return;
        }

        var latest = _watched[0];
        var prefix = latest.Status switch
        {
            TaskStatus.Running   => "⟳ ",
            TaskStatus.Completed => "✓ ",
            TaskStatus.Failed    => "✕ ",
            TaskStatus.Stopped   => "◼ ",
            TaskStatus.Paused    => "⏸ ",
            _                    => "",
        };

        _label.Text = prefix + Shown(latest);
        Tint(latest.Status == TaskStatus.Failed ? "WarningBrush" : "TextMutedBrush");

        _ = FadeIn.RunAsync(_label);
        Scroll();
    }

    /// <summary>Colours the line with the theme's <paramref name="brushKey"/>, following a theme switch.</summary>
    private void Tint(string brushKey)
    {
        _tint?.Dispose();
        _tint = _label.Bind(TextBlock.ForegroundProperty, _label.GetResourceObservable(brushKey));
    }

    /// <summary>Scrolls the line when it is wider than the ticker; otherwise it sits still.</summary>
    private void Scroll()
    {
        StopScrolling();
        if (string.IsNullOrEmpty(_label.Text) || Bounds.Width <= 0) return;

        _label.Measure(Size.Infinity);
        var overflow = _label.DesiredSize.Width - Bounds.Width;
        if (overflow <= 0) return;

        var scroll = TimeSpan.FromSeconds(Math.Max(overflow / ScrollSpeed, 2));
        var whole  = Dwell + scroll + Dwell;
        // Each frame placed by its share of the pass: a cue is what an animation run from code is timed by.
        var pass = new Animation
        {
            Duration = whole,
            Children =
            {
                new KeyFrame { Cue = new Cue(0),                    Setters = { new Setter(TranslateTransform.XProperty, 0d) } },
                new KeyFrame { Cue = new Cue(Dwell / whole),        Setters = { new Setter(TranslateTransform.XProperty, 0d) } },
                new KeyFrame { Cue = new Cue((Dwell + scroll) / whole), Setters = { new Setter(TranslateTransform.XProperty, -overflow) } },
                new KeyFrame { Cue = new Cue(1),                    Setters = { new Setter(TranslateTransform.XProperty, -overflow) } },
            },
        };
        _scrolling = new CancellationTokenSource();
        _ = Marquee(pass, _scrolling.Token);
    }

    /// <summary>
    /// Plays <paramref name="pass"/> — rest, scroll, rest — again and again until <paramref name="stop"/>: a looping animation cannot
    /// be run from code, one pass can. It runs on the line, not on its transform, since a transform's property is animated through
    /// the visual that wears it.
    /// </summary>
    private async Task Marquee(Animation pass, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested) await pass.RunAsync(_label, stop);
        }
        catch (OperationCanceledException) { }
    }

    private void StopScrolling()
    {
        _scrolling?.Cancel();
        _scrolling?.Dispose();
        _scrolling = null;
        _scroll.X  = 0;
    }

    /// <summary>What <paramref name="task"/> says, or "Idle" for the manager's idle line, which says nothing of its own: read here,
    /// as the window draws it, so it is in the window's language.</summary>
    private static string Shown(BackgroundTask task) => task.Description.Length > 0 ? task.Description : Str.Get("Shell.BackgroundTasks.Idle");
}
