using System;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Nexaflow.Features.Code.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Editing;
using Nexaflow.Visuals.Common.Dropping;
using Nexaflow.Visuals.Common.Viewing;
using Nexaflow.Visuals.Text.Surface;

namespace Nexaflow.Features.Code.Views;

/// <summary>
/// "As Code" page: the file written in on the left — toolbar, the text surface, status bar — a markdown code-intelligence panel on the
/// right, a draggable splitter between, and a collapse/reopen toggle. The surface draws the view-model's document through the
/// view-model's editor, so the caret, what is picked out and what a search found are the page's; this view only shows or hides the
/// line numbers, hands the minimap its ticks and opens the command popups. The panel regenerates (debounced) as the buffer changes, and its links
/// drive navigation — same-file member links scroll the editor; other-file links open that file As Code.
/// </summary>
[ViewFor(typeof(CodeViewModel))]
public partial class CodeView : UserControl
{
    private readonly CodeViewModel _vm;
    private readonly DispatcherTimer _genTimer;
    private double _lastPanelWidth = 380;

    public CodeView(CodeViewModel vm)
    {
        InitializeComponent();

        // Copying and pasting in this page's text, as IO.Documents writes a copy and reads a paste.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
        NexaTextSurface.AddPastingHandler(this, (_, e) => e.Pasted = ContentClipboard.ReadAsync(ClipboardRouter.ClipboardFor(this)));

        _vm = vm;

        Md.LinkNavigate += (_, e) => e.Handled = OnLink(e.Url);
        Md.Pictures = vm.Pictures;

        DataContext = vm;

        ShowLineNumbers();

        _genTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _genTimer.Tick += OnGenTick;

        vm.Document.Changed += OnDocumentChanged;
        vm.PropertyChanged      += OnVmPropertyChanged;

        ApplyPanelState();

        Loaded   += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        RestartGenTimer();
        await _vm.LoadAsync();
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e)
    {
        _genTimer.Stop();
        _genTimer.Tick           -= OnGenTick;
        _vm.Document.Changed -= OnDocumentChanged;
        _vm.PropertyChanged      -= OnVmPropertyChanged;
        _vm.Dispose();
    }

    private void OnDocumentChanged(object? sender, ContentSourceChange e) => RestartGenTimer();

    private void RestartGenTimer()
    {
        _genTimer.Stop();
        _genTimer.Start();
    }

    private void OnGenTick(object? sender, EventArgs e)
    {
        _genTimer.Stop();
        _vm.RegenerateIntelligence();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CodeViewModel.MiniMapMarks)) MiniMapCanvas.Marks = _vm.MiniMapMarks;
        if (e.PropertyName == nameof(CodeViewModel.ShowLineNumbers)) ShowLineNumbers();

        if (e.PropertyName is nameof(CodeViewModel.PanelVisible)
                           or nameof(CodeViewModel.HasIntelligence)
                           or nameof(CodeViewModel.IsPanelOpen))
            ApplyPanelState();
    }

    private void ApplyPanelState()
    {
        // Remember the user's dragged width before collapsing.
        if (PanelHost.Visibility == Visibility.Visible && PanelColumn.Width.IsAbsolute && PanelColumn.Width.Value > 1)
            _lastPanelWidth = PanelColumn.Width.Value;

        if (_vm.PanelVisible)
        {
            PanelHost.Visibility    = Visibility.Visible;
            Splitter.Visibility     = Visibility.Visible;
            ReopenButton.Visibility = Visibility.Collapsed;
            PanelColumn.Width       = new GridLength(_lastPanelWidth);
        }
        else if (_vm.HasIntelligence)   // collapsed, but a map is available — show the reopen tab
        {
            PanelHost.Visibility    = Visibility.Collapsed;
            Splitter.Visibility     = Visibility.Collapsed;
            ReopenButton.Visibility = Visibility.Visible;
            PanelColumn.Width       = GridLength.Auto;
        }
        else                            // nothing to show — editor fills the width
        {
            PanelHost.Visibility    = Visibility.Collapsed;
            Splitter.Visibility     = Visibility.Collapsed;
            ReopenButton.Visibility = Visibility.Collapsed;
            PanelColumn.Width       = new GridLength(0);
        }
    }

    /// <summary>The line numbers in the surface's margin, or not, as the toolbar's toggle says — the margin is the surface's, not bound.</summary>
    private void ShowLineNumbers()
    {
        var shown = Surface.LeadingMargins.Contains(LineNumbers);

        if (_vm.ShowLineNumbers && !shown) Surface.LeadingMargins.Add(LineNumbers);
        else if (!_vm.ShowLineNumbers && shown) Surface.LeadingMargins.Remove(LineNumbers);
    }

    // Opens the footer's "Lines" command popup above the status-bar button.
    private void LineCommandsButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Top;
            menu.IsOpen = true;
        }
    }

    // Opens a command group's dropdown below its toolbar button.
    private void CommandGroupButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    /// <summary>Handles a clicked intelligence link (a <c>file:</c> URL, optionally with an <c>#ast=</c> member
    /// fragment). Returns true to mark it handled so the renderer doesn't fall back to the OS browser.</summary>
    private bool OnLink(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.IsFile) return false;

        string? ast = null;
        const string key = "#ast=";
        if (uri.Fragment.StartsWith(key, StringComparison.Ordinal))
            ast = Uri.UnescapeDataString(uri.Fragment[key.Length..]);

        var target = uri.LocalPath;
        if (ast is not null && PathsEqual(target, _vm.FilePath))
        {
            _vm.NavigateToAst(ast);
            return true;
        }

        _vm.OpenCode(target, ast);
        return true;
    }

    private static bool PathsEqual(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }
}
