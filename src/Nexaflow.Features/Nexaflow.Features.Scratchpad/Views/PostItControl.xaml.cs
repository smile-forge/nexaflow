using Nexaflow.Features.Scratchpad.Converters;
using Nexaflow.Features.Scratchpad.Services;
using Nexaflow.Features.Scratchpad.ViewModels;
using Nexaflow.Visuals.Text.Surface;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Nexaflow.Interaction;
using Nexaflow.Markdown.Editing;
using Nexaflow.Visuals.Common.Dropping;
using Nexaflow.Localization;
using Nexaflow.Markdown.Engine;
using Nexaflow.IO.Documents;
using System.Threading.Tasks;

namespace Nexaflow.Features.Scratchpad.Views;

public partial class PostItControl : System.Windows.Controls.UserControl, IDropTarget
{
    private PostItViewModel Vm => (PostItViewModel)DataContext;

    // ── Drag (move) state ─────────────────────────────────────────────────
    private bool   _isDragging;
    private Point  _dragStart;   // canvas coords
    private double _noteStartX;
    private double _noteStartY;

    // ── Resize state ──────────────────────────────────────────────────────
    private bool   _isResizing;
    private string _resizeEdge = string.Empty;
    private Point  _resizeStart;  // canvas coords
    private double _resizeStartX;
    private double _resizeStartY;
    private double _resizeStartW;
    private double _resizeStartH;

    // ── Rotate state ──────────────────────────────────────────────────────
    private bool   _isRotating;
    private double _rotateStartAngle;
    private double _rotateStartMouseAngle;

    private static readonly ShapeToClipConverter _clipConverter = new();

    public PostItControl()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        SizeChanged        += OnSizeChanged;

        // A clicked link (file path or URL) is dispatched by the shell to whichever feature
        // claims it; if none does, returning false lets the renderer open it in the OS browser.
        Editor.LinkNavigate += (_, e) => e.Handled = Vm.OpenUrl?.Invoke(e.Url) ?? false;

