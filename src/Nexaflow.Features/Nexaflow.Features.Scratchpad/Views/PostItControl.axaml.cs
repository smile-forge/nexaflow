using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;

using Nexaflow.Features.Scratchpad.Services;
using Nexaflow.Features.Scratchpad.ViewModels;
using Nexaflow.Interaction;
using Nexaflow.Localization;
using Nexaflow.Markdown.Engine;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Scratchpad.Views;

/// <summary>
/// Draws a <see cref="PostItViewModel"/>: one note on the board. What it keeps here is only what is the pointer's and the paint's — moving
/// the note by its header or bottom grip, turning it by its knob, sizing it by an edge, the paper and header in the note's colour from the
/// theme, the outline cut to its shape — and what joins the note's words to the page: a drop or a paste written where it lands, a link
/// opened through the shell, a page search painted in. What a drop or a paste <em>comes to</em> is the view-model's.
/// </summary>
public partial class PostItControl : UserControl, IDropTarget
{
    /// <summary>A note's rotation as the turn it is drawn with, about its middle.</summary>
    public static readonly IValueConverter Turned = new FuncValueConverter<double, ITransform>(angle => new RotateTransform(angle));

    /// <summary>Raised on the note, and up to the board, when its header asks for the ribbon of colours, shapes and order.</summary>
    public static readonly RoutedEvent<RoutedEventArgs> RibbonRequestedEvent =
        RoutedEvent.Register<PostItControl, RoutedEventArgs>(nameof(RibbonRequested), RoutingStrategies.Bubble);

    public event EventHandler<RoutedEventArgs> RibbonRequested
    {
        add => AddHandler(RibbonRequestedEvent, value);
        remove => RemoveHandler(RibbonRequestedEvent, value);
    }

    /// <summary>What a press on the note's chrome has begun: a move, a turn, or a resize by the named side.</summary>
    private enum Gesture { None, Move, Turn, Resize }

    private Gesture _gesture;
    private Point _pressedAt;                 // on the board
    private NoteRect _startRect;
    private double _startRotation;
    private double _startPointerAngle;
    private string _edge = string.Empty;

    private PostItViewModel? _note;
    private IDisposable? _paperBinding, _headerBinding, _tailBinding;
    private bool _editWhenLoaded;

    public PostItControl()
    {
        InitializeComponent();

        foreach (var edge in Edges.Children)
        {
            edge.PointerPressed     += Resize_PointerPressed;
            edge.PointerMoved       += Resize_PointerMoved;
            edge.PointerReleased    += Grip_PointerReleased;
            edge.PointerCaptureLost += Grip_PointerCaptureLost;
        }

        // A clicked link is the shell's to open, by whichever feature claims it; one nobody claims the surface opens in the browser.
        Editor.LinkNavigate += (_, e) => e.Handled = _note?.OpenUrl?.Invoke(e.Url) ?? false;

        // A drop or a paste on the words is written where it lands; what it comes to is the note's to say.
        Editor.Dropping += OnContentDropped;
        Editor.Pasting  += OnContentPasted;

        SizeChanged += (_, _) => CutToShape();
        Loaded      += (_, _) => BeginEditIfAsked();
    }

