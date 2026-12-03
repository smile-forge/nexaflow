using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Prose;
using Nexaflow.Visuals.Text.Editing;

using System.Windows.Media;
using Nexaflow.Markdown.Engine.Stages;
using Nexaflow.Visuals.Common.Theming;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Text.Painting;
using Nexaflow.Markdown.Editing;
using System.Windows.Threading;
using System.Collections.ObjectModel;
using System.Windows.Controls.Primitives;
using System.Windows.Automation.Peers;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine.Prose;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Pdf;

namespace Nexaflow.Visuals.Text.Surface;

/// <summary>
/// Markdown, shown and written in: the one control a document is put on, wherever it is put.
///
/// <para>
/// <strong>Two things decide what it is.</strong> <see cref="IsReadOnly"/> — a reply from the assistant is only read,
/// a document open in its own tab is written in — and <see cref="WrittenIn"/>, which makes it content in one language
/// rather than a document: the Solver's formula field is this control holding nothing but LaTeX. Everything
/// else is how it is drawn and what the host is told.
/// </para>
/// <para>
/// <strong>One element, not one per block.</strong> Everything in the document is pieces of a single laid tree — the
/// prose, the diagrams, the tunes — so a drag runs from a word into a chart without anything forwarding gestures between
/// controls, a search looks in one place, and the caret goes from a sentence into a formula by the same arrow key it
/// moves along the sentence with.
/// </para>
/// <para>
/// <strong>It says what things mean and the host does them.</strong> Copying, pasting, saving a picture and following a
/// link out of the document are raised — copying and pasting as routed events the application handles once
/// (<see cref="CopyingEvent"/>, <see cref="PastingEvent"/>), the rest as verbs (<see cref="ILayoutActions"/>) — rather than
/// done here: a clipboard, a file and a browser are the application's, shared with everything else in the window. What
/// is this control's is what only it can know — where in the document something is, what is on the page, and what was
/// written, so that it can be taken back.
/// </para>
/// </summary>
public sealed partial class NexaTextSurface : UserControl, IContentEvents
{
    /// <summary>Where the page is drawn, with the bars that scroll the engine's view of it beside and under it.</summary>
    private readonly Grid _page;

    /// <summary>
    /// What the element stands in on the page, cutting off what it paints round the view — a screen above and below, slid under it as the view
    /// moves until it is painted again.
    /// </summary>
    private readonly Border _frame = new() { ClipToBounds = true };

    /// <summary>The bar that scrolls the view down the page.</summary>
    private readonly ScrollBar _down;

    /// <summary>The bar that slides the view along lines kept whole.</summary>
    private readonly ScrollBar _across;
    private readonly TextBlock _prompt;

    private readonly ShownArea _shown;
    /// <summary>What the element now on the page is drawn in.</summary>
    private LayoutStyle? _drawnIn;