        // Dropping an image / file / url / text onto a note inserts it as a block at the drop point.
        // The editor is the target for words over itself; the note is for everything else and everywhere else on it
        // (header, grips). Both insert a block rather than letting the board make a new post-it.
        // A picture, a file or a link is this note's to say what it comes to; where it goes is the editor's.
        Editor.Dropping += OnContentDropped;
        Editor.Pasting += OnContentPasted;
    }

    // ── Drag-and-drop onto the note ───────────────────────────────────────

    public IReadOnlyList<string> AcceptedKinds => DroppedMedia.Kinds;

    public DropOffer? OfferDrop(DropRequest request)
        => new(DropEffect.Copy, Str.Get(request.Payload.CarriesFiles() || request.Payload.Contains(DragKinds.Image)
                                            ? "Scratchpad.Drop.AttachToNote"
                                            : "Scratchpad.Drop.InsertInNote"));

    public Task AcceptDropAsync(DropRequest request)
    {
        Editor.DropContent(request.Payload, TranslatePoint(new Point(request.At.X, request.At.Y), Editor));
        return Task.CompletedTask;
    }

    /// <summary>What was dragged in, said as the markdown this note keeps it as — the editor writes it where it was let go.</summary>
    private void OnContentDropped(object? sender, ContentDroppingEventArgs e)
    {
        if (e.Handled || Markdowned(e.Data) is not { Length: > 0 } markdown) return;

        e.Markdown = markdown;
        e.Handled = true;
    }

    /// <summary>A paste into the note: what is on the clipboard, read when it comes (<see cref="PastedAsync"/>).</summary>
    private void OnContentPasted(object? sender, ContentPastingEventArgs e) => e.Pasted = PastedAsync();

    /// <summary>
    /// What a paste into the note comes to: a picture, a file or a link kept with the note and shown in it, or else the words and
    /// Markdown on the clipboard. Null where nothing on it is either, or it could not be read.
    /// </summary>
    private async Task<ContentPaste?> PastedAsync()
    {
        if (ClipboardRouter.ClipboardFor(this) is not { } clipboard) return null;

        IDragPayload data;
        try { data = await clipboard.ReadAsync([.. DroppedMedia.Kinds, .. ContentClipboard.Kinds]); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { return null; }

        bool rich = DroppedMedia.TryGetSingleUrl(data, out _)
                 || data.CarriesFiles()
                 || data.Contains(DragKinds.Image);

        if (rich && Markdowned(data) is { Length: > 0 } markdown) return new ContentPaste(string.Empty, markdown);

        var read = ContentClipboard.Read(data);
        return read.Words.Length > 0 || read.Markdown.Length > 0 ? read : null;
    }

    /// <summary>
    /// What <paramref name="data"/> comes to in this note's markdown — a link as itself, anything else saved beside the note and
    /// written as a reference to it. Null where it is nothing this note keeps.
    ///
    /// <para>
    /// A link is fetched for its title and description after the fact, and what comes back is written over the bare link in this
    /// note's own text (<see cref="Previewed"/>) — by then the reader may have typed anywhere, and where the caret is is the
    /// editor's business, not this one's.
    /// </para>
    /// </summary>
    private string? Markdowned(IDragPayload data)
    {
        if (!DroppedMedia.TryGetSingleUrl(data, out var url)) return DropToMarkdown(data);

        Vm.RequestUrlPreview?.Invoke(url, md => Previewed(url, md));
        return url;
    }

    /// <summary>Writes <paramref name="markdown"/> over the one bare <paramref name="url"/> in the note, which the note's surface shows as it is written.</summary>
    private void Previewed(string url, string markdown)
    {
        var text = Vm.Content ?? string.Empty;
        var at = text.IndexOf(url, System.StringComparison.Ordinal);
        if (at < 0) return;

        Vm.Document.Write(ContentChange.Write(at, url.Length, markdown));
    }

    /// <summary>Builds the markdown block(s) for dropped/pasted content: images are copied into this
    /// note's attachment folder and embedded; files/folders become links, kept in that folder where they came as content
    /// only; text is inserted as-is.</summary>
    private string? DropToMarkdown(IDragPayload data)
    {
        var dir = Vm.AttachmentDirectory;

        if (data.CarriesFiles())
        {
            bool contentOnly = !data.Contains(DragKinds.Files);
            var blocks = new List<string>();
            foreach (var f in data.FilesOnDisk())
            {
                if (DroppedMedia.IsImageFile(f) && dir is not null && DroppedMedia.CopyImageInto(f, dir) is { } name)
                    blocks.Add(DroppedMedia.EmbedMarkdown(name));
                else if (contentOnly && dir is not null && DroppedMedia.KeepIn(f, dir) is { } kept)
                    blocks.Add(DroppedMedia.FileLinkMarkdown(kept));
                else
                    blocks.Add(DroppedMedia.FileLinkMarkdown(f));
            }
            if (blocks.Count > 0) return string.Join("\n\n", blocks);
        }

        if (dir is not null && data.Image() is { } png && DroppedMedia.SaveImageInto(png, dir) is { } pictureName)
            return DroppedMedia.EmbedMarkdown(pictureName);

        return ContentClipboard.Read(data).Markdown is { Length: > 0 } read ? read : null;   // text / url inserted as-is
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is PostItViewModel old)
            old.PropertyChanged -= OnVmPropertyChanged;

        if (e.NewValue is PostItViewModel vm)
        {
            vm.PropertyChanged += OnVmPropertyChanged;
            MigrateLegacyContent(vm);
            UpdateClip();
            UpdateTail();

            if (vm.StartInEdit)
            {
                vm.StartInEdit = false;
                Dispatcher.BeginInvoke(() => Editor.BeginEdit(),
                    System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }
    }

    /// <summary>Paints (or clears) the page search's matches inside this note's body. The view-model has no
    /// document to paint and the editor has no idea what a page search is, so the control is what joins
    /// them — the same rendered-text painter the markdown viewer and the email body use.</summary>
    private void ApplySearchHighlight(PostItViewModel vm)
    {
        if (vm.SearchMatcher is { } matcher) Editor.Find(matcher.Occurrences);
        else                                 Editor.Stop();
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PostItViewModel.SearchMatcher):
                if (sender is PostItViewModel searched) ApplySearchHighlight(searched);
                break;

            case nameof(PostItViewModel.Shape):
            case nameof(PostItViewModel.Width):
            case nameof(PostItViewModel.Height):
                UpdateClip();
                UpdateTail();
                break;
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateClip();
        UpdateTail();
    }

    private void UpdateClip()
    {
        if (DataContext is not PostItViewModel vm) return;
        var clip = _clipConverter.Convert(
            [vm.Shape, vm.Width, vm.Height],
            typeof(Geometry), parameter: null!,
            System.Globalization.CultureInfo.InvariantCulture)
            as Geometry;
        RootGrid.Clip = clip;
    }

    // Builds the speech-bubble tail that hangs below the body's bottom edge. The tail
    // overlaps a few px up into the body so there's no seam (the body is drawn on top).
    private void UpdateTail()
    {
        if (DataContext is not PostItViewModel vm ||
            vm.Shape != "SpeechBubble" || vm.Width <= 0 || vm.Height <= 0)
        {
            TailPath.Visibility = Visibility.Collapsed;
            TailPath.Data       = null;
            return;
        }

        double w = vm.Width, h = vm.Height;
        double depth   = Math.Min(20, h * 0.14);
        const double overlap = 3;

        // Tail leaning left: apex sits left of its base → "slightly angled".
        double baseLeft  = w * 0.30;
        double baseRight = w * 0.42;
        double apexX     = w * 0.22;
        double apexY     = h + depth;

        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(baseLeft, h - overlap), isFilled: true, isClosed: true);
            c.LineTo(new Point(baseRight, h - overlap), true, false);
            c.LineTo(new Point(apexX, apexY),           true, false);
        }
        g.Freeze();

        TailPath.Data       = g;
        TailPath.Visibility = Visibility.Visible;
    }

    // ── Legacy content migration ──────────────────────────────────────────

    /// <summary>
    /// Notes created before the markdown switch stored serialized RichTextBox XAML.
    /// Convert such content to plain text once, in place, so the editor shows text
    /// rather than raw markup.
    /// </summary>
    private static void MigrateLegacyContent(PostItViewModel vm)
    {
        var content = vm.Content;
        if (!string.IsNullOrEmpty(content) &&
            content.TrimStart().StartsWith("<Section", StringComparison.Ordinal) &&
            XamlToPlainText(content) is string migrated)
        {
            vm.Content = migrated;
        }
    }

    private static string? XamlToPlainText(string xaml)
    {
        try
        {
            var doc   = new FlowDocument();
            var range = new TextRange(doc.ContentStart, doc.ContentEnd);
            using var ms = new MemoryStream(Encoding.UTF8.GetBytes(xaml));
            range.Load(ms, DataFormats.Xaml);
            return new TextRange(doc.ContentStart, doc.ContentEnd).Text.TrimEnd();
        }
        catch { return null; }
    }

    // ── Header right-click → delegate to ScratchpadView-level ribbon ──────
    // The ribbon lives in ScratchpadView (above any transform) so it always
    // appears horizontal regardless of the note's rotation.

    private void Header_RightClick(object sender, MouseButtonEventArgs e)
    {
        var sv = FindAncestor<ScratchpadView>();
        if (sv == null) return;
        // Pass screen-device coordinates; ScratchpadView converts to logical pixels
        var screenPos = PointToScreen(e.GetPosition(this));
        sv.ShowNoteRibbon(Vm, screenPos);
        e.Handled = true;
    }

    // ── Header drag ───────────────────────────────────────────────────────

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        _isDragging = true;
        var canvas  = FindAncestor<Canvas>();
        _dragStart  = canvas != null ? e.GetPosition(canvas) : e.GetPosition(Parent as UIElement);
        _noteStartX = Vm.X;
        _noteStartY = Vm.Y;
        ((UIElement)sender).CaptureMouse();
        Vm.BringToFrontCommand.Execute(null);
        e.Handled = true;
    }

    private void Header_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging) return;
        var canvas = FindAncestor<Canvas>();
        var pos    = canvas != null ? e.GetPosition(canvas) : e.GetPosition(Parent as UIElement);
        Vm.X = _noteStartX + (pos.X - _dragStart.X);
        Vm.Y = _noteStartY + (pos.Y - _dragStart.Y);
        e.Handled = true;
    }

    private void Header_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        ((UIElement)sender).ReleaseMouseCapture();
        e.Handled = true;
    }

    // ── Resize ────────────────────────────────────────────────────────────

    private void Resize_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        _isResizing   = true;
        _resizeEdge   = ((FrameworkElement)sender).Tag as string ?? "SE";
        var canvas    = FindAncestor<Canvas>();
        _resizeStart  = canvas != null ? e.GetPosition(canvas) : e.GetPosition(Parent as UIElement);
        _resizeStartX = Vm.X;
        _resizeStartY = Vm.Y;
        _resizeStartW = Vm.Width;
        _resizeStartH = Vm.Height;
        ((UIElement)sender).CaptureMouse();
        Vm.BringToFrontCommand.Execute(null);
        e.Handled = true;
    }

    private void Resize_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isResizing) return;
        var canvas = FindAncestor<Canvas>();
        var pos    = canvas != null ? e.GetPosition(canvas) : e.GetPosition(Parent as UIElement);
        var start  = new NoteRect(_resizeStartX, _resizeStartY, _resizeStartW, _resizeStartH);

        var rect = PostItGeometry.Resize(_resizeEdge, Vm.Rotation, start,
                                         pos.X - _resizeStart.X, pos.Y - _resizeStart.Y);

        Vm.Width  = rect.Width;
        Vm.Height = rect.Height;
        Vm.X      = rect.X;
        Vm.Y      = rect.Y;

        e.Handled = true;
    }

    private void Resize_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isResizing) return;
        _isResizing = false;
        ((UIElement)sender).ReleaseMouseCapture();
        e.Handled = true;
    }

    // ── Rotate ────────────────────────────────────────────────────────────

    private void RotateHandle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        _isRotating       = true;
        _rotateStartAngle = Vm.Rotation;
        var canvas = FindAncestor<Canvas>();
        if (canvas != null)
        {
            var center = new Point(Vm.X + Vm.Width / 2, Vm.Y + Vm.Height / 2);
            var mouse  = e.GetPosition(canvas);
            _rotateStartMouseAngle = Math.Atan2(mouse.Y - center.Y, mouse.X - center.X) * (180.0 / Math.PI);
        }
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void RotateHandle_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isRotating) return;
        var canvas = FindAncestor<Canvas>();
        if (canvas == null) return;
        var center       = new Point(Vm.X + Vm.Width / 2, Vm.Y + Vm.Height / 2);
        var mouse        = e.GetPosition(canvas);
        var currentAngle = Math.Atan2(mouse.Y - center.Y, mouse.X - center.X) * (180.0 / Math.PI);
        Vm.Rotation      = _rotateStartAngle + (currentAngle - _rotateStartMouseAngle);
        e.Handled        = true;
    }

    private void RotateHandle_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isRotating) return;
        _isRotating = false;
        ((UIElement)sender).ReleaseMouseCapture();
        e.Handled = true;
    }

    // ── Timer badge ───────────────────────────────────────────────────────

    private void TimerBadge_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            e.Handled = true;
    }

    private void TimerBadge_Click(object sender, MouseButtonEventArgs e)
    {
        Vm.TogglePinCommand.Execute(null);
        e.Handled = true;
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private T? FindAncestor<T>() where T : DependencyObject
    {
        DependencyObject? current = this;
        while (current != null)
        {
            current = VisualTreeHelper.GetParent(current);
            if (current is T match) return match;
        }
        return null;
    }
}