    private PostItViewModel Note => _note ?? throw new InvalidOperationException("A note's control is drawn only for a note.");

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_note is not null) _note.PropertyChanged -= OnNoteChanged;
        _note = DataContext as PostItViewModel;
        if (_note is null) return;

        _note.PropertyChanged += OnNoteChanged;
        Colour();
        CutToShape();
        Search();

        if (_note.StartInEdit)
        {
            _note.StartInEdit = false;
            _editWhenLoaded = true;
            BeginEditIfAsked();
        }
    }

    /// <summary>A freshly made empty note opens ready to type in, once it is on the board.</summary>
    private void BeginEditIfAsked()
    {
        if (!_editWhenLoaded || !IsLoaded) return;
        _editWhenLoaded = false;
        Editor.BeginEdit();
    }

    private void OnNoteChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PostItViewModel.Color):
                Colour();
                break;
            case nameof(PostItViewModel.Shape):
            case nameof(PostItViewModel.Width):
            case nameof(PostItViewModel.Height):
                CutToShape();
                break;
            case nameof(PostItViewModel.SearchMatcher):
                Search();
                break;
        }
    }

    // ── Paint ─────────────────────────────────────────────────────────────

    /// <summary>
    /// The paper, the header and the tail in the note's colour, followed from the theme's <c>PostIt.&lt;colour&gt;.*</c> tokens — so a theme
    /// switch repaints every note at once, as it does anything named by a dynamic resource.
    /// </summary>
    private void Colour()
    {
        _paperBinding?.Dispose();
        _headerBinding?.Dispose();
        _tailBinding?.Dispose();

        var fill = $"PostIt.{Note.Color}.Fill";
        _paperBinding  = Paper.Bind(Shape.FillProperty, this.GetResourceObservable(fill));
        _headerBinding = Header.Bind(Border.BackgroundProperty, this.GetResourceObservable($"PostIt.{Note.Color}.Header"));
        _tailBinding   = Tail.Bind(Shape.FillProperty, this.GetResourceObservable(fill, EndStop));
    }

    /// <summary>
    /// The tail is a separate shape, so the body's gradient would start over on it and not meet the body. It meets the body at the body's
    /// bottom, where the gradient ends, so it is painted that end's colour, solid.
    /// </summary>
    private static object? EndStop(object? brush) =>
        brush is IGradientBrush { GradientStops.Count: > 0 } gradient
            ? new ImmutableSolidColorBrush(gradient.GradientStops.MaxBy(stop => stop.Offset)!.Color)
            : brush;

    /// <summary>The body cut to the note's shape, and the speech bubble's tail where it has one.</summary>
    private void CutToShape()
    {
        if (_note is null) return;

        Body.Clip = NoteOutline.Body(_note.Shape, _note.Width, _note.Height);
        var tail = NoteOutline.Tail(_note.Shape, _note.Width, _note.Height);
        Tail.Data = tail;
        Tail.IsVisible = tail is not null;
    }

    /// <summary>Paints a page search's matches in the note's words, or clears them. The view-model has no document to paint and the editor
    /// has no idea what a page search is, so the control is what joins them.</summary>
    private void Search()
    {
        if (Note.SearchMatcher is { } matcher) Editor.Find(matcher.Occurrences);
        else                                   Editor.Stop();
    }

    // ── The header's ribbon ───────────────────────────────────────────────

    /// <summary>A right-click on the header (or the menu key) asks the board for the ribbon; it is the board's, so it is drawn level whatever
    /// way this note is turned.</summary>
    private void Header_ContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        RaiseEvent(new RoutedEventArgs(RibbonRequestedEvent, this));
        e.Handled = true;
    }

    // ── Move, turn, resize ────────────────────────────────────────────────

    /// <summary>Where the pointer is on the board: on the canvas the notes are laid on, whose coordinates are the board's at any zoom.</summary>
    private Point OnBoard(PointerEventArgs e) => e.GetPosition(this.FindAncestorOfType<Canvas>() ?? (Visual?)this.GetVisualParent() ?? this);

    private bool Begin(Gesture gesture, object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return false;

        _gesture   = gesture;
        _pressedAt = OnBoard(e);
        _startRect = new NoteRect(Note.X, Note.Y, Note.Width, Note.Height);
        e.Pointer.Capture(sender as IInputElement ?? this);
        e.Handled = true;
        return true;
    }

    private void Move_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Begin(Gesture.Move, sender, e)) Note.BringToFrontCommand.Execute(null);
    }

    private void Move_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_gesture != Gesture.Move) return;

        var at = OnBoard(e);
        Note.X = _startRect.X + (at.X - _pressedAt.X);
        Note.Y = _startRect.Y + (at.Y - _pressedAt.Y);
        e.Handled = true;
    }

    private void Turn_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!Begin(Gesture.Turn, sender, e)) return;
        _startRotation     = Note.Rotation;
        _startPointerAngle = AngleFromMiddle(_pressedAt);
    }

    private void Turn_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_gesture != Gesture.Turn) return;

        Note.Rotation = _startRotation + (AngleFromMiddle(OnBoard(e)) - _startPointerAngle);
        e.Handled = true;
    }

    /// <summary>The pointer's bearing from the note's middle, in degrees — what the note turns by is how far that bearing moves.</summary>
    private double AngleFromMiddle(Point at)
    {
        var (cx, cy) = (Note.X + Note.Width / 2, Note.Y + Note.Height / 2);
        return Math.Atan2(at.Y - cy, at.X - cx) * (180.0 / Math.PI);
    }

    private void Resize_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!Begin(Gesture.Resize, sender, e)) return;
        _edge = (sender as Control)?.Tag as string ?? "SE";
        Note.BringToFrontCommand.Execute(null);
    }

    /// <summary>The note sized along its own axes, the corner opposite the one dragged held still on the board (<see cref="PostItGeometry"/>).</summary>
    private void Resize_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_gesture != Gesture.Resize) return;

        var at   = OnBoard(e);
        var rect = PostItGeometry.Resize(_edge, Note.Rotation, _startRect, at.X - _pressedAt.X, at.Y - _pressedAt.Y);
        Note.Width  = rect.Width;
        Note.Height = rect.Height;
        Note.X      = rect.X;
        Note.Y      = rect.Y;
        e.Handled = true;
    }

    private void Grip_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_gesture == Gesture.None) return;
        _gesture = Gesture.None;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void Grip_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => _gesture = Gesture.None;

    // ── Dropped on the note, or pasted into it ────────────────────────────

    public IReadOnlyList<string> AcceptedKinds => DroppedMedia.Kinds;

    /// <summary>A file or a picture is attached to the note; anything else is written into it.</summary>
    public DropOffer? OfferDrop(DropRequest request)
        => new(DropEffect.Copy, Str.Get(request.Payload.CarriesFiles() || request.Payload.Contains(DragKinds.Image)
                                            ? "Scratchpad.Drop.AttachToNote"
                                            : "Scratchpad.Drop.InsertInNote"));

    /// <summary>Whatever was let go over the note — its header, its grips, or its words — is written into its words where it was let go,
    /// rather than making a note of its own on the board.</summary>
    public Task AcceptDropAsync(DropRequest request)
    {
        Editor.DropContent(request.Payload, this.TranslatePoint(new Point(request.At.X, request.At.Y), Editor) ?? default);
        return Task.CompletedTask;
    }

    private void OnContentDropped(object? sender, ContentDroppingEventArgs e)
    {
        if (e.Handled || _note?.MarkdownFor(e.Data) is not { Length: > 0 } markdown) return;

        e.Markdown = markdown;
        e.Handled  = true;
    }

    private void OnContentPasted(object? sender, ContentPastingEventArgs e) => e.Pasted = PastedAsync();

    /// <summary>What is on the clipboard, read when the paste comes, as the note writes it; null where it holds nothing, or cannot be read.</summary>
    private async Task<ContentPaste?> PastedAsync()
    {
        if (_note is null || ClipboardRouter.ClipboardFor(this) is not { } clipboard) return null;

        IDragPayload data;
        try { data = await clipboard.ReadAsync([.. DroppedMedia.Kinds, .. Nexaflow.IO.Documents.ContentClipboard.Kinds]); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { return null; }

        return _note.PasteOf(data);
    }
}
