using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;

using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Features.Common;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Input;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Web.Views;

/// <summary>
/// Draws a <see cref="HtmlViewModel"/>: the Web tab. What it holds here is the browser — started once the page's address is worked
/// out, or taken over as the window a page asked for, handed to the view-model as its live page, its reports passed on — and
/// keeping that browser, page and history, while the tab is off screen; and the keys. A key pressed in the page reaches the window
/// as any other does (<see cref="OfferPageKey"/>), so the shell's own — Ctrl+W, Ctrl+T, Ctrl+PageDown, Ctrl+Tab — and the tab's work
/// there too: Ctrl+L, Alt+D and F6 put the caret in the address bar, Ctrl+F opens the find bar, Ctrl+P prints, Ctrl+J shows the
/// downloads, and Ctrl+plus, Ctrl+minus and Ctrl+0 zoom.
/// </summary>
[ViewFor(typeof(HtmlViewModel))]
public partial class HtmlView : UserControl, IAirspaceContent, IDisposable
{
    private readonly BrowserPage? _browser;
    private CancellationTokenSource? _snapshotCts;
    private IAsyncDisposable? _held;
    private bool _started;
    private bool _disposed;
    private (Panel Panel, int Index)? _browserSlot;

    /// <summary>The window the view was last shown in: the keyboard is given back to it as the view leaves.</summary>
    private TopLevel? _window;

    /// <summary>The page over the whole display, while it is; and where in the tab its browser goes back to.</summary>
    private FullScreenWebWindow? _fullScreen;
    private (Panel Panel, int Index, Thickness Margin)? _pageSlot;

    public HtmlView() => InitializeComponent();

    public HtmlView(HtmlViewModel model) : this()
    {
        DataContext = model;

        _browser = new BrowserPage(Browser);
        _browser.NavigationStarting  += url =>
        {
            CancelSnapshot();
            model.ReportNavigationStarting(url);
        };
        _browser.NavigationCompleted += (url, succeeded) =>
        {
            model.ReportNavigationCompleted(url, _browser.DocumentTitle, succeeded);
            TakeSnapshot(model);
        };
        _browser.TitleChanged        += model.ReportDocumentTitle;
        _browser.HistoryChanged      += model.ReportHistory;
        _browser.Unavailable         += reason => model.ReportBrowserUnavailable(reason.RuntimeMissing, reason.Message);
        _browser.WindowRequested     += model.OpenWindow;
        _browser.WindowClosing       += model.ReportWindowClosing;
        _browser.ZoomChanged         += model.ReportZoom;
        _browser.FindChanged         += model.FindBar.Report;
        _browser.ConnectionChanged   += model.ReportConnection;
        _browser.CertificateRejected += model.ReportCertificateProblem;
        _browser.Crashed             += model.ReportCrash;
        _browser.BrowserEnded        += TakeBrowserOut;
        _browser.RestartNeeded       += PutBrowserBack;
        _browser.AddressChanged      += model.ReportAddress;
        _browser.SiteIconChanged     += model.ReportSiteIcon;
        _browser.PlayingSoundChanged += model.ReportPlayingSound;
        _browser.FullScreenChanged   += OnFullScreenChanged;
        _browser.BackgroundTabRequested += model.OpenInBackground;
        _browser.SavesPasswords      = model.SavesPasswords;
        _browser.DownloadRequested   += model.StartDownload;
        _browser.OfferKey             = OfferPageKey;
        model.Live = _browser;

        model.FindBar.PropertyChanged += OnFindBarChanged;

        AddressBox.GotFocus  += OnAddressGotFocus;
        AddressBox.LostFocus += OnAddressLostFocus;
        AddressBox.AddHandler(KeyDownEvent, OnAddressKeyDown, RoutingStrategies.Tunnel);
        FindBox.AddHandler(KeyDownEvent, OnFindKeyDown, RoutingStrategies.Tunnel);
        SuggestionList.Tapped += OnSuggestionTapped;
    }

    private HtmlViewModel? Model => DataContext as HtmlViewModel;

