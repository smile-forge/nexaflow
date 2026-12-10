using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Logging;

using Nexaflow.Interaction;
using Nexaflow.Localization;
using Nexaflow.Shell.Controls;
using Nexaflow.Shell.Lifetime;
using Nexaflow.Shell.Platform;
using Nexaflow.Shell.Services;
using Nexaflow.Shell.Themes;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Shell.Windows;

/// <summary>
/// A shell window: one workspace's panes and tabs under the ribbon, with the AI bar beneath. Nexaflow has no main window — every
/// window is one of these, opened for a workspace, torn off from another, or built out of sight for a resident app to show at once.
/// Its view-model is the session's window host (<see cref="NexaWindowViewModel"/>); what lives here is the window's own business:
/// its caption, its keys and pointer, the layout of the AI bar, and being shown from out of sight.
/// </summary>
public partial class NexaWindow : Window
{
    private readonly NexaWindowViewModel _vm;
    private readonly IWindowPlacement _placement;
    private readonly IWindowCloak _cloak;

    /// <summary>The window and tab registry of the workspace this window shows now — it can move to another's.</summary>
    private ShellServices ShellServices => _vm.CurrentRuntime.ShellServices;

    /// <summary>True from <see cref="ShowOutOfSight"/> until the window is set aside or shown: shown, but cloaked.</summary>
    private bool _outOfSight;

    /// <summary>The state the window was last shown in other than minimised, which restoring it from the taskbar returns to.</summary>
    private WindowState _shownState = WindowState.Normal;

    public NexaWindowViewModel ViewModel => _vm;

    /// <summary>For the XAML designer and the previewer, which construct a window without a session.</summary>
    public NexaWindow() : this(null!, null!, null!, null!, null!, null) { }

    /// <param name="session">What the window is given of the session.</param>
    /// <param name="views">The views every page is drawn with.</param>
    /// <param name="appearance">How windows look, which Options applies to.</param>
    /// <param name="platform">What the operating system answers that Avalonia does not.</param>
    /// <param name="workspace">The workspace the window opens on.</param>
    /// <param name="opening">What the window opens, or null for a window a tab is moved into.</param>
    public NexaWindow(WindowServices session, PageViews views, ShellAppearance appearance, PlatformServices platform,
                      WorkspaceRuntime workspace, WindowOpening? opening)
    {
        InitializeComponent();
        ShellTextOptions.ApplyTo(this);
        if (session is null) { _vm = null!; _placement = null!; _cloak = null!; return; }   // the designer's

        var log = session.Logging.Factory.CreateLogger<NexaWindow>();
        log.StartupMilestone("NexaWindow.InitializeComponent");

        // The reply card copies its own; what voice mode shows over the page copies here — never the pages, which say for themselves.
        TextClipboarding.Offer(VoiceShown);

        // Everything in the window draws a model with the app's views: a page's preview, a folder viewlet.
        ViewRegistry.SetRegistry(this, views.Registry);

        // A feature's overlay (IShellServices.ShowOverlay) is drawn by the view marked as drawing it, as a page is; the built-in
        // panels, which no feature view draws, fall through to the window's own templates. The host's content template, not one of
        // its data templates: those would be asked about everything inside the overlay too, down to its lists' rows.
        OverlayHost.ContentTemplate = new FuncDataTemplate<object?>(
            overlay => overlay is not null && views.Registry.Draws(overlay.GetType()),
            (overlay, _) => views.Registry.Create(overlay!));

        _placement = platform.Placement(this);
        _cloak     = platform.Cloak(this);
        AiInput.IdleClock = platform.UserIdle;
        _vm = new NexaWindowViewModel(session, views, appearance, platform, workspace)
        {
            Window    = this,
            Placement = _placement,
        };
        DataContext = _vm;
        log.StartupMilestone("NexaWindow.ViewModel");

        // Registered before any tab opens, so the session tracks them.
        ShellServices.RegisterWindow(_vm);
        if (opening is not null)
        {
            ShellServices.SetFocused(_vm);
            // An item handed in from outside opens alone; one that cannot be opened leaves the workspace's tabs beside the error.
            // A page deep-linked by --openTab opens alone too, rather than buried under the startup tabs.
            if (opening.OpenPath is null || !ShellServices.OpenFromOutside(opening.OpenPath))
            {
                if (opening.Tab is { } tab) ShellServices.OpenTab(tab.Kind, new Dictionary<string, string>(tab.Params));
                else ShellServices.OpenWorkspaceTabs();
            }
        }

        FinishInit();
    }

