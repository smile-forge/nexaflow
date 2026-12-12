using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;

using Nexaflow.Interaction;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The active page's breadcrumb: each crumb as the page states it, restated by the runtime's display filters, and shortened to fit —
/// the longest crumb first, one step at a time, then the middle collapsed to <c>[first] › (long path) › [second-last] › [last]</c>
/// so the root and one level up are always in reach. A crumb opens a page, navigates, or drops down its children; one that names a
/// location offers to copy it.
/// </summary>
public partial class BreadcrumbBar : UserControl
{
    public static readonly StyledProperty<ObservableCollection<BreadcrumbSegment>?> SegmentsProperty =
        AvaloniaProperty.Register<BreadcrumbBar, ObservableCollection<BreadcrumbSegment>?>(nameof(Segments));

    public static readonly StyledProperty<IReadOnlyList<IBreadcrumbDisplayFilter>?> DisplayFiltersProperty =
        AvaloniaProperty.Register<BreadcrumbBar, IReadOnlyList<IBreadcrumbDisplayFilter>?>(nameof(DisplayFilters));

    /// <summary>The crumbs of the page shown; null clears the bar.</summary>
    public ObservableCollection<BreadcrumbSegment>? Segments
    {
        get => GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    /// <summary>The window's runtime's display filters, in stacking order: what restates each crumb before it is drawn. Null draws
    /// every crumb as its page stated it.</summary>
    public IReadOnlyList<IBreadcrumbDisplayFilter>? DisplayFilters
    {
        get => GetValue(DisplayFiltersProperty);
        set => SetValue(DisplayFiltersProperty, value);
    }

    /// <summary>A crumb asked for a page: its kind and parameters. The shell decides which tab opens it.</summary>
    public event Action<string, Dictionary<string, string>?>? OpenTabRequested;

    private IReadOnlyList<BreadcrumbSegment> _segments = [];

    /// <summary>How each crumb reads once the filters have restated it — composed once per change, so fitting only shortens.</summary>
    private IReadOnlyList<BreadcrumbDisplay> _displays = [];

    public BreadcrumbBar() => InitializeComponent();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SegmentsProperty)
        {
            if (change.OldValue is ObservableCollection<BreadcrumbSegment> old) old.CollectionChanged -= OnSegmentsChanged;
            if (change.NewValue is ObservableCollection<BreadcrumbSegment> now) now.CollectionChanged += OnSegmentsChanged;
            Refresh();
        }
        else if (change.Property == DisplayFiltersProperty) Refresh();
    }

    // The bar is star-sized by its column, so its width does not depend on the crumbs: fitting again never feeds back.
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        ApplyLayout();
    }

    private void OnSegmentsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        _segments = Segments?.ToList() ?? [];
        var filters = DisplayFilters ?? [];
        _displays = [.. _segments.Select(s => BreadcrumbDrawing.Compose(s, filters))];
        // Right-clicking the bar itself — a separator, the gap after the last crumb — answers with where you are: the deepest crumb
        // that names a location. A crumb that names one of its own answers with that.
        ContextMenu = CopyPathMenu(_displays.LastOrDefault(d => d.CopyText is not null)?.CopyText);
        ApplyLayout();
    }

    // ── Fitting ───────────────────────────────────────────────────────────

    private void ApplyLayout()
    {
        int n = _segments.Count;
        if (n == 0) { CrumbPanel.Children.Clear(); return; }

        double available = Bounds.Width - 32 - (BorderThickness.Left + BorderThickness.Right);
        var levels    = new int[n];   // 0 = whole; see BreadcrumbDrawing.Shortened
        bool collapsed = false;

        while (true)
        {
            RenderState(levels, collapsed);
            if (available <= 0) return;                    // not laid out yet: a size change fits it again
            if (MeasuredWidth() <= available) return;
            if (collapsed) return;                         // the collapsed form is the last

            int pick = LongestShrinkable(levels);
            if (pick >= 0) { levels[pick]++; continue; }
            if (n >= 4)    { collapsed = true; continue; }
            return;
        }
    }

    private double MeasuredWidth()
    {
        double total = 0;
        foreach (var child in CrumbPanel.Children)
        {
            child.Measure(Size.Infinity);
            total += child.DesiredSize.Width;
        }
        return total;
    }

    /// <summary>The longest crumb one more step would shorten, or -1.</summary>
    private int LongestShrinkable(int[] levels)
    {
        int best = -1, bestLength = -1;
        for (int i = 0; i < _displays.Count; i++)
        {
            var display = _displays[i];
            if (levels[i] >= BreadcrumbDrawing.DeepestLevel(display, atEnd: i == 0 || i == _displays.Count - 1)) continue;
            string shown = BreadcrumbDrawing.Shortened(display, levels[i]);
            string next  = BreadcrumbDrawing.Shortened(display, levels[i] + 1);
            if (next.Length < shown.Length && shown.Length > bestLength)
            {
                bestLength = shown.Length;
                best       = i;
            }
        }
        return best;
    }

    // ── Drawing ───────────────────────────────────────────────────────────

    private void RenderState(int[] levels, bool collapsed)
    {
        CrumbPanel.Children.Clear();
        int n = _segments.Count;

        if (collapsed)
        {
            CrumbPanel.Children.Add(BuildCrumb(0, levels[0], isActive: false));
            AddSeparator();
            CrumbPanel.Children.Add(BuildCollapsedPlaceholder(_displays.Skip(1).Take(n - 3)));
            AddSeparator();
            CrumbPanel.Children.Add(BuildCrumb(n - 2, levels[n - 2], isActive: false));
            AddSeparator();
            CrumbPanel.Children.Add(BuildCrumb(n - 1, levels[n - 1], isActive: true));
            return;
        }

        for (int i = 0; i < n; i++)
        {
            if (i > 0) AddSeparator();
            CrumbPanel.Children.Add(BuildCrumb(i, levels[i], isActive: i == n - 1));
        }
    }

    private void AddSeparator()
    {
        var separator = new TextBlock { Text = "›", FontSize = 12, Margin = new Thickness(2, 0), VerticalAlignment = VerticalAlignment.Center };
        separator.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        CrumbPanel.Children.Add(separator);
    }

    /// <summary>The non-clickable "(long path)" standing for the collapsed middle crumbs.</summary>
    private static Control BuildCollapsedPlaceholder(IEnumerable<BreadcrumbDisplay> hidden)
    {
        var placeholder = new TextBlock
        {
            Text              = Str.Get("Shell.Breadcrumb.LongPath"),
            FontSize          = 12,
            FontStyle         = FontStyle.Italic,
            Margin            = new Thickness(6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        placeholder.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        ToolTip.SetTip(placeholder, string.Join("  ›  ", hidden.Select(h => h.Text)));
        return placeholder;
    }

    /// <summary>The crumb at <paramref name="index"/>, shortened to <paramref name="level"/>; its tooltip carries the whole.</summary>
    private Control BuildCrumb(int index, int level, bool isActive)
    {
        var segment     = _segments[index];
        var display     = _displays[index];
        var hasChildren = segment.Children.Count > 0;

        var label = new TextBlock { Text = BreadcrumbDrawing.Shortened(display, level), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, isActive ? "TextBrush" : "TextMutedBrush");
        var inner = new StackPanel { Orientation = Orientation.Horizontal, Children = { label } };
        if (hasChildren)
        {
            var chevron = new TextBlock { Text = "▾", FontSize = 9, Opacity = 0.6, Margin = new Thickness(3, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            chevron.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            inner.Children.Add(chevron);
        }

        // No padding of its own: the separators' margins are all that part one crumb from the next.
        var button = new Button { Classes = { "ribbon" }, Content = inner, Padding = new Thickness(0) };
        ToolTip.SetTip(button, display.ToolTip);
        // Null when the crumb names no location — the right-click then reaches the bar's own menu.
        button.ContextMenu = CopyPathMenu(display.CopyText);

        if (segment.TargetPageKind is { } pageKind)
        {
            button.Click += (_, _) => OpenTabRequested?.Invoke(pageKind, segment.TargetPageParams);
            return button;
        }
        if (segment.Navigate is { } navigate && !hasChildren)
        {
            button.Click += (_, _) => navigate();
            return button;
        }
        if (!hasChildren) return button;

        // Its children, dropped down under it.
        var list = new ListBox { ItemsSource = segment.Children, Classes = { "plain" } };
        button.Flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content   = new Border { Classes = { "popup" }, Padding = new Thickness(8), MinWidth = 180, Child = list },
        };
        return button;
    }

    // ── Copy path ─────────────────────────────────────────────────────────

    /// <summary>The Copy path menu for a crumb, or the bar, that names a location; null when it names none, so the right-click
    /// reaches the nearest menu above.</summary>
    private ContextMenu? CopyPathMenu(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var item = new MenuItem { Header = Str.Get("Shell.Breadcrumb.CopyPath"), Command = CopyPathCommand, CommandParameter = path };
        AutomationProperties.SetAutomationId(item, "Breadcrumb_CopyPath");
        return new ContextMenu { Items = { item } };
    }

    /// <summary>Copies the path it is handed through the window's clipboard; another process holding the clipboard open is not worth
    /// an error.</summary>
    private System.Windows.Input.ICommand CopyPathCommand => _copyPath ??= new RelayCommand<string>(path =>
    {
        if (!string.IsNullOrEmpty(path)) _ = ClipboardRouter.Write(this, ComposedPayload.OfText(path));
    });

    private System.Windows.Input.ICommand? _copyPath;
}