    /// <summary>
    /// Shown: the first time, the browser is started on the page's address — or made to be the window a page asked for, or the
    /// fallback shown, on a machine without the runtime; back from another tab or another window, the browser held while it was away
    /// is let go into its new place.
    /// </summary>
    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this);

        if (_held is { } held)
        {
            _held = null;
            await held.DisposeAsync();
            return;
        }

        if (_started || _browser is null || Model is not { WebViewAvailable: true } model) return;
        _started = true;

        if (BrowserAvailability.BeforeStart(WebViewAdapterInfo.GetAdapterInfo(WebViewAdapterType.WebView2)) is { } missing)
        {
            model.ReportBrowserUnavailable(missing.RuntimeMissing, missing.Message);
            return;
        }

        await model.Loaded;
        if (_disposed) return;

        if (model.Opener is NewWebWindow window) _browser.Adopt(window);
        else _browser.Start(model.NavigationUri);
    }

    /// <summary>
    /// Leaving the window — the tab switched away from, or carried to another window. Avalonia ends a native control's browser
    /// once it has left; held, it keeps its page, its history and where it was scrolled to, until the view is shown again. The
    /// keyboard is the window's again, not the hidden browser's.
    /// </summary>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        // The keyboard goes back to the window: a browser off screen keeps the keys typed after its tab went — Ctrl+W meant for the
        // tab in its place among them — while its window holds the system's focus.
        // Taken again once what is in hand has run — the key that moved the tab away finishing in the browser, the browser carried
        // off to be held — either of which gives its window the focus back.
        if (_window is { } window)
        {
            SystemInput.Current.TakeKeyboardBack(window);
            Dispatcher.UIThread.Post(() => SystemInput.Current.TakeKeyboardBack(window), DispatcherPriority.Background);
        }
        base.OnDetachedFromVisualTree(e);
        if (!_disposed && _started && Model is { WebViewAvailable: true }) _held ??= Browser.BeginReparentingAsync();

        // A page over the whole display whose tab goes leaves full screen, its browser held with the rest of the tab.
        if (_fullScreen is not null)
        {
            _browser?.LeaveFullScreen();
            PutPageBack(closeWindow: true);
        }
    }

    /// <summary>The tab's own keys, wherever in the tab they are pressed — in the page too, which hands them here first.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (TakeTabKey(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    private bool TakeTabKey(Key key, KeyModifiers modifiers)
    {
        if (Model is not { } model) return false;
        switch (key, modifiers)
        {
            case (Key.L, KeyModifiers.Control) or (Key.D, KeyModifiers.Alt) or (Key.F6, KeyModifiers.None):
                FocusAddress();
                return true;
            case (Key.F, KeyModifiers.Control):
                OpenFind();
                return true;
            case (Key.F3, KeyModifiers.None) or (Key.F3, KeyModifiers.Shift):
                if (!model.FindBar.IsOpen) OpenFind();
                else if (modifiers == KeyModifiers.Shift) model.FindBar.PreviousCommand.Execute(null);
                else model.FindBar.NextCommand.Execute(null);
                return true;
            case (Key.P, KeyModifiers.Control):
                model.PrintCommand.Execute(null);
                return true;
            case (Key.J, KeyModifiers.Control):
                ShowDownloads();
                return true;
            case (Key.OemPlus or Key.Add, KeyModifiers.Control):
                model.Zoom.ZoomInCommand.Execute(null);
                return true;
            case (Key.OemMinus or Key.Subtract, KeyModifiers.Control):
                model.Zoom.ZoomOutCommand.Execute(null);
                return true;
            case (Key.D0 or Key.NumPad0, KeyModifiers.Control):
                model.Zoom.ResetZoomCommand.Execute(null);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// A key pressed in the page, which the browser offers here before the page: one held with Ctrl or Alt, or a function key, is
    /// pressed in the window as though on the browser control — raised there, so the window's and the tab's handlers see it, then put to
    /// the key bindings from the browser up, as Avalonia's keyboard puts a key no handler took — so the window's keys and the tab's work
    /// from inside the page as from anywhere else. What nothing here takes goes on to the page, and the platform's editing keys (copy,
    /// cut, paste, undo, redo, select all) are the page's own, never offered, as a focused text box keeps them.
    /// </summary>
    internal bool OfferPageKey(Key key, KeyModifiers modifiers)
    {
        var functionKey = key is >= Key.F1 and <= Key.F24;
        if (!functionKey && (modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0) return false;

        var pressed = new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = key, KeyModifiers = modifiers, Source = Browser };
        if (IsEditingKey(pressed)) return false;

        Browser.RaiseEvent(pressed);
        foreach (var element in Browser.GetSelfAndVisualAncestors().OfType<InputElement>())
        {
            foreach (var binding in element.KeyBindings.ToList())
            {
                if (pressed.Handled) return true;
                binding.TryHandle(pressed);
            }
        }
        return pressed.Handled;
    }

    private static bool IsEditingKey(KeyEventArgs pressed)
        => Application.Current?.PlatformSettings?.HotkeyConfiguration is { } keys
        && new[] { keys.Copy, keys.Cut, keys.Paste, keys.Undo, keys.Redo, keys.SelectAll }
               .Any(gestures => gestures.Any(gesture => gesture.Matches(pressed)));

    /// <summary>Puts the caret in the address bar, its text chosen — as Ctrl+L does in a browser, from inside the page too.</summary>
    private void FocusAddress()
    {
        TakeKeyboardFromPage();
        AddressBox.Focus(NavigationMethod.Tab);
        Model?.AddressBar.BeginEditing();
        AddressBox.SelectAll();
    }

    /// <summary>The keys go to the tab again rather than to the page, which keeps them while its window holds the system's focus.</summary>
    private void TakeKeyboardFromPage()
    {
        if (TopLevel.GetTopLevel(this) is { } window) SystemInput.Current.TakeKeyboardBack(window);
    }

    /// <summary>Opens the find bar — or, open, puts the caret back in it — with what is in it chosen.</summary>
    private void OpenFind()
    {
        if (Model is not { } model) return;
        if (model.FindBar.IsOpen) FocusFind();
        else model.FindBar.OpenCommand.Execute(null);
    }

    /// <summary>The find bar opened, from Ctrl+F or its button: the caret goes into it once it shows. Closed, back to the page.</summary>
    private void OnFindBarChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(WebFindBar.IsOpen) || Model is not { } model) return;
        if (model.FindBar.IsOpen) Dispatcher.UIThread.Post(FocusFind, DispatcherPriority.Loaded);
        else Browser.Focus();
    }

    private void FocusFind()
    {
        TakeKeyboardFromPage();
        FindBox.Focus(NavigationMethod.Tab);
        FindBox.SelectAll();
    }

    /// <summary>Enter steps to the next match, Shift+Enter to the one before; Escape closes the bar.</summary>
    private void OnFindKeyDown(object? sender, KeyEventArgs e)
    {
        if (Model?.FindBar is not { } find) return;
        switch (e.Key)
        {
            case Key.Enter when e.KeyModifiers == KeyModifiers.Shift:
                find.PreviousCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Enter:
                find.NextCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape:
                find.CloseCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    /// <summary>Ctrl+J: the workspace's downloads, where it has any.</summary>
    private void ShowDownloads()
    {
        if (DownloadsButton.IsVisible) DownloadsButton.Flyout?.ShowAt(DownloadsButton);
    }

    /// <summary>
    /// The whole browser ended: its native view is taken out of the tab, which lets go of the browser that ended — left in, the view
    /// would keep sizing and showing a browser that no longer answers.
    /// </summary>
    private void TakeBrowserOut()
    {
        if (Browser.Parent is not Panel panel) return;
        _browserSlot = (panel, panel.Children.IndexOf(Browser));
        panel.Children.Remove(Browser);
    }

    /// <summary>Started again: the native view goes back where it was, which makes it a new browser, started on the page that was showing.</summary>
    private void PutBrowserBack()
    {
        if (_browserSlot is not var (panel, at) || Model is not { } model) return;
        _browserSlot = null;
        if (Uri.TryCreate(model.CurrentUrl, UriKind.Absolute, out var shown)) Browser.Source = shown;
        panel.Children.Insert(Math.Min(at, panel.Children.Count), Browser);
    }

    /// <summary>The page went full screen — a video's button, say — or left it: its browser is carried to the whole display, or back.</summary>
    private void OnFullScreenChanged(bool full)
    {
        if (full) EnterFullScreen();
        else ReturnFromFullScreen();
    }

    /// <summary>
    /// Carries the tab's browser into a window over the whole display, held as it moves so it keeps its page: the video plays on, as
    /// it does where a browser fills the screen itself.
    /// </summary>
    private async void EnterFullScreen()
    {
        if (_fullScreen is not null || _window is not Window owner || Browser.Parent is not Panel panel) return;

        var hold = Browser.BeginReparentingAsync();
        _pageSlot = (panel, panel.Children.IndexOf(Browser), Browser.Margin);
        panel.Children.Remove(Browser);
        Browser.Margin = default;

        var window = _fullScreen = new FullScreenWebWindow { DataContext = Model };
        window.Stage.Children.Add(Browser);
        window.LeaveRequested += () => _browser?.LeaveFullScreen();
        window.Closing += (_, _) =>
        {
            // Closed another way — Alt+F4: the page is told it left full screen, and its browser comes back before the window goes.
            if (!ReferenceEquals(_fullScreen, window)) return;
            _browser?.LeaveFullScreen();
            _ = ReturnHeldAsync(Browser.BeginReparentingAsync(), closeWindow: false);
        };
        window.Show(owner);
        await hold.DisposeAsync();
        Browser.Focus();
    }

    /// <summary>The page left full screen: its browser goes back into the tab, held as it moves.</summary>
    private void ReturnFromFullScreen()
    {
        if (_fullScreen is null) return;
        _ = ReturnHeldAsync(Browser.BeginReparentingAsync(), closeWindow: true);
    }

    private async Task ReturnHeldAsync(IAsyncDisposable hold, bool closeWindow)
    {
        PutPageBack(closeWindow);
        await hold.DisposeAsync();
    }

    /// <summary>Puts the browser back where it was in the tab and lets the full-screen window go.</summary>
    private void PutPageBack(bool closeWindow)
    {
        if (_fullScreen is not { } window || _pageSlot is not var (panel, at, margin)) return;
        _fullScreen = null;
        _pageSlot   = null;

        window.Stage.Children.Remove(Browser);
        Browser.Margin = margin;
        panel.Children.Insert(Math.Min(at, panel.Children.Count), Browser);
        if (closeWindow) window.Close();
    }

    /// <summary>Typing begins. The whole address is chosen, so what is typed replaces it — after a click has put the caret where it
    /// landed, which it does once the focus has arrived.</summary>
    private void OnAddressGotFocus(object? sender, FocusChangedEventArgs e)
    {
        Model?.AddressBar.BeginEditing();
        Dispatcher.UIThread.Post(AddressBox.SelectAll, DispatcherPriority.Input);
    }

    /// <summary>Leaving the bar puts the page's address back — unless what took the pointer is the list under it.</summary>
    private void OnAddressLostFocus(object? sender, RoutedEventArgs e)
    {
        if (SuggestionPanel.IsPointerOver) return;
        if (Model?.AddressBar is { IsEditing: true } bar) bar.Cancel();
    }

    /// <summary>Enter goes, Escape gives up — both handing the focus back to the page — Up and Down choose, Shift+Delete takes the page
    /// chosen out of the history.</summary>
    private void OnAddressKeyDown(object? sender, KeyEventArgs e)
    {
        if (Model?.AddressBar is not { } bar) return;

        switch (e.Key)
        {
            case Key.Enter:
                bar.Commit();
                Browser.Focus();
                e.Handled = true;
                break;
            case Key.Escape:
                bar.Cancel();
                Browser.Focus();
                e.Handled = true;
                break;
            case Key.Down when bar.IsOffering:
                bar.MoveSelection(1);
                e.Handled = true;
                break;
            case Key.Up when bar.IsOffering:
                bar.MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.Delete when e.KeyModifiers == KeyModifiers.Shift && bar.Selected is { IsVisited: true } chosen:
                bar.RemoveSuggestion(chosen);
                e.Handled = true;
                break;
        }
    }

    /// <summary>A click on a suggestion goes there — not one on its button, which takes the page out of the history.</summary>
    private void OnSuggestionTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        if (Model?.AddressBar is not { } bar || SuggestionList.SelectedItem is not WebSuggestion) return;

        bar.Commit();
        Browser.Focus();
    }

    /// <summary>A suggestion's cross: its page taken out of the history.</summary>
    private void OnRemoveSuggestion(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: WebSuggestion suggestion }) Model?.AddressBar.RemoveSuggestion(suggestion);
        e.Handled = true;
    }

    /// <summary>Pictures the page just loaded for the context preview. The next navigation cancels it, so a slow capture of the
    /// old page never lands over the new one.</summary>
    private async void TakeSnapshot(HtmlViewModel model)
    {
        CancelSnapshot();
        var cts = _snapshotCts = new CancellationTokenSource();
        try { await model.TakeSnapshotAsync(cts.Token); }
        catch (OperationCanceledException) { /* a newer page, or the tab closed */ }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
        {
            // The browser went away mid-capture; the last snapshot stands.
        }
    }

    private void CancelSnapshot()
    {
        _snapshotCts?.Cancel();
        _snapshotCts?.Dispose();
        _snapshotCts = null;
    }

    /// <summary>
    /// Hides the browser while a shell overlay covers the page, and shows it after: it is a native window, drawn over everything
    /// in the app's window, so the overlay could not show otherwise.
    /// </summary>
    void IAirspaceContent.SetCoveredByOverlay(bool covered)
    {
        if (Model is { } model) model.IsCovered = covered;
    }

    /// <summary>Ends the tab's browser when the tab closes: let go of where it was held off screen, or taken out of the window.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        CancelSnapshot();
        PutPageBack(closeWindow: true);
        if (Model is { } model)
        {
            model.FindBar.PropertyChanged -= OnFindBarChanged;
            if (ReferenceEquals(model.Live, _browser)) model.Live = null;
        }
        _browser?.Dispose();

        if (_held is { } held)
        {
            _held = null;
            LetGoOfHeld(held);
        }
        else if (Browser.Parent is Panel panel)
        {
            panel.Children.Remove(Browser);
        }
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Lets go of the browser a closed tab held. Avalonia ends a held browser when its hold is let go of where it is attached nowhere — and
    /// it ends it after an await that comes back on another thread, where WebView2 answers nothing but "called from the wrong thread", so the
    /// browser would be ended off its thread and the failure left on a task nobody awaits. So the browser is carried, out of sight, into the
    /// window its tab was in, the hold let go of there — where Avalonia keeps it — and only then taken out, which ends it on this thread as
    /// any browser leaving a window is ended. A window already gone took its browsers with it, so only the hold is left to let go of.
    /// </summary>
    private async void LetGoOfHeld(IAsyncDisposable held)
    {
        if (_window is not { IsVisible: true } window || OverlayLayer.GetOverlayLayer(window) is not { } layer)
        {
            try { await held.DisposeAsync(); }
            catch (COMException) { /* the browser went with its window; the hold has nothing left to end */ }
            return;
        }

        // Out of sight, and still the page's: what the browser binds to is the page's model wherever it stands, as in the full-screen window.
        var keeping = new Panel { DataContext = Model, IsVisible = false, IsHitTestVisible = false };
        if (Browser.Parent is Panel panel) panel.Children.Remove(Browser);
        keeping.Children.Add(Browser);
        layer.Children.Add(keeping);
        try { await held.DisposeAsync(); }
        finally { layer.Children.Remove(keeping); }
    }
}
