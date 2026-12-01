using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Rtf.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Common.Dropping;
using Nexaflow.Visuals.Common.Viewing;
using Nexaflow.Visuals.Text.Surface;

namespace Nexaflow.Features.Rtf.Views;

/// <summary>
/// The rich-text page: the document drawn on its own paper by the shared surface, read-only, with the match strip a
/// search fills beside it. The view-model reads the file; this hands the surface's own search to it, sends the links the
/// document holds to the shell, and tells it when the page is off screen so a change to the file waits until it is back.
/// </summary>
[ViewFor(typeof(RtfViewModel))]
public partial class RtfView : UserControl
{
    private readonly RtfViewModel _vm;

    public RtfView(RtfViewModel vm)
    {
        InitializeComponent();

        // Copying this page's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
        _vm = vm;

        // Set before the binding first draws the document, so a picture written relative to it shows from the start.
        Document.Pictures = vm.Pictures;
        DataContext = vm;

        // A link out of the document is the shell's to route. Unhandled leaves it to open the way any other link does.
        Document.LinkNavigate += (_, e) => e.Handled = vm.FollowLink(e.Url);

        // Search collaboration: the surface finds and lights up its own drawn words.
        vm.FindInDocument = matcher =>
        {
            Document.Find(matcher.Occurrences);
            return RenderedMatch.All(Document.Found.Count, Document.Preview);
        };
        vm.StepDocument = Document.Step;
        vm.ClearDocument = Document.Stop;
        vm.DocumentMarkPositions = Document.SearchMarkPositions;

        // Ctrl+wheel zooms the document. Preview, so it beats the surface's own scrolling; a plain wheel still scrolls.
        PreviewMouseWheel += (_, e) => e.Handled = vm.Zoom.TryWheel(e);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _vm.PropertyChanged += OnViewModelChanged;

        if (!_vm.IsLoaded) await _vm.LoadAsync();
        _vm.OnScreen(true);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _vm.PropertyChanged -= OnViewModelChanged;
        _vm.OnScreen(false);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RtfViewModel.MiniMapMarks)) MiniMapCanvas.Marks = _vm.MiniMapMarks;
    }
}