    private void FinishInit()
    {
        _vm.Ribbon = RibbonControl.ViewModel;

        Activated   += (_, _) => ShellServices.SetFocused(_vm);
        Deactivated += (_, _) => ShellServices.ClearFocused(_vm);
        Closing     += (_, _) => { ShellServices.UnregisterWindow(_vm); _vm.Detach(); };

        // The active page's own keys come first, whichever shell control has the focus — heard as they tunnel down, before any
        // control below acts on them. A focused text box keeps its own editing keys.
        AddHandler(KeyDownEvent, OnPageKeys, RoutingStrategies.Tunnel);

        // Escape closes what is open only when nothing below claimed it as it came back up — a filter emptying, a card backing out.
        AddHandler(KeyDownEvent, OnUnclaimedEscape, RoutingStrategies.Bubble);

        // F6 and Shift+F6 go between the window's regions when nothing below claimed the key — a terminal's program keeps its F6.
        AddHandler(KeyDownEvent, OnRegionKeys, RoutingStrategies.Bubble);

        // Ctrl+Tab focuses the AI input; plain Tab is left to focus navigation and to accepting an inline completion.
        AddHandler(KeyDownEvent, OnCtrlTab, RoutingStrategies.Tunnel);

        // Ctrl+PageDown and Ctrl+PageUp go between tabs wherever the focus is, as a browser's do — taken on the way down, before a
        // scroll viewer below reads them as a page's scroll.
        AddHandler(KeyDownEvent, OnTabStepKeys, RoutingStrategies.Tunnel);

        // A pinned reply card is put away by a press anywhere but on it or the reply it shows.
        AddHandler(PointerPressedEvent, OnAnyPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);

        SizeChanged += (_, _) => CapAiRowHeight();
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NexaWindowViewModel.ShowsAiLine)) LayOutAiLine(_vm.ShowsAiLine);
        };

        WireAiBar();
        DropRouter.Attach(this,
            failed: failure => ShellServices.ShowError(Str.Format("Shell.Drop.FailedFormat", failure.Message)),
            targetOf: element => ViewRegistry.ModelOf(element) as IDropTarget);
        ClipboardRouter.Attach(this, ShellServices.Clipboard,
            failed: failure => ShellServices.ShowError(Str.Format("Shell.Paste.FailedFormat", failure.Message)),
            targetOf: element => ViewRegistry.ModelOf(element) as IPasteTarget,
            pageTarget: () => _vm.ActivePageView as IPasteTarget ?? _vm.ActivePageViewModel as IPasteTarget);
    }

    // ── The AI bar ────────────────────────────────────────────────────────
    // The bar is shell chrome, but the active page's feature can take part: its keys (terminal history, completion), a drop turned
    // into text, inserted text. The routing is the view-model's; the caret is the text box's, so it is done here.

    private void WireAiBar()
    {
        AiInput.KeyInterceptor = _vm.HandleChatKey;
        _vm.ChatInputInsertRequested += InsertIntoAiBar;
        _vm.ChatInputFocusRequested  += FocusAiBar;
        DropSurface.SetTarget(AiInput, new ChatBarDropTarget(() => _vm.ChatDropHandlers, () => _vm.ActivePageViewModel, InsertIntoAiBar));
    }

    // A tab that opens moves the focus to the AI bar, after its own content has taken focus as it loaded.
    private void FocusAiBar() => Dispatcher.UIThread.Post(() => AiInput.Focus(), DispatcherPriority.Background);

    private void InsertIntoAiBar(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        AiInput.Focus();
        var current = AiInput.Text ?? string.Empty;
        int caret   = Math.Clamp(AiInput.CaretIndex, 0, current.Length);
        AiInput.Text       = current.Insert(caret, text);
        AiInput.CaretIndex = caret + text.Length;
    }

    private void OnAiReplyPointerEntered(object? sender, PointerEventArgs e) => _vm.Ai.Card.PointerOver(true);

    private void OnAiReplyPointerExited(object? sender, PointerEventArgs e) => _vm.Ai.Card.PointerOver(false);

    private void CapAiRowHeight()
    {
        var maxAi = Math.Max(72, (Bounds.Height - 91) * 0.5);
        RootGrid.RowDefinitions[4].MaxHeight = maxAi;
        RootGrid.RowDefinitions[4].MinHeight = 90;
        RootGrid.RowDefinitions[2].MinHeight = 100;
    }

    /// <summary>How long the AI bar takes to change between its two layouts.</summary>
    private static readonly TimeSpan AiLineTime = TimeSpan.FromMilliseconds(180);

    /// <summary>
    /// The AI's line: its field grows right from around the status dot across the top, and the user's field gives the top line up
    /// to it. With nothing to say the AI is the dot alone and the user's field is full height. Once grown, the AI's field stretches
    /// with the bar.
    /// </summary>
    private async void LayOutAiLine(bool shown)
    {
        double dotOnly = AiBarGrid.ColumnDefinitions[0].ActualWidth;
        double across  = dotOnly + AiBarGrid.ColumnDefinitions[1].ActualWidth;
        var ease = new CubicEaseOut();

        var margin = new Avalonia.Animation.Animation
        {
            Duration = AiLineTime, Easing = ease, FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(1), Setters = { new Avalonia.Styling.Setter(MarginProperty,
                    new Thickness(UserField.Margin.Left, shown ? AiField.Bounds.Height + AiField.Margin.Bottom : 0, 0, 0)) } },
            },
        };
        var width = new Avalonia.Animation.Animation
        {
            Duration = AiLineTime, Easing = ease, FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Avalonia.Styling.Setter(WidthProperty, AiField.Bounds.Width) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Avalonia.Styling.Setter(WidthProperty, shown ? across : dotOnly) } },
            },
        };

        AiField.HorizontalAlignment = HorizontalAlignment.Left;
        await Task.WhenAll(margin.RunAsync(UserField), width.RunAsync(AiField));

        UserField.Margin = new Thickness(UserField.Margin.Left, shown ? AiField.Bounds.Height + AiField.Margin.Bottom : 0, 0, 0);
        if (shown && _vm.ShowsAiLine)
        {
            AiField.Width = double.NaN;
            AiField.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        else if (!shown) AiField.Width = dotOnly;
    }

    // ── Keys and pointer ──────────────────────────────────────────────────

    private void OnPageKeys(object? sender, KeyEventArgs e)
    {
        if (FocusManager?.GetFocusedElement() is TextBox) return;
        if ((_vm.ActivePageView as IKeyboardHandler ?? _vm.ActivePageViewModel as IKeyboardHandler) is not { } pageKeys) return;

        var (key, held) = (e.Key.ToConsoleKey(), e.KeyModifiers.ToKeyModifiers());
        if (key == 0 || !pageKeys.CanProcessKey(key, held)) return;
        e.Handled = pageKeys.ProcessKey(key, held);
    }

    private void OnCtrlTab(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Tab || !e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control) || AiInput.IsKeyboardFocusWithin) return;
        AiInput.Focus();
        e.Handled = true;
    }

    private void OnTabStepKeys(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != Avalonia.Input.KeyModifiers.Control || e.Key is not (Key.PageDown or Key.PageUp)) return;
        var step = e.Key == Key.PageDown ? _vm.ShowNextTabCommand : _vm.ShowPreviousTabCommand;
        step.Execute(null);
        e.Handled = true;
    }

    /// <summary>
    /// F6 moves the focus to the window's next region — the ribbon, a pane's breadcrumb and tabs, the page or the parts it marks,
    /// the AI bar — and Shift+F6 to the one before; not while an overlay holds the page, so the focus cannot slip out from under it.
    /// </summary>
    private void OnRegionKeys(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.F6 || (e.KeyModifiers & ~Avalonia.Input.KeyModifiers.Shift) != 0 || _vm.AnyOverlayCoversPage) return;
        e.Handled = KeyboardRegion.MoveFocus(this, FocusManager?.GetFocusedElement(), backwards: e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift));
    }

    /// <summary>
    /// The window's Escape: the topmost thing open closes. Heard last, as the key bubbles up unclaimed, so a control that has a use
    /// for Escape — a filter holding text, a find bar, an editor — has it first; a window key binding would take it from them all.
    /// </summary>
    private void OnUnclaimedEscape(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || e.KeyModifiers != Avalonia.Input.KeyModifiers.None) return;
        _vm.EscapeCommand.Execute(null);
        e.Handled = true;
    }

    private void OnAnyPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_vm.Ai.Card.IsPinned || e.Source is not Visual hit) return;
        if (!ReplyCardView.IsVisualAncestorOf(hit) && !ReferenceEquals(hit, ReplyCardView)
            && !AiReplyLine.IsVisualAncestorOf(hit) && !ReferenceEquals(hit, AiReplyLine))
            _vm.Ai.Card.Close();
    }

    // Backdrop-click closes only overlays that opt in (feature overlays, IShellOverlay.DismissOnBackdrop); the built-in modals
    // dismiss through their own buttons or Escape.
    private void OnOverlayBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm.ActiveOverlay is IShellOverlay { DismissOnBackdrop: true }) _vm.CloseOverlay();
    }

    // ── Caption ───────────────────────────────────────────────────────────

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != WindowStateProperty) return;

        if (WindowState != WindowState.Minimized) _shownState = WindowState;
        var maximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.Data = Avalonia.Media.Geometry.Parse(maximized ? "M2.5,0.5 H9.5 V7.5 M0.5,2.5 H7.5 V9.5 H0.5 Z" : "M0.5,0.5 H9.5 V9.5 H0.5 Z");
        ToolTip.SetTip(MaximizeRestoreButton, Str.Get(maximized ? "Shell.Caption.Restore" : "Shell.Caption.Maximise"));
    }

    /// <summary>Brings a minimised window back as it was shown — maximised if it was — as the taskbar would.</summary>
    internal void RestoreFromMinimized()
    {
        if (WindowState == WindowState.Minimized) WindowState = _shownState;
    }

    // ── Out of sight: the resident app's ready window ─────────────────────

    /// <summary>
    /// Shows this window out of sight — cloaked, off the taskbar, and unable to be activated until <see cref="ShowFromStandby"/> —
    /// sized where <paramref name="placement"/> would open it, so it lays out and draws as it will when shown, without anyone seeing
    /// it or losing focus to it. <see cref="SetAside"/> then hides it.
    /// </summary>
    internal void ShowOutOfSight(WindowPlacement? placement)
    {
        _outOfSight = true;
        if (placement is not null) _placement.SizeUnseenAt(placement);
        ShowActivated = false;
        ShowInTaskbar = false;
        _cloak.Cloak(true);
        _cloak.AllowActivation(false);
        Show();
    }

    /// <summary>Hides a window drawn out of sight until it is wanted: hidden, nothing in it draws or animates, and showing it is all
    /// that is left to do.</summary>
    internal void SetAside()
    {
        Hide();
        LeaveOutOfSight();
    }

    /// <summary>Shows a window built out of sight — set aside, or still being drawn — at <paramref name="placement"/>, in front, as a
    /// window opened for this launch would be.</summary>
    internal void ShowFromStandby(WindowPlacement? placement)
    {
        _cloak.AllowActivation(true);
        if (_outOfSight) LeaveOutOfSight();
        else             Show();
        if (placement is not null) _placement.ShowAt(placement);
        Activate();
    }

    private void LeaveOutOfSight()
    {
        if (!_outOfSight) return;
        _outOfSight = false;
        _cloak.Cloak(false);
        ShowInTaskbar = true;
        ShowActivated = true;
    }
}
