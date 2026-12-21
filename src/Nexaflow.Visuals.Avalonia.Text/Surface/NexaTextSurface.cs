using System.Collections.ObjectModel;

using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine.Prose;
using Nexaflow.Markdown.Engine.Stages;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Prose;
using Nexaflow.Visuals.Avalonia.Common.Input;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// Markdown, shown and written in: the one control a document is put on, wherever it is put — the Avalonia twin of the WPF surface,
/// over the same engine, so a document reads, lays out, edits and prints the same on either.
///
/// <para>
/// <strong>Two things decide what it is.</strong> <see cref="IsReadOnly"/> — a reply from the assistant is only read, a document open in
/// its own tab is written in — and <see cref="WrittenIn"/>, which makes it content in one language rather than a document: a formula field
/// is this control holding nothing but LaTeX. Everything else is how it is drawn and what the host is told.
/// </para>
/// <para>
/// <strong>One element, not one per block.</strong> Everything in the document is pieces of a single laid tree — the prose, the diagrams,
/// the tunes — so a drag runs from a word into a chart without anything forwarding gestures between controls, a search looks in one
/// place, and the caret goes from a sentence into a formula by the same arrow key it moves along the sentence with.
/// </para>
/// <para>
/// <strong>It says what things mean and the host does them.</strong> Copying, pasting, saving a picture and following a link out of the
/// document are raised — copying and pasting as routed events the application handles once (<see cref="CopyingEvent"/>,
/// <see cref="PastingEvent"/>), the rest as verbs (<see cref="ILayoutActions"/>) — rather than done here: a clipboard, a file and a browser
/// are the application's, shared with everything else in the window. What is this control's is what only it can know — where in the
/// document something is, what is on the page, and what was written, so that it can be taken back.
/// </para>
/// <para>
/// <strong>Avalonia's way where it has one.</strong> What a toolbar or a menu asks of it is said as a text box says it — whether it can copy,
/// cut, paste, undo and redo now (<see cref="CanCopy"/> and the rest), and methods to do each — rather than WPF's window commands, which
/// Avalonia has none of.
/// </para>
/// </summary>
public sealed partial class NexaTextSurface : UserControl, IContentEvents
{
    /// <summary>Where the page is drawn, with the bars that scroll the engine's view of it beside and under it.</summary>
    private readonly Grid _page;

    /// <summary>
    /// What the element stands in on the page, cutting off what it paints round the view — a screen above and below, slid under it as the
    /// view moves until it is painted again.
    /// </summary>
    private readonly Border _frame = new() { ClipToBounds = true };

    /// <summary>The bar that scrolls the view down the page.</summary>
    private readonly ScrollBar _down;

    /// <summary>The bar that slides the view along lines kept whole.</summary>
    private readonly ScrollBar _across;

    private readonly TextBlock _prompt;

    private readonly ShownArea _shown;

    /// <summary>The control the document is painted on, in Skia — what a test reads the painting of, as pixels.</summary>
    internal Control PaintedArea => _shown;

    /// <summary>What the element now on the page is drawn in.</summary>
    private LayoutStyle? _drawnIn;

    /// <summary>
    /// The engine showing the content: made the first time the surface is told the language the content is written in (<see cref="WrittenIn"/>),
    /// with everything it was told before that, and kept from then on. Null until then.
    /// </summary>
    private ContentEngine? _made;

    /// <summary>The thread this is made on, as the engine hands work back to it: Avalonia's own, installed where it is not yet.</summary>
    private static SynchronizationContext Interface()
    {
        AvaloniaSynchronizationContext.InstallIfNeeded();
        return SynchronizationContext.Current ?? new AvaloniaSynchronizationContext();
    }

