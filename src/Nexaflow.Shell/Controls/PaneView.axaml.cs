using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

using Nexaflow.IO.Common;
using Nexaflow.Shell.ViewModels;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// One <see cref="ViewModels.Pane"/>: its tab strip, the breadcrumb of its active page, and that page. The window shows one, or two
/// side by side when split; each acts through the window it is in (<see cref="Shell"/>).
/// </summary>
public partial class PaneView : UserControl
{
    public static readonly StyledProperty<Pane?> PaneProperty =
        AvaloniaProperty.Register<PaneView, Pane?>(nameof(Pane));

    public static readonly StyledProperty<NexaWindowViewModel?> ShellProperty =
        AvaloniaProperty.Register<PaneView, NexaWindowViewModel?>(nameof(Shell));

    /// <summary>The pane shown.</summary>
    public Pane? Pane
    {
        get => GetValue(PaneProperty);
        set => SetValue(PaneProperty, value);
    }

    /// <summary>The window the pane is in, whose commands its tabs and crumbs act through.</summary>
    public NexaWindowViewModel? Shell
    {
        get => GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    public PaneView()
    {
        InitializeComponent();

        BreadcrumbBarControl.OpenTabRequested += (pageKind, pageParams) =>
        {
            var request = new OpenPageRequest(pageKind, pageParams);
            if (Shell?.OpenPageCommand.CanExecute(request) == true) Shell.OpenPageCommand.Execute(request);
        };

        // Marks this pane the focused one when the user presses or tabs into it, so new tabs and the AI's context follow it.
        AddHandler(PointerPressedEvent, (_, _) => RaisePaneActivated(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(GotFocusEvent, (_, _) => RaisePaneActivated(), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PaneProperty)
        {
            if (change.OldValue is Pane old) old.PropertyChanged -= OnPanePropertyChanged;
            if (change.NewValue is Pane pane) pane.PropertyChanged += OnPanePropertyChanged;
            TabStripControl.Pane = Pane;
            UpdateContent();
            UpdateCrumbs();
        }
        else if (change.Property == ShellProperty)
        {
            TabStripControl.Shell = Shell;
            BreadcrumbBarControl.DisplayFilters = Shell?.BreadcrumbDisplayFilters;
        }
    }

    private void RaisePaneActivated()
    {
        if (Pane is not null && Shell?.PaneActivatedCommand.CanExecute(Pane) == true) Shell.PaneActivatedCommand.Execute(Pane);
    }

    private void OnPanePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ViewModels.Pane.ActivePage)) return;
        UpdateContent();
        UpdateCrumbs();
    }

    private Page? _crumbsOf;

    /// <summary>The breadcrumb follows the active page, and the page's crumbs as they change.</summary>
    private void UpdateCrumbs()
    {
        if (_crumbsOf is not null) _crumbsOf.PropertyChanged -= OnPageChanged;
        _crumbsOf = Pane?.ActivePage;
        if (_crumbsOf is not null) _crumbsOf.PropertyChanged += OnPageChanged;
        BreadcrumbBarControl.Segments = _crumbsOf?.Breadcrumbs;
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Page.Breadcrumbs)) BreadcrumbBarControl.Segments = _crumbsOf?.Breadcrumbs;
    }

    private void UpdateContent()
    {
        var pane = Pane;
        var page = pane?.ActivePage;

        // Read before ViewOf, which is what would build it: no view yet means this page has never been shown, and only that first
        // showing earns the settle-in.
        var firstShow = page is null || pane!.Views.Shown(page) is null;

        // Never throws: a page whose view-model or view could not be made is drawn by the panel that says why.
        var content = page is null ? null : pane!.Views.ViewOf(page);
        if (ReferenceEquals(ContentHost.Content, content)) return;

        MeasureSwitch(page, firstShow);

        // A page's view is kept and shared as it moves between panes and windows, and a control has one parent: it leaves the host
        // it was in (the other side of a collapsing split) before this one takes it.
        DetachFromParent(content);
        ContentHost.Content = content;
        if (content is null) return;

        if (firstShow) AnimateContentIn();
        else           ContentHost.RenderTransform = null;
    }

    /// <summary>Times the whole switch — the swap and the layout and render it provokes — when timing is on: the scope closes once
    /// the dispatcher has finished that frame's work.</summary>
    private static void MeasureSwitch(Page? page, bool firstShow)
    {
        if (!Timing.Enabled) return;
        var scope = Timing.Measure($"Tab.show {page?.PageKind ?? "none"} first={firstShow} (swap to idle)");
        Dispatcher.UIThread.Post(() => scope?.Dispose(), DispatcherPriority.ContextIdle);
    }

    /// <summary>A page shown for the first time eases in rather than popping; returning to one that exists is not an arrival.</summary>
    private void AnimateContentIn()
    {
        var settle = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(190),
            Easing   = new CubicEaseOut(),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.0), new Setter(TranslateTransform.YProperty, 6.0) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1.0), new Setter(TranslateTransform.YProperty, 0.0) } },
            },
        };
        _ = settle.RunAsync(ContentHost);
    }

    private static void DetachFromParent(Control? element)
    {
        switch (element?.GetLogicalParent())
        {
            case ContentControl host when ReferenceEquals(host.Content, element): host.Content = null; break;
            case ContentPresenter presenter when ReferenceEquals(presenter.Content, element): presenter.Content = null; break;
        }
    }
}