    /// <summary>
    /// What lays the document out, for as long as this shows one: what it read, the blocks that read as they did, and what the
    /// reader opened in each diagram outlive every element made to show it.
    /// </summary>
    private readonly ContentEngine _engine = new(WpfMedium.OnThisThread, WpfStyles.Dark, new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher))
    {
        PaperStyle = WpfStyles.Light,
    };

    public NexaTextSurface()
    {
        Focusable = true;
        FocusVisualStyle = null;
        Background = Brushes.Transparent;

        // What the engine says happened, said again to the page.
        _engine.SourceChanged += (_, change) => Written(change);
        _engine.Changed += Told;
        Commanding();

        // And everything it asks of whatever shows the content, which is this: see IContentEvents.
        _engine.Events = this;

        // Over the document rather than in it, where the first thing written will go, and never in the way of a press.
        _prompt = new TextBlock
        {
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            TextWrapping = TextWrapping.Wrap,
        };
        _prompt.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        // The bars stand for the engine's view: moved, they move it; and it moving sets them (Synced).
        _down = new ScrollBar { Orientation = Orientation.Vertical, Visibility = Visibility.Collapsed, Focusable = false };
        _across = new ScrollBar { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed, Focusable = false };
        Grid.SetColumn(_down, 1);
        Grid.SetRow(_across, 1);

        _page = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
            RowDefinitions = { new RowDefinition(), new RowDefinition { Height = GridLength.Auto } },
            Children = { _frame, _down, _across },
        };

        // The page sized again is laid in its width while it slides sideways; and, shown whole, it is told all of it is on screen.
        _page.SizeChanged += (_, args) =>
        {
            if (args.WidthChanged) Slid();
            Shows(_shown);
            Synced();
        };
        _page.PreviewMouseWheel += Wheeled;

        _shown = new ShownArea(this, Drawn);
        _frame.Child = _shown;
        _asked = Asked();
        Reshown();

        _down.ValueChanged += (_, args) =>
        {
            if (!_syncing) _engine.View.ScrollTo(args.NewValue);
        };
        _across.ValueChanged += (_, args) =>
        {
            if (!_syncing) _engine.View.SlideTo(args.NewValue);
        };

        // The page between what stands beside it on either side, each stack in the order it stands outward from the page.
        Grid.SetColumn(_page, 1);
        Grid.SetColumn(_prompt, 1);
        Grid.SetColumn(_trailing, 2);
        LeadingMargins.CollectionChanged += (_, _) => Stood(_leading, LeadingMargins.Reverse());
        TrailingMargins.CollectionChanged += (_, _) => Stood(_trailing, TrailingMargins);

        base.Content = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
            Children = { _leading, _page, _prompt, _trailing },
        };

        PreviewMouseLeftButtonDown += (_, _) =>
        {
        if (!IsKeyboardFocusWithin) Focus();
        };

    }

    /// <summary>
    /// What the engine says changed, done here: the caret kept in sight; the margins and the page above told the content was laid again, or that
    /// a slower reading landed; the outline said to have changed. The engine keeps the view: where it moves — scrolled, brought to a place, held
    /// still while what stands above the reader comes to its height — the bars, the margins and the page above are told. Content shown whole
    /// inside something that scrolls it has no view of its own, and a place brought onto it is brought by whatever holds it, which is not held to
    /// where it was meanwhile. And a line the view of the document asks for is scrolled to.
    /// </summary>
    private void Told(object? sender, ContentChanges changes)
    {
        if (changes.Has(ContentChanged.Caret)) Reveal();
        if (changes.Has(ContentChanged.Laid)) Laid();
        if (changes.Has(ContentChanged.Reread)) RaiseEvent(new RoutedEventArgs(RereadEvent, this));
        if (changes.Has(ContentChanged.Outline)) Outlined();
        if (changes.Has(ContentChanged.View)) Synced();
        if (changes.Has(ContentChanged.Revealed) && !_engine.View.Scrolls) PageMoving();
        if (changes.Has(ContentChanged.Line)) ScrollToLine(changes.Line.Line, changes.Line.Place);
    }

    /// <summary>Whether the bars are being set from the engine's view, so their moving is not taken as the reader moving them.</summary>
    private bool _syncing;

    /// <summary>Whether this scrolls itself, and when its bar shows.</summary>
    private ScrollBarVisibility _vertical = ScrollBarVisibility.Disabled;

    /// <summary>Whether this slides sideways, and when its bar shows.</summary>
    private ScrollBarVisibility _horizontal = ScrollBarVisibility.Disabled;

    /// <summary>
    /// The bars, the margins and the page above told where the engine's view now stands — after it moved, was sized again, or the content
    /// under it was laid again and it was kept inside it.
    /// </summary>
    private void Synced()
    {
        if (_engine.View.Scrolls && _engine.View.OnScreen is { } view)
        {
            var extent = _engine.View.Extent;

            _syncing = true;

            try
            {
                Barred(_down, _vertical, extent.Height, view.Height, _engine.View.ScrolledDown);
                Barred(_across, _horizontal, extent.Width, view.Width, _engine.View.ScrolledAcross);
            }
            finally
            {
                _syncing = false;
            }
        }

        Moved();
        Remargined();
        Reported();

        // A screen reader following where the view stands is told it moved, as it is told of any pane it scrolls.
        if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) && UIElementAutomationPeer.FromElement(this) is NexaTextSurfaceAutomationPeer peer) peer.Scrolled();
    }

    /// <summary><paramref name="bar"/> set to stand for a view <paramref name="view"/> long at <paramref name="at"/> through <paramref name="extent"/>, shown as <paramref name="shown"/> says.</summary>
    private static void Barred(ScrollBar bar, ScrollBarVisibility shown, double extent, double view, double at)
    {
        var room = Math.Max(0, extent - view);

        bar.Maximum = room;
        bar.ViewportSize = view;
        bar.LargeChange = Math.Max(1, view);
        bar.SmallChange = Notch;
        bar.Value = Math.Clamp(at, 0, room);
        bar.Visibility = shown == ScrollBarVisibility.Visible || (shown == ScrollBarVisibility.Auto && room >= 1) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>How far a notch of the wheel scrolls, on the screen — as far as the system says, three lines of sixteen pixels unless it says otherwise.</summary>
    internal static double Notch => Math.Max(1, SystemParameters.WheelScrollLines) * 16;

    /// <summary>
    /// The wheel turned over the page: content that scrolls itself scrolls by it — sideways with Shift held, where it slides — until it can go
    /// no further that way, and then the wheel is whatever holds it's, as it is always for content shown whole.
    /// </summary>
    private void Wheeled(object sender, MouseWheelEventArgs args)
    {
        if (args.Handled || !_engine.View.Scrolls) return;

        // With Ctrl held, what is drawn is drawn larger or smaller about the pointer, where this magnifies.
        if (Keyboard.Modifiers == ModifierKeys.Control && MagnifiesByWheel)
        {
            var magnified = Math.Clamp(Magnification * Math.Pow(MagnificationStep, args.Delta / (double)Mouse.MouseWheelDeltaForOneLine),
                                       LeastMagnification, MostMagnification);
            var pointer = args.GetPosition(_shown);

            _engine.View.MagnifyTo(magnified, new LayoutPoint(pointer.X, pointer.Y));
            SetCurrentValue(MagnificationProperty, magnified);
            args.Handled = true;
            return;
        }

        // A notch scrolls as far on the screen however large the page is drawn.
        var notches = -args.Delta / (double)Mouse.MouseWheelDeltaForOneLine;
        var by = (SystemParameters.WheelScrollLines < 0 ? _shown.ActualHeight : Notch) * notches / _engine.View.Magnification;

        if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            if (_engine.View.Slides && _engine.View.SlideBy(by)) args.Handled = true;
            return;
        }

        if (_engine.View.CanScroll(by)) args.Handled = _engine.View.ScrollBy(by);
    }

    /// <summary>
    /// Says a place brought onto content shown whole is on its way onto the screen of whatever holds it — which scrolls at its next layout pass —
    /// and lets go of that once that pass is done, whether or not it moved at all.
    /// </summary>
    private void PageMoving()
    {
        _engine.View.Moving = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _engine.View.Moving = false);
    }

    // ── Beside the page ─────────────────────────────────────────────────────

    /// <summary>
    /// What stands beside the page at its leading edge — the left, for text read left to right — in the order it stands outward from
    /// the page: line numbers, breakpoints, a fold's handles, each one of its own (<see cref="ContentMargin"/>).
    /// </summary>
    public ObservableCollection<ContentMargin> LeadingMargins { get; } = [];

    /// <summary>What stands beside the page at its trailing edge, in the order it stands outward from the page.</summary>
    public ObservableCollection<ContentMargin> TrailingMargins { get; } = [];

    private readonly StackPanel _leading = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _trailing = new() { Orientation = Orientation.Horizontal };

    /// <summary><paramref name="margins"/>, left to right, standing in <paramref name="side"/> beside this — and whatever stood there before, beside nothing.</summary>
    private void Stood(StackPanel side, IEnumerable<ContentMargin> margins)
    {
        foreach (var gone in side.Children.OfType<ContentMargin>()) gone.Beside(null);
        side.Children.Clear();

        foreach (var margin in margins)
        {
            side.Children.Add(margin);
            margin.Beside(this);
        }
    }

    /// <summary>Tells everything standing beside the page that the lines on it may have moved.</summary>
    private void Remargined()
    {
        foreach (var margin in LeadingMargins) margin.LinesMoved();
        foreach (var margin in TrailingMargins) margin.LinesMoved();
    }

    /// <summary>
    /// The lines of the content standing on the visible page — each one's number, counting from one, and where its rows start and how tall
    /// they come to, in this surface's own frame — for what is drawn beside the page in step with them (<see cref="ContentMargin"/>). A line
    /// whose rows stand partly off the page is among them; content laid by a builder that lays no lines has none.
    /// </summary>
    public IReadOnlyList<ShownLine> LinesShown()
    {
        var height = _shown.ActualHeight;
        if (height <= 0) return [];

        var top = _engine.View.Origin.Y;

        // Where the page's top stands as it is laid out, not as it is slid while the view moves within what was painted: the lines are counted
        // from the view, which is where that top stands however far the drawing under it is slid.
        var at = _shown.TranslatePoint(_shown.RenderTransform.Inverse?.Transform(default) ?? default, this).Y;

        return [.. _engine.View.LinesBetween(top, top + height).Select(line => line with { Top = at + (line.Top - top) })];
    }

    /// <summary>
    /// The face and size the content is set in as typed, as it is drawn on the page, and the ink its text is set in — for what stands
    /// beside its lines.
    /// </summary>
    internal (Typeface Face, double Size, Brush Ink) TypedIn
    {
        get
        {
            var style = _drawnIn ?? Drawn;
            var mono = Nexaflow.Markdown.Layout.PlainText.TextSetting.Characters(style);

            return (((WpfFace)mono.Face).Typeface, mono.Size, ((WpfInk)style.Text).Brush);
        }
    }

    // ── What it is ──────────────────────────────────────────────────────────

    /// <summary>
    /// The document shown and written in: a plain object the page holds (<see cref="EditedDocument"/>), which says itself what
    /// changed and whether that is what was saved, so nothing of the text is handed back to the page as it is written. A page that
    /// only shows text binds it through <see cref="AsEditedDocument"/>; one that is written in holds its document and reads the
    /// characters when it saves them.
    /// </summary>
    public static readonly DependencyProperty DocumentProperty = DependencyProperty.Register(
        nameof(Document), typeof(EditedDocument), typeof(NexaTextSurface),
        new PropertyMetadata(null, (surface, args) => ((NexaTextSurface)surface).Holding((EditedDocument?)args.NewValue)));

    /// <summary>The document shown and written in — the page's, where it handed one over, and otherwise one of the surface's own.</summary>
    public EditedDocument Document
    {
        get => _engine.EditedDocument;
        set => SetValue(DocumentProperty, value);
    }

    /// <summary>The document a page handed over, taken up as it stands; nothing handed over is a document of nothing written.</summary>
    private void Holding(EditedDocument? document) => _engine.EditedDocument = document ?? new EditedDocument();

    /// <summary>Whether it is only read. A read document can still be selected, searched and copied from.</summary>
    public static readonly DependencyProperty IsReadOnlyProperty = DependencyProperty.Register(
        nameof(IsReadOnly), typeof(bool), typeof(NexaTextSurface),
        new PropertyMetadata(true, (surface, _) => ((NexaTextSurface)surface).Reshown()));

    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    /// <summary>
    /// What the content is written in, where it is one language rather than a markdown document — <c>latex</c>, <c>abc</c>,
    /// any language a fence can name — with <see cref="Markdown"/> carrying only that language's own text, laid out by that
    /// language alone. Empty, the default, for a document.
    /// </summary>
    public static readonly DependencyProperty WrittenInProperty = DependencyProperty.Register(
        nameof(WrittenIn), typeof(string), typeof(NexaTextSurface),
        new PropertyMetadata(null, (surface, _) => ((NexaTextSurface)surface).Reshown()));

    public string? WrittenIn
    {
        get => (string?)GetValue(WrittenInProperty);
        set => SetValue(WrittenInProperty, value);
    }

    /// <summary>The language the content is written in, or null for a document.</summary>
    private string? Named => string.IsNullOrWhiteSpace(WrittenIn) ? null : WrittenIn.Trim();

    /// <summary>
    /// Shows the characters written rather than what they draw — for when the drawing itself is the trouble, a formula that
    /// will not set. Everything else about writing in it carries on as it was.
    /// </summary>
    public static readonly DependencyProperty EditAsSourceProperty = DependencyProperty.Register(
        nameof(EditAsSource), typeof(bool), typeof(NexaTextSurface),
        new PropertyMetadata(false, (surface, _) => ((NexaTextSurface)surface).Reshown()));

    public bool EditAsSource
    {
        get => (bool)GetValue(EditAsSourceProperty);
        set => SetValue(EditAsSourceProperty, value);
    }

    /// <summary>
    /// Whether a line too long for the room carries on in rows beneath — for content shown as typed (<see cref="ContentLanguages.AsTyped"/>),
    /// a page's source read as a page — rather than laid as its language lays it.
    /// </summary>
    public static readonly DependencyProperty WrapsLinesProperty = DependencyProperty.Register(
        nameof(WrapsLines), typeof(bool), typeof(NexaTextSurface),
        new PropertyMetadata(false, (surface, _) => ((NexaTextSurface)surface).Reshown()));

    public bool WrapsLines
    {
        get => (bool)GetValue(WrapsLinesProperty);
        set => SetValue(WrapsLinesProperty, value);
    }

    // ── How it is drawn ─────────────────────────────────────────────────────

    /// <summary>
    /// The colours it is drawn in. Unset, it follows the theme (<see cref="StyleFormat.FromTheme"/>); a fixed light
    /// surface — a post-it — says <see cref="WpfStyles.Light"/>.
    /// </summary>
    public static readonly DependencyProperty PaletteProperty = DependencyProperty.Register(
        nameof(Palette), typeof(LayoutStyle), typeof(NexaTextSurface),
        new PropertyMetadata(null, (surface, _) => ((NexaTextSurface)surface).Reshown()));

    public LayoutStyle? Palette
    {
        get => (LayoutStyle?)GetValue(PaletteProperty);
        set => SetValue(PaletteProperty, value);
    }

    /// <summary>
    /// The size body text is set at, with everything else in proportion. Unset (<c>NaN</c>) it is the shell's text
    /// size; a host with a zoom of its own binds the zoomed size here, and it applies at once even while being written in.
    /// </summary>
    public static readonly DependencyProperty BaseFontSizeProperty = DependencyProperty.Register(
        nameof(BaseFontSize), typeof(double), typeof(NexaTextSurface),
        new PropertyMetadata(double.NaN, (surface, _) => ((NexaTextSurface)surface).Reshown()));

    public double BaseFontSize
    {
        get => (double)GetValue(BaseFontSizeProperty);
        set => SetValue(BaseFontSizeProperty, value);
    }

    /// <summary>What is shown where nothing is written yet, until something is.</summary>
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
        nameof(Placeholder), typeof(string), typeof(NexaTextSurface),
        new PropertyMetadata(string.Empty, (surface, _) => ((NexaTextSurface)surface).Prompted()));

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    /// <summary>
    /// Room left round the document inside the scroller, rather than a margin outside it — a margin would push the
    /// scrollbar in too, leaving a gap before anything beside it.
    /// </summary>
    public static readonly DependencyProperty ContentPaddingProperty = DependencyProperty.Register(
        nameof(ContentPadding), typeof(Thickness), typeof(NexaTextSurface),
        new PropertyMetadata(default(Thickness), (surface, _) => ((NexaTextSurface)surface).Padded()));

    public Thickness ContentPadding
    {
        get => (Thickness)GetValue(ContentPaddingProperty);
        set => SetValue(ContentPaddingProperty, value);
    }

    /// <summary>
    /// Where the pictures the document names come from: the bytes its host reads — beside the document, in an archive, out of a
    /// language pack — which the surface decodes. Null draws the words each picture was written with.
    /// </summary>
    public static readonly DependencyProperty PicturesProperty = DependencyProperty.Register(
        nameof(Pictures), typeof(IContentPictures), typeof(NexaTextSurface),
        new PropertyMetadata(null, (surface, change) => ((NexaTextSurface)surface).PicturesChanged((IContentPictures?)change.OldValue,
                                                                                                  (IContentPictures?)change.NewValue)));

    public IContentPictures? Pictures
    {
        get => (IContentPictures?)GetValue(PicturesProperty);
        set => SetValue(PicturesProperty, value);
    }

    /// <summary>Other pictures are asked for: the page is laid out with them, and again whenever one of them arrives.</summary>
    private void PicturesChanged(IContentPictures? was, IContentPictures? now)
    {
        if (was is not null) was.Arrived -= PictureArrived;
        if (now is not null) now.Arrived += PictureArrived;

        Hosted();
    }

    /// <summary>A picture fetched from elsewhere has come, on whichever thread fetched it: the page is laid out again on this one.</summary>
    private void PictureArrived(object? sender, EventArgs e) => Dispatcher.InvokeAsync(Hosted);

    /// <summary>
    /// What answers a PDF's pages that their text names but does not carry — fonts, pictures, colours, shadings — read by whoever opened the
    /// document (<see cref="IPdfResources"/>). Null draws only what the text itself says. Its pictures come as they are decoded, and the pages
    /// are worked out again as they do.
    /// </summary>
    public static readonly DependencyProperty PdfResourcesProperty = DependencyProperty.Register(
        nameof(PdfResources), typeof(IPdfResources), typeof(NexaTextSurface),
        new PropertyMetadata(null, (surface, change) => ((NexaTextSurface)surface).PdfResourcesChanged((IPdfResources?)change.OldValue,
                                                                                                        (IPdfResources?)change.NewValue)));

    public IPdfResources? PdfResources
    {
        get => (IPdfResources?)GetValue(PdfResourcesProperty);
        set => SetValue(PdfResourcesProperty, value);
    }

    private void PdfResourcesChanged(IPdfResources? was, IPdfResources? now)
    {
        if (was is not null) was.Arrived -= PdfResourceArrived;
        if (now is not null) now.Arrived += PdfResourceArrived;

        Hosted();
    }

    /// <summary>Whether the pages are already to be worked out again for something that arrived — however many more arrive before they are.</summary>
    private int _arriving;

    /// <summary>
    /// Something the document's reader was asked for has come, on whichever thread read it: the pages are worked out again with it on this one —
    /// once for everything that comes before they are.
    /// </summary>
    private void PdfResourceArrived(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _arriving, 1) == 1) return;

        Dispatcher.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref _arriving, 0);
            _engine.Forget();
            Reshown();
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// Whether the document, given no width at all, is laid out with none to keep to — see
    /// <see cref="ShownArea.UnlimitedWidth"/>. For a surface that is the whole of a pan and zoom viewport, which fits a
    /// diagram itself and wants it at its own size rather than drawn smaller to fit a page.
    /// </summary>
    public static readonly DependencyProperty UnlimitedWidthProperty = DependencyProperty.Register(
        nameof(UnlimitedWidth), typeof(bool), typeof(NexaTextSurface),
        new PropertyMetadata(false, (surface, _) => ((NexaTextSurface)surface).Reshown()));

    public bool UnlimitedWidth
    {
        get => (bool)GetValue(UnlimitedWidthProperty);
        set => SetValue(UnlimitedWidthProperty, value);
    }

    /// <summary>
    /// Whether this scrolls itself, or lets whatever holds it do the scrolling — the second being what a reply in a
    /// conversation wants, where every reply scrolling separately would be unusable, and so the default. Scrolling itself, the engine keeps
    /// the view of the page, and the page is drawn from where it stands.
    /// </summary>
    public ScrollBarVisibility VerticalScrollBarVisibility
    {
        get => _vertical;
        set
        {
            if (_vertical == value) return;

            _vertical = value;
            _engine.View.Scrolls = value != ScrollBarVisibility.Disabled;

            Padded();
            _shown.InvalidateMeasure();
            _shown.InvalidateVisual();
            Shows(_shown);
            Synced();
        }
    }

    /// <summary>
    /// How many times as large what is laid is drawn, for content that scrolls itself (<see cref="ContentView.Magnification"/>) — pages laid at
    /// their own size, drawn larger or smaller and never laid again. Text grows by <see cref="BaseFontSize"/> instead, which lays it again.
    /// </summary>
    public static readonly DependencyProperty MagnificationProperty = DependencyProperty.Register(
        nameof(Magnification), typeof(double), typeof(NexaTextSurface),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                                      (surface, args) => ((NexaTextSurface)surface).Magnified((double)args.NewValue)));

    public double Magnification
    {
        get => (double)GetValue(MagnificationProperty);
        set => SetValue(MagnificationProperty, value);
    }

    /// <summary>The view drawn as large as <paramref name="magnification"/> says, about the middle of the page — and drawn again.</summary>
    private void Magnified(double magnification)
    {
        _engine.View.MagnifyTo(magnification);
        _shown.InvalidateVisual();
    }

    /// <summary>Whether content narrower than the page stands in its middle, as pages do, rather than at its leading edge (<see cref="ContentView.Centres"/>).</summary>
    public static readonly DependencyProperty CentresContentProperty = DependencyProperty.Register(
        nameof(CentresContent), typeof(bool), typeof(NexaTextSurface),
        new PropertyMetadata(false, (surface, args) => ((NexaTextSurface)surface).Centred((bool)args.NewValue)));

    public bool CentresContent
    {
        get => (bool)GetValue(CentresContentProperty);
        set => SetValue(CentresContentProperty, value);
    }

    private void Centred(bool centres)
    {
        _engine.View.Centres = centres;
        _shown.InvalidateVisual();
        Synced();
    }

    /// <summary>Whether Ctrl and the wheel magnify what is drawn, about the pointer, from <see cref="LeastMagnification"/> to <see cref="MostMagnification"/>.</summary>
    public static readonly DependencyProperty MagnifiesByWheelProperty = DependencyProperty.Register(
        nameof(MagnifiesByWheel), typeof(bool), typeof(NexaTextSurface), new PropertyMetadata(false));

    public bool MagnifiesByWheel
    {
        get => (bool)GetValue(MagnifiesByWheelProperty);
        set => SetValue(MagnifiesByWheelProperty, value);
    }

    /// <summary>The least a wheel magnifies what is drawn to.</summary>
    public const double LeastMagnification = 0.1;

    /// <summary>The most a wheel magnifies what is drawn to.</summary>
    public const double MostMagnification = 8;

    /// <summary>How much larger, or smaller, one notch of the wheel draws it.</summary>
    private const double MagnificationStep = 1.1;

    // ── What the host says ──────────────────────────────────────────────────

    /// <summary>What answers the verbs this document raises and does not answer itself — saving a picture, and anything a language offers.</summary>
    public ILayoutActions? Host
    {
        get => _host;
        set { _host = value; Reshown(); }
    }

    private ILayoutActions? _host;

    /// <summary>
    /// The host's say in how a link looks, asked for every link with the URL as written and the words it was written as —
    /// which is what lets the help pane mark a <c>locate:</c> link without disturbing those words.
    /// </summary>
    public Func<string, string, LinkLook?>? LinkDecorator { get => _links; set { _links = value; Hosted(); } }

    private Func<string, string, LinkLook?>? _links;

    /// <summary>What a <c>{{…}}</c> written in a diagram is read against. Null leaves one drawn as it was written.</summary>
    public Nexaflow.Markdown.Binding.IDataContext? DataSource { get => _data; set { _data = value; Hosted(); } }

    private Nexaflow.Markdown.Binding.IDataContext? _data;

    /// <summary>Where the view's top stands, as its bar counts it, in this surface's pixels — for a test or a bench moving through the document as a reader does.</summary>
    internal double VerticalOffset => _engine.View.ScrolledDown;

    /// <summary>How far down the view's top can go, as its bar counts it.</summary>
    internal double ScrollableHeight => Math.Max(0, _engine.View.Extent.Height - ViewportHeight);

    /// <summary>How tall the view is, in this surface's pixels.</summary>
    internal double ViewportHeight => _shown.ActualHeight;

    /// <summary>How tall the page is, room round it and all, as the view's bar counts it.</summary>
    internal double ExtentHeight => _engine.View.Extent.Height;

    /// <summary>How wide the page is, its widest line and the room round it, as the view's sideways bar counts it.</summary>
    internal double ExtentWidth => _engine.View.Extent.Width;

    /// <summary>How wide the view is, in this surface's pixels.</summary>
    internal double ViewportWidth => _shown.ActualWidth;

    /// <summary>Scrolls the view so its top stands <paramref name="offset"/> down, as its bar counts it.</summary>
    internal void ScrollToVerticalOffset(double offset) => _engine.View.ScrollTo(offset);

    /// <summary>Where the view's left edge stands, as its sideways bar counts it, in this surface's pixels.</summary>
    internal double HorizontalOffset => _engine.View.ScrolledAcross;

    /// <summary>How far along the view's left edge can go, as its sideways bar counts it.</summary>
    internal double ScrollableWidth => Math.Max(0, ExtentWidth - ViewportWidth);

    /// <summary>Slides the view so its left edge stands <paramref name="offset"/> along, as its sideways bar counts it.</summary>
    internal void ScrollToHorizontalOffset(double offset) => _engine.View.SlideTo(offset);

    /// <summary>Forgets what the reader had opened and chosen in every diagram here, and draws them as their sources say.</summary>
    public void ResetDiagramViews()
    {
        _engine.CloseDiagrams();
    }

    // ── Showing it ──────────────────────────────────────────────────────────

    /// <summary>The colours and size it is drawn at, as they stand: the size the host gave, or the shell's where it gave none.</summary>
    private LayoutStyle Drawn =>
        (Palette ?? WpfStyles.FromTheme()) with
        {
            TextSize = double.IsNaN(BaseFontSize) || BaseFontSize <= 0 ? TextTypography.BaseFontSize : BaseFontSize,
            TabWidth = TabWidth,
            ShowsWhitespace = ShowsWhitespace,
            DevicePixel = 1 / VisualTreeHelper.GetDpi(this).PixelsPerDip,
        };

    /// <summary>Moved to a screen whose pixels are another size: laid again, so its lines stand a whole number of the new pixels apart.</summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Reshown();
    }

    /// <summary>What the host says about what the document holds, as the engine is told it — said again each time the host says something new (<see cref="Hosted"/>).</summary>
    private ContentInputs _asked;

    /// <summary>What the host says about what the document holds, as it now stands.</summary>
    private ContentInputs Asked() => new(SurfacePictures.Finding(Pictures), _links, _data, PdfResources);

    /// <summary>The host said something new about what the document holds: the engine is told, and lays it again by it.</summary>
    private void Hosted()
    {
        if (_shown is null) return;

        _asked = Asked();
        Reshown();
    }

    /// <summary>
    /// Tells the engine how the content is shown now — what it is written in, drawn in, whether it may be written in, and what the host says and
    /// answers — which works out itself what that comes to; and the element it is drawn on what it is drawn in.
    /// </summary>
    private void Reshown()
    {
        if (_shown is null) return;

        var style = Drawn;
        _drawnIn = style;

        _engine.Show(new ShownAs(style)
        {
            Language = Named,
            IsReadOnly = IsReadOnly,
            WrapsLines = WrapsLines,
            AsWritten = EditAsSource,
            Actions = Host,
            Inputs = _asked,
        });

        _shown.Restyle(style);
        _shown.UnlimitedWidth = UnlimitedWidth;
        _shown.SlidingRoom = SlidingRoom();
        _shown.HighlightsCaretLine = HighlightsCaretLine;

        Padded();
        Shows(_shown);
        Prompted();
    }

    /// <summary>
    /// Tells <paramref name="element"/>, shown whole inside something that scrolls it, that all of it may be on screen — what that scrolls is not
    /// this one's to know. Content that scrolls itself is told nothing: the engine keeps its view.
    /// </summary>
    private void Shows(ShownArea? element)
    {
        if (element is null || _engine.View.Scrolls || element.ActualHeight <= 0 || element.ActualWidth <= 0) return;

        element.OnScreen = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
    }

    /// <summary>
    /// Keeps the room asked for round the document: part of what scrolls, for content that scrolls itself — so the room above it scrolls away
    /// with the first line, as it would on a page — and room round the element for content shown whole.
    /// </summary>
    private void Padded()
    {
        var padding = ContentPadding;

        if (_engine.View.Scrolls)
        {
            _shown.Margin = default;
            _engine.View.Inset(padding.Left, padding.Top, padding.Right, padding.Bottom);
        }
        else
        {
            _shown.Margin = padding;
            _engine.View.Inset(0, 0, 0, 0);
        }

        // The prompt stands where the first word would, so it is inset as the document is.
        _prompt.Margin = padding;
    }

    /// <summary>Shows the prompt while nothing is written, and takes it away the moment something is.</summary>
    private void Prompted()
    {
        _prompt.Text = Placeholder ?? string.Empty;
        _prompt.FontSize = Drawn.TextSize;
        _prompt.Visibility = !string.IsNullOrEmpty(Placeholder) && Document.Current.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }



    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new NexaTextSurfaceAutomationPeer(this);

    /// <summary>
    /// The pointer's capture lost by what is drawn here — WPF bubbles the loss up from whatever held it — so a press it made is let go
    /// (<see cref="ShownArea.LetGo"/>).
    /// </summary>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _shown.LetGo();
    }

    // ── Links ───────────────────────────────────────────────────────────────

    /// <summary>Scrolls the heading a <c>#anchor</c> link names into view; false where the document has no such heading.</summary>
    public bool ScrollToAnchor(string anchor) => GoTo(new ContentPath([new ContentStep(MarkdownKinds.Heading, anchor)]));

    /// <summary>
    /// Says that a heading of the document came, went, or now says or answers to something else — once the change is laid out, and once
    /// however many changes came together.
    /// </summary>
    public event EventHandler? OutlineChanged;

    /// <summary>Whether the outline has changed since it was last said to have.</summary>
    private bool _outlineChanging;

    /// <summary>Says the outline changed, once the laying out that changed it is done.</summary>
    private void Outlined()
    {
        if (_outlineChanging) return;

        _outlineChanging = true;
        Dispatcher.BeginInvoke(() =>
        {
            _outlineChanging = false;
            OutlineChanged?.Invoke(this, EventArgs.Empty);
        }, DispatcherPriority.Background);
    }

    // ── What a block offers ─────────────────────────────────────────────────

    /// <summary>
    /// A picture of one block as it is on the page, for a host keeping one of what a corner button was pressed on —
    /// painted from the page's own tree, cut to where the block came out, so nothing is read again to make it.
    /// </summary>
    public System.Windows.Media.Imaging.BitmapSource? CapturePicture(ContentPart block, Brush? ground = null) =>
        Pictured(_engine.Places.Where(block).ToWpf(), 1, ground);

    /// <summary>
    /// A picture of the whole document as it stands, no bigger than <paramref name="within"/> — for a host showing an
    /// overview of content too big to see at once, which is what a diagram on a viewport of its own needs. Never
    /// enlarged past the size it was laid out at.
    /// </summary>
    public System.Windows.Media.Imaging.BitmapSource? CapturePicture(Size within, Brush? ground = null)
    {
        var size = _shown.Laid.Size;
        if (within.Width <= 0 || within.Height <= 0 || size.Width <= 0 || size.Height <= 0) return null;

        var fit = Math.Min(1, Math.Min(within.Width / size.Width, within.Height / size.Height));

        return Pictured(new Rect(0, 0, size.Width, size.Height), fit, ground);
    }

    /// <summary>What a picture of <paramref name="box"/> of the page comes to, drawn at <paramref name="scale"/>.</summary>
    private System.Windows.Media.Imaging.BitmapSource? Pictured(Rect box, double scale, Brush? ground)
    {
        var dpi = VisualTreeHelper.GetDpi(this);

        return WpfPainter.Painted(_shown.Laid.Root, box, scale, (_drawnIn ?? Drawn).Text.Brush(), ground, dpi.PixelsPerInchX, dpi.PixelsPerInchY);
    }
}
