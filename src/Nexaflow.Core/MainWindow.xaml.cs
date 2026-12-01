using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Nexaflow.Core.Controls;
using Nexaflow.Core.Models;
using Nexaflow.Core.Services;
using Nexaflow.Core.ViewModels;
using Nexaflow.Core.Views;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common;
using TaskStatus = Nexaflow.Session.Models.TaskStatus;
using WorkspaceRuntime = Nexaflow.Session.Models.WorkspaceRuntime;
using Nexaflow.Localization;
using System.Windows.Media.Animation;
using System.Windows.Media;
using Nexaflow.Interaction;
using Nexaflow.Visuals.Common.Dropping;
using Nexaflow.Visuals.Common.Viewing;
using Microsoft.Extensions.Logging;

namespace Nexaflow.Core;

public partial class MainWindow : Window
{
    private readonly ShellViewModel _vm;
    /// <summary>The window and tab registry of the workspace this window shows now — it can move to another's.</summary>
    private ShellServices _shellServices => _vm.CurrentRuntime.ShellServices;
    private SnapLayoutHook _snapHook = null!;

    private readonly WindowPlacementTracker _placement = new();

    /// <summary>True from <see cref="ShowOutOfSight"/> until the window is set aside or shown: shown, but cloaked.</summary>
    private bool _outOfSight;

    public ShellViewModel ViewModel => _vm;

    public MainWindow(WindowServices session, PageViews views, WorkspaceRuntime workspace, bool openDefaultTabs = true, string? openPath = null)
    {
        var log = session.Logging.Factory.CreateLogger<MainWindow>();
        log.StartupMilestone("MainWindow.ctor enter");
        InitializeComponent();
        log.StartupMilestone("MainWindow.InitializeComponent");

        // The reply card copies its own; what voice mode shows over the page copies here — never the pages, which say for themselves.
        TextClipboarding.Offer(VoiceShown);

        // Everything in the window draws a model with the app's views: a page's preview, a folder viewlet.
        ViewRegistry.SetRegistry(this, views.Registry);

        _vm = new ShellViewModel(session, views, workspace)
        {
            Window    = this,
            Placement = _placement,
        };
        DataContext = _vm;
        log.StartupMilestone("MainWindow.ShellViewModel");

        if (openDefaultTabs)
        {
            // Register window before opening tabs so ShellServices can track them
            _shellServices.RegisterWindow(_vm);
            _shellServices.SetFocused(_vm);

            // Ribbon-independent deep-link: --openTab <PageKind>, with a --tabParam key=value for each of its page parameters,
            // launches straight into that page (used by
            // UI tests to reach views off the default ribbon, and by jump-list / file-association launches).
            // When deep-linking we open ONLY that tab — the default tabs would otherwise open (deferred) on
            // top and bury it — otherwise open the workspace's saved default tabs. An item handed in from
            // outside (--open, Explorer's "Open in Nexaflow") opens alone the same way; one that cannot be
            // opened leaves the default tabs, beside the error saying so.
            if (openPath is null || !_shellServices.OpenFromOutside(openPath))
            {
                if (App.OpenTabKind is { Length: > 0 } openKind)
                    _shellServices.OpenTab(openKind, new Dictionary<string, string>(App.OpenTabParams));
                else
                    _shellServices.OpenWorkspaceTabs();
            }
        }
        else
        {
            // Tearoff path: register but don't open tabs (ShellServices adds the tab)
            _shellServices.RegisterWindow(_vm);
        }

        FinishInit();
    }