    static NexaTextSurface()
    {
        FocusableProperty.OverrideDefaultValue<NexaTextSurface>(true);

        DocumentProperty.Changed.AddClassHandler<NexaTextSurface>((surface, change) => surface.TakeUp(change.NewValue as EditedDocument));
        EditorProperty.Changed.AddClassHandler<NexaTextSurface>((surface, change) =>
        {
            if (change.NewValue is ContentEditor editor && surface._made is { } engine) engine.Editor = editor;
        });

        IsReadOnlyProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) => surface.Reshown());
        WrittenInProperty.Changed.AddClassHandler<NexaTextSurface>((surface, change) => surface.LanguageNamed(change.NewValue as string));
        EditAsSourceProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) => surface.Reshown());
        WrapsLinesProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) => surface.Reshown());
        PaletteProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) => surface.Reshown());
        BaseFontSizeProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) => surface.Reshown());
        UnlimitedWidthProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) => surface.Reshown());
        TabWidthProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) => surface.Reshown());
        ShowsWhitespaceProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) => surface.Reshown());
        PlaceholderProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) => surface.Prompted());
        ContentPaddingProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) => surface.Padded());
        PicturesProperty.Changed.AddClassHandler<NexaTextSurface>((surface, change) =>
            surface.PicturesChanged(change.OldValue as IContentPictures, change.NewValue as IContentPictures));
        PdfResourcesProperty.Changed.AddClassHandler<NexaTextSurface>((surface, change) =>
            surface.PdfResourcesChanged(change.OldValue as IPdfResources, change.NewValue as IPdfResources));
        MagnificationProperty.Changed.AddClassHandler<NexaTextSurface>((surface, change) => surface.Magnified((double)change.NewValue!));
        CentresContentProperty.Changed.AddClassHandler<NexaTextSurface>((surface, change) => surface.Centred((bool)change.NewValue!));
        HighlightsCaretLineProperty.Changed.AddClassHandler<NexaTextSurface>((surface, change) => surface._shown.HighlightsCaretLine = (bool)change.NewValue!);
    }

    public NexaTextSurface()
    {
        Background = Brushes.Transparent;



        // Over the document rather than in it, where the first thing written will go, and never in the way of a press.
        _prompt = new TextBlock { IsHitTestVisible = false, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        _prompt.Bind(TextBlock.ForegroundProperty, _prompt.GetResourceObservable("TextMutedBrush"));

        // The bars stand for the engine's view: moved, they move it; and it moving sets them (Synced).
        _down = new ScrollBar { Orientation = Orientation.Vertical, IsVisible = false, Focusable = false };
        _across = new ScrollBar { Orientation = Orientation.Horizontal, IsVisible = false, Focusable = false };
        Grid.SetColumn(_down, 1);
        Grid.SetRow(_across, 1);

        _page = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            RowDefinitions = [new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto)],
            Children = { _frame, _down, _across },
        };

        // The page sized again is laid in its width while it slides sideways; and, shown whole, it is told all of it is on screen.
        _page.SizeChanged += (_, args) =>
        {
            if (args.WidthChanged) Slid();
            Shows(_shown);
            Synced();
        };
        _page.AddHandler(PointerWheelChangedEvent, Wheeled, RoutingStrategies.Tunnel);

        _shown = new ShownArea(this, Drawn);
        _frame.Child = _shown;
        _asked = Asked();

        _down.ValueChanged += (_, args) =>
        {
            if (!_syncing) Engine.View.ScrollTo(args.NewValue);
        };
        _across.ValueChanged += (_, args) =>
        {
            if (!_syncing) Engine.View.SlideTo(args.NewValue);
        };

        // The page between what stands beside it on either side, each stack in the order it stands outward from the page.
        Grid.SetColumn(_page, 1);
        Grid.SetColumn(_prompt, 1);
        Grid.SetColumn(_trailing, 2);
        LeadingMargins.CollectionChanged += (_, _) => Stood(_leading, LeadingMargins.Reverse());
        TrailingMargins.CollectionChanged += (_, _) => Stood(_trailing, TrailingMargins);

        base.Content = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { _leading, _page, _prompt, _trailing },
        };

        AddHandler(PointerPressedEvent, (_, _) =>
        {
            if (!IsKeyboardFocusWithin) Focus();
        }, RoutingStrategies.Tunnel);

        AddHandler(KeyDownEvent, KeyedDown, RoutingStrategies.Tunnel);
    }

    /// <summary>
    /// What the engine says changed, done here: the caret kept in sight; the margins and the page above told the content was laid again, or
    /// that a slower reading landed; the outline said to have changed. The engine keeps the view: where it moves — scrolled, brought to a
    /// place, held still while what stands above the reader comes to its height — the bars, the margins and the page above are told. Content
    /// shown whole inside something that scrolls it has no view of its own, and a place brought onto it is brought by whatever holds it,
    /// which is not held to where it was meanwhile. And a line the view of the document asks for is scrolled to.
    /// </summary>
    private void Told(object? sender, ContentChanges changes)
    {
        if (changes.Has(ContentChanged.Caret)) Reveal();
        if (changes.Has(ContentChanged.Laid)) Laid();
        if (changes.Has(ContentChanged.Reread)) RaiseEvent(new RoutedEventArgs(RereadEvent, this));
        if (changes.Has(ContentChanged.Outline)) Outlined();
        if (changes.Has(ContentChanged.View)) Synced();
        if (changes.Has(ContentChanged.Revealed) && !Engine.View.Scrolls) PageMoving();
        if (changes.Has(ContentChanged.Line)) ScrollToLine(changes.Line.Line, changes.Line.Place);

        Abled();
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
        if (Engine.View.Scrolls && Engine.View.OnScreen is { } view)
        {
            var extent = Engine.View.Extent;

            _syncing = true;

            try
            {
                Barred(_down, _vertical, extent.Height, view.Height, Engine.View.ScrolledDown);
                Barred(_across, _horizontal, extent.Width, view.Width, Engine.View.ScrolledAcross);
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
        _peer?.Scrolled();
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
        bar.IsVisible = shown == ScrollBarVisibility.Visible || (shown == ScrollBarVisibility.Auto && room >= 1);
    }

    /// <summary>How far a notch of the wheel scrolls, on the screen — as far as Windows says, three lines of sixteen pixels unless it says otherwise.</summary>
    internal static double Notch => Math.Max(1, WheelScrollLines) * 16;

    /// <summary>How many lines Windows says a notch of the wheel scrolls — less than nothing for a screen at a time.</summary>
    internal static int WheelScrollLines => SystemInput.Current.WheelScrollLines;

    /// <summary>
    /// The wheel turned over the page: content that scrolls itself scrolls by it — sideways with Shift held, where it slides — until it can go
    /// no further that way, and then the wheel is whatever holds it's, as it is always for content shown whole.
    /// </summary>
    private void Wheeled(object? sender, PointerWheelEventArgs args)
    {
        if (args.Handled || !Engine.View.Scrolls || args.Delta.Y == 0) return;

        // With Ctrl held, what is drawn is drawn larger or smaller about the pointer, where this magnifies.
        if (args.KeyModifiers == KeyModifiers.Control && MagnifiesByWheel)
        {
            var magnified = Math.Clamp(Magnification * Math.Pow(MagnificationStep, args.Delta.Y), LeastMagnification, MostMagnification);
            var pointer = args.GetPosition(_shown);

            Engine.View.MagnifyTo(magnified, new LayoutPoint(pointer.X, pointer.Y));
            SetCurrentValue(MagnificationProperty, magnified);
            args.Handled = true;
            return;
        }

        // A notch scrolls as far on the screen however large the page is drawn.
        var notches = -args.Delta.Y;
        var by = (WheelScrollLines < 0 ? _shown.Bounds.Height : Notch) * notches / Engine.View.Magnification;

        if (args.KeyModifiers == KeyModifiers.Shift)
        {
            if (Engine.View.Slides && Engine.View.SlideBy(by)) args.Handled = true;
            return;
        }

        if (Engine.View.CanScroll(by)) args.Handled = Engine.View.ScrollBy(by);
    }

    /// <summary>
    /// Says a place brought onto content shown whole is on its way onto the screen of whatever holds it — which scrolls at its next layout
    /// pass — and lets go of that once that pass is done, whether or not it moved at all.
    /// </summary>
    private void PageMoving()
    {
        Engine.View.Moving = true;
        Dispatcher.UIThread.Post(() => Engine.View.Moving = false, DispatcherPriority.Loaded);
    }

    // ── Beside the page ─────────────────────────────────────────────────────

    /// <summary>
    /// What stands beside the page at its leading edge — the left, for text read left to right — in the order it stands outward from the page:
    /// line numbers, breakpoints, a fold's handles, each one of its own (<see cref="ContentMargin"/>).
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
        var height = _shown.Bounds.Height;
        if (height <= 0) return [];

        var top = Engine.View.Origin.Y;

        // Where the page's top stands as it is laid out, not as it is slid while the view moves within what was painted: the lines are counted
        // from the view, which is where that top stands however far the drawing under it is slid.
        var at = _shown.TranslatePoint(new Point(-_shown.Slid.X, -_shown.Slid.Y), this) is { } laidAt ? laidAt.Y : 0;

        return [.. Engine.View.LinesBetween(top, top + height).Select(line => line with { Top = at + (line.Top - top) })];
    }

    /// <summary>
    /// The face and size the content is set in as typed, as it is drawn on the page, and the ink its text is set in — for what stands beside
    /// its lines.
    /// </summary>
    internal (Typeface Face, double Size, IBrush Ink) TypedIn
    {
        get
        {
            var style = _drawnIn ?? Drawn;
            var mono = Nexaflow.Markdown.Layout.PlainText.TextSetting.Characters(style);

            return (((AvaloniaFace)mono.Face).Typeface, mono.Size, ((AvaloniaInk)style.Text).Brush);
        }
    }

    // ── What it is ──────────────────────────────────────────────────────────

    /// <summary>
    /// The document shown and written in: a plain object the page holds (<see cref="EditedDocument"/>), which says itself what changed and
    /// whether that is what was saved, so nothing of the text is handed back to the page as it is written. A page that only shows text binds
    /// it through <see cref="AsEditedDocument"/>; one that is written in holds its document and reads the characters when it saves them.
    /// </summary>
    public static readonly StyledProperty<EditedDocument?> DocumentProperty =
        AvaloniaProperty.Register<NexaTextSurface, EditedDocument?>(nameof(Document));

    /// <summary>The document shown and written in — the page's, where it handed one over, and otherwise one of the surface's own.</summary>
    public EditedDocument Document
    {
        get => Engine.EditedDocument;
        set => SetValue(DocumentProperty, value);
    }

    /// <summary>The document a page handed over, taken up as it stands; nothing handed over is a document of nothing written.</summary>
    private void TakeUp(EditedDocument? document)
    {
        if (_made is { } engine) engine.EditedDocument = document ?? new EditedDocument();
    }

    /// <summary>Whether it is only read. A read document can still be selected, searched and copied from.</summary>
    public static readonly StyledProperty<bool> IsReadOnlyProperty = AvaloniaProperty.Register<NexaTextSurface, bool>(nameof(IsReadOnly), true);

    public bool IsReadOnly
    {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    /// <summary>
    /// The name of the language the content is written in — <c>markdown</c> for a markdown document (<see cref="ContentLanguages.MarkdownLanguage"/>),
    /// <c>latex</c>, <c>abc</c>, any language a fence can name. Nothing is shown until it is named: the first name makes the surface's engine, and
    /// a surface shown in a window without one throws. Named, it is never unnamed — a null or blank name then throws.
    /// </summary>
    public static readonly StyledProperty<string?> WrittenInProperty = AvaloniaProperty.Register<NexaTextSurface, string?>(nameof(WrittenIn));

    public string? WrittenIn
    {
        get => GetValue(WrittenInProperty);
        set => SetValue(WrittenInProperty, value);
    }

    /// <summary>
    /// The language the content is written in, named: the first name makes the engine (<see cref="EngineMade"/>), and a later one is the engine's
    /// to read the content again in. A name still to come — a binding's, before its source arrives — names nothing yet, and so does one whose source
    /// has gone: a surface recycled for another row of a list, or taken off its page, has no data context, and the next one names the language again.
    /// A null or blank name with something to read it from throws, as it does in the engine.
    /// </summary>
    private void LanguageNamed(string? language)
    {
        if (_made is { } engine)
        {
            if (string.IsNullOrWhiteSpace(language) && DataContext is null) return;
            ArgumentException.ThrowIfNullOrWhiteSpace(language, nameof(WrittenIn));
            engine.WrittenIn = language;
            return;
        }

        if (!string.IsNullOrWhiteSpace(language)) EngineMade(language);
    }

    /// <summary>
    /// Makes the engine that shows content written in <paramref name="language"/>, handing it everything the surface was told before the language
    /// was named — the document and its view, how the page scrolls, slides, is magnified and centred, and how the content is shown — so what a page
    /// sets, and in what order its bindings arrive, makes no difference.
    /// </summary>
    private void EngineMade(string language)
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, language, Interface()) { PaperStyle = AvaloniaStyles.Light };
        _made = engine;

        // What the engine says happened, said again to the page.
        engine.SourceChanged += (_, change) => Written(change);
        engine.Changed += Told;

        // And everything it asks of whatever shows the content, which is this: see IContentEvents.
        engine.Events = this;
        _shown.ShowsFrom(engine);

        engine.View.Scrolls = _vertical != ScrollBarVisibility.Disabled;
        engine.View.Slides = _horizontal != ScrollBarVisibility.Disabled;
        engine.View.Centres = CentresContent;
        if (IsSet(MagnificationProperty)) engine.View.MagnifyTo(Magnification);

        if (GetValue(DocumentProperty) is { } document) engine.EditedDocument = document;
        if (GetValue(EditorProperty) is { } editor) engine.Editor = editor;

        Reshown();
    }

    /// <summary>What reaching the engine throws before the content's language is named.</summary>
    private static InvalidOperationException NothingNamed() =>
        new($"Nothing is shown until {nameof(NexaTextSurface)}.{nameof(WrittenIn)} names the language the content is written in - "
            + $"\"{ContentLanguages.MarkdownLanguage}\" for a markdown document.");

    /// <summary>
    /// Shows the characters written rather than what they draw — for when the drawing itself is the trouble, a formula that will not set.
    /// Everything else about writing in it carries on as it was.
    /// </summary>
    public static readonly StyledProperty<bool> EditAsSourceProperty = AvaloniaProperty.Register<NexaTextSurface, bool>(nameof(EditAsSource));

    public bool EditAsSource
    {
        get => GetValue(EditAsSourceProperty);
        set => SetValue(EditAsSourceProperty, value);
    }

    /// <summary>
    /// Whether a line too long for the room carries on in rows beneath — for content shown as typed (<see cref="ContentLanguages.AsTyped"/>),
    /// a page's source read as a page — rather than laid as its language lays it.
    /// </summary>
    public static readonly StyledProperty<bool> WrapsLinesProperty = AvaloniaProperty.Register<NexaTextSurface, bool>(nameof(WrapsLines));

    public bool WrapsLines
    {
        get => GetValue(WrapsLinesProperty);
        set => SetValue(WrapsLinesProperty, value);
    }

    // ── How it is drawn ─────────────────────────────────────────────────────

    /// <summary>
    /// The colours it is drawn in. Unset, it follows the theme (<see cref="AvaloniaStyles.FromTheme"/>); a fixed light surface — a post-it —
    /// says <see cref="AvaloniaStyles.Light"/>.
    /// </summary>
    public static readonly StyledProperty<LayoutStyle?> PaletteProperty = AvaloniaProperty.Register<NexaTextSurface, LayoutStyle?>(nameof(Palette));

    public LayoutStyle? Palette
    {
        get => GetValue(PaletteProperty);
        set => SetValue(PaletteProperty, value);
    }

    /// <summary>
    /// The size body text is set at, with everything else in proportion. Unset (<c>NaN</c>) it is the shell's text size; a host with a zoom of
    /// its own binds the zoomed size here, and it applies at once even while being written in.
    /// </summary>
    public static readonly StyledProperty<double> BaseFontSizeProperty = AvaloniaProperty.Register<NexaTextSurface, double>(nameof(BaseFontSize), double.NaN);

    public double BaseFontSize
    {
        get => GetValue(BaseFontSizeProperty);
        set => SetValue(BaseFontSizeProperty, value);
    }

    /// <summary>What is shown where nothing is written yet, until something is.</summary>
    public static readonly StyledProperty<string> PlaceholderProperty = AvaloniaProperty.Register<NexaTextSurface, string>(nameof(Placeholder), string.Empty);

    public string Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    /// <summary>
    /// Room left round the document inside the scroller, rather than a margin outside it — a margin would push the scrollbar in too, leaving a
    /// gap before anything beside it.
    /// </summary>
    public static readonly StyledProperty<Thickness> ContentPaddingProperty = AvaloniaProperty.Register<NexaTextSurface, Thickness>(nameof(ContentPadding));

    public Thickness ContentPadding
    {
        get => GetValue(ContentPaddingProperty);
        set => SetValue(ContentPaddingProperty, value);
    }

    /// <summary>
    /// Where the pictures the document names come from: the bytes its host reads — beside the document, in an archive, out of a language
    /// pack — which the surface decodes. Null draws the words each picture was written with.
    /// </summary>
    public static readonly StyledProperty<IContentPictures?> PicturesProperty = AvaloniaProperty.Register<NexaTextSurface, IContentPictures?>(nameof(Pictures));

    public IContentPictures? Pictures
    {
        get => GetValue(PicturesProperty);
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
    private void PictureArrived(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Hosted);

    /// <summary>
    /// What answers a PDF's pages that their text names but does not carry — fonts, pictures, colours, shadings — read by whoever opened the
    /// document (<see cref="IPdfResources"/>). Null draws only what the text itself says. Its pictures come as they are decoded, and the pages
    /// are worked out again as they do.
    /// </summary>
    public static readonly StyledProperty<IPdfResources?> PdfResourcesProperty = AvaloniaProperty.Register<NexaTextSurface, IPdfResources?>(nameof(PdfResources));

    public IPdfResources? PdfResources
    {
        get => GetValue(PdfResourcesProperty);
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

        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _arriving, 0);
            Engine.Forget();
            Reshown();
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// Whether the document, given no width at all, is laid out with none to keep to — see <see cref="ShownArea.UnlimitedWidth"/>. For a
    /// surface that is the whole of a pan and zoom viewport, which fits a diagram itself and wants it at its own size rather than drawn smaller
    /// to fit a page.
    /// </summary>
    public static readonly StyledProperty<bool> UnlimitedWidthProperty = AvaloniaProperty.Register<NexaTextSurface, bool>(nameof(UnlimitedWidth));

    public bool UnlimitedWidth
    {
        get => GetValue(UnlimitedWidthProperty);
        set => SetValue(UnlimitedWidthProperty, value);
    }

    /// <summary>
    /// Whether this scrolls itself, or lets whatever holds it do the scrolling — the second being what a reply in a conversation wants, where
    /// every reply scrolling separately would be unusable, and so the default. Scrolling itself, the engine keeps the view of the page, and the
    /// page is drawn from where it stands.
    /// </summary>
    public ScrollBarVisibility VerticalScrollBarVisibility
    {
        get => _vertical;
        set
        {
            if (_vertical == value) return;

            _vertical = value;
            if (_made is not { } engine) return;

            engine.View.Scrolls = value != ScrollBarVisibility.Disabled;

            Padded();
            _shown.InvalidateMeasure();
            _shown.Repaint();
            Shows(_shown);
            Synced();
        }
    }

    /// <summary>
    /// How many times as large what is laid is drawn, for content that scrolls itself (<see cref="ContentView.Magnification"/>) — pages laid at
    /// their own size, drawn larger or smaller and never laid again. Text grows by <see cref="BaseFontSize"/> instead, which lays it again.
    /// </summary>
    public static readonly StyledProperty<double> MagnificationProperty =
        AvaloniaProperty.Register<NexaTextSurface, double>(nameof(Magnification), 1.0, defaultBindingMode: BindingMode.TwoWay);

    public double Magnification
    {
        get => GetValue(MagnificationProperty);
        set => SetValue(MagnificationProperty, value);
    }

    /// <summary>The view drawn as large as <paramref name="magnification"/> says, about the middle of the page — and drawn again.</summary>
    private void Magnified(double magnification)
    {
        if (_made is not { } engine) return;

        engine.View.MagnifyTo(magnification);
        _shown.Repaint();
    }

    /// <summary>Whether content narrower than the page stands in its middle, as pages do, rather than at its leading edge (<see cref="ContentView.Centres"/>).</summary>
    public static readonly StyledProperty<bool> CentresContentProperty = AvaloniaProperty.Register<NexaTextSurface, bool>(nameof(CentresContent));

    public bool CentresContent
    {
        get => GetValue(CentresContentProperty);
        set => SetValue(CentresContentProperty, value);
    }

    private void Centred(bool centres)
    {
        if (_made is not { } engine) return;

        engine.View.Centres = centres;
        _shown.Repaint();
        Synced();
    }

    /// <summary>Whether Ctrl and the wheel magnify what is drawn, about the pointer, from <see cref="LeastMagnification"/> to <see cref="MostMagnification"/>.</summary>
    public static readonly StyledProperty<bool> MagnifiesByWheelProperty = AvaloniaProperty.Register<NexaTextSurface, bool>(nameof(MagnifiesByWheel));

    public bool MagnifiesByWheel
    {
        get => GetValue(MagnifiesByWheelProperty);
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
        set
        {
            _host = value;
            Reshown();
        }
    }

    private ILayoutActions? _host;

    /// <summary>
    /// The host's say in how a link looks, asked for every link with the URL as written and the words it was written as — which is what lets
    /// the help pane mark a <c>locate:</c> link without disturbing those words.
    /// </summary>
    public Func<string, string, LinkLook?>? LinkDecorator
    {
        get => _links;
        set
        {
            _links = value;
            Hosted();
        }
    }

    private Func<string, string, LinkLook?>? _links;

    /// <summary>What a <c>{{…}}</c> written in a diagram is read against. Null leaves one drawn as it was written.</summary>
    public Nexaflow.Markdown.Binding.IDataContext? DataSource
    {
        get => _data;
        set
        {
            _data = value;
            Hosted();
        }
    }

    private Nexaflow.Markdown.Binding.IDataContext? _data;

    /// <summary>Where the view's top stands, as its bar counts it, in this surface's pixels — for a test or a bench moving through the document as a reader does.</summary>
    internal double VerticalOffset => Engine.View.ScrolledDown;

    /// <summary>How far down the view's top can go, as its bar counts it.</summary>
    internal double ScrollableHeight => Math.Max(0, Engine.View.Extent.Height - ViewportHeight);

    /// <summary>How tall the view is, in this surface's pixels.</summary>
    public double ViewportHeight => _shown.Bounds.Height;

    /// <summary>How tall the page is, room round it and all, as the view's bar counts it.</summary>
    internal double ExtentHeight => Engine.View.Extent.Height;

    /// <summary>How wide the page is, its widest line and the room round it, as the view's sideways bar counts it.</summary>
    internal double ExtentWidth => Engine.View.Extent.Width;

    /// <summary>How wide the view is, in this surface's pixels.</summary>
    public double ViewportWidth => _shown.Bounds.Width;

    /// <summary>Scrolls the view so its top stands <paramref name="offset"/> down, as its bar counts it.</summary>
    internal void ScrollToVerticalOffset(double offset) => Engine.View.ScrollTo(offset);

    /// <summary>Where the view's left edge stands, as its sideways bar counts it, in this surface's pixels.</summary>
    internal double HorizontalOffset => Engine.View.ScrolledAcross;

    /// <summary>How far along the view's left edge can go, as its sideways bar counts it.</summary>
    internal double ScrollableWidth => Math.Max(0, ExtentWidth - ViewportWidth);

    /// <summary>Slides the view so its left edge stands <paramref name="offset"/> along, as its sideways bar counts it.</summary>
    internal void ScrollToHorizontalOffset(double offset) => Engine.View.SlideTo(offset);

    /// <summary>Forgets what the reader had opened and chosen in every diagram here, and draws them as their sources say.</summary>
    public void ResetDiagramViews() => Engine.CloseDiagrams();

    // ── Showing it ──────────────────────────────────────────────────────────

    /// <summary>The colours and size it is drawn at, as they stand: the size the host gave, or the shell's where it gave none.</summary>
    private LayoutStyle Drawn =>
        (Palette ?? AvaloniaStyles.FromTheme()) with
        {
            TextSize = double.IsNaN(BaseFontSize) || BaseFontSize <= 0 ? TextTypography.BaseFontSize : BaseFontSize,
            TabWidth = TabWidth,
            ShowsWhitespace = ShowsWhitespace,
            DevicePixel = 1 / Scaling,
        };

    /// <summary>How many device pixels a device-independent pixel is drawn across where this is shown — one, until it is shown.</summary>
    private double Scaling => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    /// <summary>The window this is shown in, while it is: told when it moves to a screen whose pixels are another size.</summary>
    private TopLevel? _window;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_made is null) throw NothingNamed();

        base.OnAttachedToVisualTree(e);

        _window = TopLevel.GetTopLevel(this);
        if (_window is not null) _window.ScalingChanged += Rescaled;

        Reshown();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_window is not null) _window.ScalingChanged -= Rescaled;
        _window = null;

        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Moved to a screen whose pixels are another size: laid again, so its lines stand a whole number of the new pixels apart.</summary>
    private void Rescaled(object? sender, EventArgs e) => Reshown();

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
    /// Tells the engine how the content is shown now — what it is written in, drawn in, whether it may be written in, and what the host says
    /// and answers — which works out itself what that comes to; and the element it is drawn on what it is drawn in.
    /// </summary>
    private void Reshown()
    {
        if (_shown is null || _made is not { } engine) return;

        var style = Drawn;
        _drawnIn = style;

        engine.Show(new ShownAs(style)
        {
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
        Abled();
    }

    /// <summary>
    /// Tells <paramref name="element"/>, shown whole inside something that scrolls it, that all of it may be on screen — what that scrolls is not
    /// this one's to know. Content that scrolls itself is told nothing: the engine keeps its view.
    /// </summary>
    private void Shows(ShownArea? element)
    {
        if (element is null || Engine.View.Scrolls || element.Bounds.Height <= 0 || element.Bounds.Width <= 0) return;

        element.OnScreen = new Rect(0, 0, element.Bounds.Width, element.Bounds.Height);
    }

    /// <summary>
    /// Keeps the room asked for round the document: part of what scrolls, for content that scrolls itself — so the room above it scrolls away
    /// with the first line, as it would on a page — and room round the element for content shown whole.
    /// </summary>
    private void Padded()
    {
        if (_made is null) return;

        var padding = ContentPadding;

        if (Engine.View.Scrolls)
        {
            _shown.Margin = default;
            Engine.View.Inset(padding.Left, padding.Top, padding.Right, padding.Bottom);
        }
        else
        {
            _shown.Margin = padding;
            Engine.View.Inset(0, 0, 0, 0);
        }

        // The prompt stands where the first word would, so it is inset as the document is.
        _prompt.Margin = padding;
    }

    /// <summary>Shows the prompt while nothing is written, and takes it away the moment something is.</summary>
    private void Prompted()
    {
        if (_made is null) return;

        _prompt.Text = Placeholder ?? string.Empty;
        _prompt.FontSize = Drawn.TextSize;
        _prompt.IsVisible = !string.IsNullOrEmpty(Placeholder) && Editor.Written.LengthWritten == 0;
    }

    /// <summary>What a screen reader is told of this, made the first time one asks.</summary>
    private NexaTextSurfaceAutomationPeer? _peer;

    protected override AutomationPeer OnCreateAutomationPeer() => _peer = new NexaTextSurfaceAutomationPeer(this);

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
        Dispatcher.UIThread.Post(() =>
        {
            _outlineChanging = false;
            OutlineChanged?.Invoke(this, EventArgs.Empty);
        }, DispatcherPriority.Background);
    }

    // ── What a block offers ─────────────────────────────────────────────────

    /// <summary>
    /// A picture of one block as it is on the page, for a host keeping one of what a corner button was pressed on — painted from the page's
    /// own tree, cut to where the block came out, so nothing is read again to make it.
    /// </summary>
    public Bitmap? CapturePicture(ContentPart block, IBrush? ground = null) => Pictured(Engine.Places.Where(block), 1, ground);

    /// <summary>
    /// A picture of the whole document as it stands, no bigger than <paramref name="within"/> — for a host showing an overview of content too
    /// big to see at once, which is what a diagram on a viewport of its own needs. Never enlarged past the size it was laid out at.
    /// </summary>
    public Bitmap? CapturePicture(Size within, IBrush? ground = null)
    {
        var size = _shown.Laid.Size;
        if (within.Width <= 0 || within.Height <= 0 || size.Width <= 0 || size.Height <= 0) return null;

        var fit = Math.Min(1, Math.Min(within.Width / size.Width, within.Height / size.Height));

        return Pictured(new LayoutRect(0, 0, size.Width, size.Height), fit, ground);
    }

    /// <summary>What a picture of <paramref name="box"/> of the page comes to, drawn at <paramref name="scale"/>, at this screen's pixel density.</summary>
    private Bitmap? Pictured(LayoutRect box, double scale, IBrush? ground)
    {
        var dpi = 96 * Scaling;

        return AvaloniaPainter.Painted(_shown.Laid.Root, box, scale, (_drawnIn ?? Drawn).Text.Brush(), ground, dpi, dpi);
    }
}