    // Backdrop-click on the overlay host closes only overlays that opt in (feature overlays via
    // IShellOverlay.DismissOnBackdrop); the built-in modals dismiss via their own buttons / Escape.
    private void OverlayBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_vm.ActiveOverlay is IShellOverlay { DismissOnBackdrop: true })
            _vm.CloseOverlay();
    }

    private void FinishInit()
    {
        // Overlay content (Options / Manage-AI / confirmation / prompt) is built lazily in ShellViewModel
        // when the corresponding flag flips, and rendered by the OverlayHost's DataTemplates — no per-panel
        // wiring is needed here any more. Prompt-textbox autofocus lives in the template (FocusOnLoad).

        _vm.Ribbon = RibbonControl.ViewModel;

        // The window can move to another workspace's runtime: each handler reaches the one it shows now.

        Activated   += (_, _) => _shellServices.SetFocused(_vm);
        Deactivated += (_, _) => _shellServices.ClearFocused(_vm);
        Closing     += (_, _) => { _shellServices.UnregisterWindow(_vm); _vm.Detach(); };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                // Topmost first, and only that one: an open question is what the key is answering, and
                // the panel behind it (which may have raised it) stays open for the answer.
                if (_vm.ActiveModal is not null || _vm.HasFeatureOverlay) { _vm.CloseOverlay(); return; }
                _vm.OptionsOpen            = false;
                _vm.WorkspaceConfigOpen    = false;
                _vm.NotificationsOpen      = false;
                _vm.Ai.Card.Close();
                _vm.WorkspaceTasks.IsOpen  = false;
                _vm.Voice.PutAwayShown();
                RibbonControl.ViewModel.IsEditOpen = false;
            }
        };

        // Window-level keyboard dispatch on the tunneling PreviewKeyDown (the window sees the key first, so
        // it fires from any focus). The active page's IKeyboardHandler gets first refusal — so a tab's
        // shortcuts work whichever shell control (ribbon, breadcrumb, the view itself) is focused — then the
        // shell's own global shortcuts apply.
        PreviewKeyDown += (_, e) =>
        {
            // Active-page shortcuts. Skipped while a text box is focused so typing keeps its native editing
            // keys (Ctrl+C/V/A, Del, …). A page advertises shortcuts by implementing IKeyboardHandler on its
            // view or view-model; reading the active page each keystroke is what "swaps" the mapping per tab.
            if (Keyboard.FocusedElement is not TextBoxBase)
            {
                var pageKeys = _vm.ActivePageView as IKeyboardHandler
                            ?? _vm.ActivePageViewModel as IKeyboardHandler;
                if (pageKeys is not null)
                {
                    var (key, held) = (e.Key.ToConsoleKey(), Keyboard.Modifiers.ToKeyModifiers());
                    if (pageKeys.CanProcessKey(key, held))
                    {
                        e.Handled = pageKeys.ProcessKey(key, held);
                        if (e.Handled) return;
                    }
                }
            }

            // Ctrl+Tab focuses the AI input. Plain Tab is left alone so it keeps normal focus navigation,
            // and so the focused input's PlaceholderTextBox can use Tab to accept its inline completion.
            if (e.Key == Key.Tab
                && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control
                && !AiInput.IsKeyboardFocusWithin)
            {
                AiInput.Focus();
                e.Handled = true;
            }
            // Ctrl+W closes the current tab. Trigger on the key alone (like Ctrl+Tab); the command itself
            // no-ops under a modal overlay / with no tab.
            else if (e.Key == Key.W && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                _vm.CloseActiveTabCommand.Execute(null);
                e.Handled = true;
            }
            // F1 is Help, as everywhere else: this page's help beside it, or closed again. After the page's own keys,
            // so a page that wants F1 still gets it first.
            else if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
            {
                _vm.ToggleHelpCommand.Execute(null);
                e.Handled = true;
            }
        };

        // A pinned reply card is put away by a click anywhere but on it or on the reply it shows.
        PreviewMouseDown += (_, e) =>
        {
            if (_vm.Ai.Card.IsPinned && e.OriginalSource is DependencyObject hit && !Within(hit, ReplyCardView) && !Within(hit, AiReplyLine))
                _vm.Ai.Card.Close();
        };

        SizeChanged    += (_, _) => CapAiRowHeight();
        RootGrid.LayoutUpdated += (_, _) => CapAiRowHeight();
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.ShowsAiLine)) LayOutAiLine(_vm.ShowsAiLine, animate: true);
        };


        WireAiBarChatHandlers();
        RouteDrops();
        RouteClipboard();
    }

    // ── AI input bar: feature key/drop handlers + insert requests ─────────
    // The bar is shell chrome, but the active page's feature can participate (terminal history/completion,
    // drag-a-file-to-insert-its-path, paste-from-console). Routing lives on the ViewModel; the control
    // mutation (caret insert, key result) stays here since the ViewModel can't reach the TextBox.

    private void WireAiBarChatHandlers()
    {
        AiInput.KeyInterceptor = _vm.HandleChatKey;

        _vm.ChatInputInsertRequested += InsertIntoAiBar;
        _vm.ChatInputFocusRequested  += FocusAiBar;

        DropSurface.SetTarget(AiInput, new ChatBarDropTarget(() => _vm.ChatDropHandlers, () => _vm.ActivePageViewModel, InsertIntoAiBar));
    }

    /// <summary>
    /// Every drag over this window goes through the one router: to a target that is an element, one named on an area
    /// (<see cref="DropSurface"/>), or a page's view-model, which the page's view stands for.
    /// </summary>
    private void RouteDrops()
        => DropRouter.Attach(
            this,
            failed: failure => _shellServices.ShowError(Str.Format("Shell.Drop.FailedFormat", failure.Message)),
            targetOf: element => ViewRegistry.ModelOf(element) as IDropTarget);

    private void RouteClipboard()
        => ClipboardRouter.Attach(
            this,
            _shellServices.Clipboard,
            failed: failure => _shellServices.ShowError(Str.Format("Shell.Paste.FailedFormat", failure.Message)),
            targetOf: element => ViewRegistry.ModelOf(element) as IPasteTarget,
            pageTarget: () => _vm.ActivePageView as IPasteTarget ?? _vm.ActivePageViewModel as IPasteTarget);

    // Opening a tab moves focus to the AI bar (so the user can type a request straight away). Deferred to
    // Background priority — below Loaded/Input — so it runs after the tab's own content has realized and
    // taken focus, and we end up with it.
    private void FocusAiBar()
        => Dispatcher.BeginInvoke(new Action(() => AiInput.Focus()),
                                  System.Windows.Threading.DispatcherPriority.Background);

    private void InsertIntoAiBar(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        AiInput.Focus();
        int caret = Math.Clamp(AiInput.CaretIndex, 0, AiInput.Text.Length);
        AiInput.Text       = AiInput.Text.Insert(caret, text);
        AiInput.CaretIndex = caret + text.Length;
    }

    private void NotificationScrim_MouseDown(object sender, MouseButtonEventArgs e)
        => _vm.NotificationsOpen = false;

    private void BackgroundTasksScrim_MouseDown(object sender, MouseButtonEventArgs e)
        => _vm.WorkspaceTasks.IsOpen = false;

    private void AiReply_MouseEnter(object sender, MouseEventArgs e) => _vm.Ai.Card.PointerOver(true);

    private void AiReply_MouseLeave(object sender, MouseEventArgs e) => _vm.Ai.Card.PointerOver(false);

    /// <summary>Whether <paramref name="element"/> is <paramref name="root"/> or inside it, through text as well as visuals.</summary>
    private static bool Within(DependencyObject? element, DependencyObject root)
    {
        for (; element is not null; element = element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
            if (ReferenceEquals(element, root)) return true;
        return false;
    }

    private void CapAiRowHeight()
    {
        double maxAi = (ActualHeight - 91) * 0.5;
        if (maxAi < 72) maxAi = 72;
        AiRow.MaxHeight = maxAi;
    }

    /// <summary>How long the AI bar takes to change between its two layouts.</summary>
    private static readonly Duration VoiceLayoutTime = new(TimeSpan.FromMilliseconds(180));

    /// <summary>
    /// Voice mode gives the AI its line: its field grows right from around the status dot across the top, and the user's
    /// field gives the top line up to it. Out of voice mode the AI is the dot alone and the user's field is full height.
    /// Once grown, the AI's field stretches with the bar again.
    /// </summary>
    private void LayOutAiLine(bool active, bool animate)
    {
        var time = animate ? VoiceLayoutTime : new Duration(TimeSpan.Zero);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        double dotOnly = AiBarGrid.ColumnDefinitions[0].ActualWidth;
        double across  = dotOnly + AiBarGrid.ColumnDefinitions[1].ActualWidth;

        var top = new Thickness(UserField.Margin.Left, active ? AiField.ActualHeight + AiField.Margin.Bottom : 0, 0, 0);
        UserField.BeginAnimation(MarginProperty, new ThicknessAnimation(top, time) { EasingFunction = ease });

        double from = AiField.ActualWidth;
        AiField.HorizontalAlignment = HorizontalAlignment.Left;
        var width = new DoubleAnimation(from, active ? across : dotOnly, time) { EasingFunction = ease };
        if (active)
            width.Completed += (_, _) =>
            {
                if (!_vm.ShowsAiLine) return;
                AiField.BeginAnimation(WidthProperty, null);
                AiField.Width = double.NaN;
                AiField.HorizontalAlignment = HorizontalAlignment.Stretch;
            };
        AiField.BeginAnimation(WidthProperty, width);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Before Show puts the handle on screen: a window built out of sight is never seen being built, and nothing in it
        // taking focus as it loads can take the foreground from whatever the user is in.
        if (_outOfSight)
        {
            NativeMethods.Cloak(this, true);
            NativeMethods.AllowActivation(this, false);
        }
        NativeMethods.EnableDarkMode(this);
        _snapHook = new SnapLayoutHook(MaximizeRestoreButton, ToggleMaxRestore);
        _snapHook.Install(this);
        _placement.Install(this);
    }

    /// <summary>
    /// Shows this window out of sight — cloaked, kept off the taskbar, and unable to be activated until
    /// <see cref="ShowFromStandby"/> — sized where <paramref name="placement"/> would open it, so it lays out and draws as it
    /// will when shown, without anyone seeing it or losing focus to it. <see cref="SetAside"/> then hides it.
    /// </summary>
    internal void ShowOutOfSight(WindowPlacement? placement)
    {
        _outOfSight = true;
        if (placement is not null) _placement.SizeUnseenAt(placement);
        ShowActivated = false;
        ShowInTaskbar = false;
        Show();
    }

    /// <summary>Hides a window drawn out of sight until it is wanted: hidden, nothing in it draws or animates, and showing
    /// it is all that is left to do.</summary>
    internal void SetAside()
    {
        Hide();
        LeaveOutOfSight();
    }

    /// <summary>
    /// Shows a window built out of sight — set aside, or still being drawn — at <paramref name="placement"/>, in front, as a
    /// window opened for this launch would be.
    /// </summary>
    internal void ShowFromStandby(WindowPlacement? placement)
    {
        NativeMethods.AllowActivation(this, true);
        if (_outOfSight) LeaveOutOfSight();
        else             Show();
        if (placement is not null) _placement.ShowAt(placement);
        Activate();
    }

    private void LeaveOutOfSight()
    {
        if (!_outOfSight) return;
        _outOfSight   = false;
        NativeMethods.Cloak(this, false);
        ShowInTaskbar = true;
        ShowActivated = true;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        // Glyph: maximise (E922) when restored, restore (E923) when maximised.
        MaximizeRestoreButton.Content = ((char)(WindowState == WindowState.Maximized ? 0xE923 : 0xE922)).ToString();
        MaximizeRestoreButton.ToolTip = WindowState == WindowState.Maximized ? Str.Get("Shell.Caption.Restore") : Str.Get("Shell.Caption.Maximise");
        // A maximised WindowChrome frame extends past the screen edge and clips
        // content; pad to keep the caption buttons fully visible.
        RootGrid.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : default;
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e) => ToggleMaxRestore();

    private void OnCloseClick(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void ToggleMaxRestore()
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else                                      SystemCommands.MaximizeWindow(this);
    }

}
