using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Avalonia.Automation;
using Nexaflow.Visuals.Avalonia.Automation.Text;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// A surface as automation sees it: a field whose text a screen reader reads a range at a time (<see cref="ITextPatternProvider"/>) — the whole
/// document, what is picked out, what is on the page, a word or a line around a point — and whose value a test reads and sets as a text box's.
/// What the content draws, its links among it, is the content's own to say, beneath this.
///
/// <para>
/// <strong>The text pattern is ours.</strong> Avalonia has none; the window's own UI Automation bridge (<see cref="AutomationBridge"/>) reads it
/// from this peer, so in a window that bridge is installed on a screen reader walks the document as it walks the WPF surface's. Everywhere else
/// the value, the scrolling and the links still reach it through Avalonia's own bridge.
/// </para>
/// <para>
/// <strong>Ranges read slices, never the whole.</strong> A range is two places in the document; what it reads is the characters between them, so
/// reading a line of a long file costs that line. Only the value is the whole text, and only for a document short enough to be held as one string
/// (<see cref="ContentDocument.RopeFrom"/>); past that its value is that much of the start, and the text pattern is the way into the rest.
/// </para>
/// <para>
/// <strong>A pane it scrolls.</strong> Content that scrolls itself is scrolled as any pane is (<see cref="IScrollProvider"/>): by a step, a page or
/// to a share of the way, through the same view its bars and the wheel move — so a screen reader or a test moves through it as a reader does.
/// </para>
/// </summary>
internal sealed class NexaTextSurfaceAutomationPeer(NexaTextSurface owner)
    : ControlAutomationPeer(owner), IValueProvider, ITextPatternProvider, IScrollProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Document;

    protected override string GetClassNameCore() => nameof(NexaTextSurface);

    protected override object? GetProviderCore(Type providerType) =>
        providerType == typeof(IScrollProvider) && owner.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled ? null : base.GetProviderCore(providerType);

    // ── Value ───────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public string? Value
    {
        get
        {
            var written = owner.Editor.Written;
            return written.LengthWritten <= ContentDocument.RopeFrom ? written.AllWritten() : written.WrittenBetween(0, ContentDocument.RopeFrom);
        }
    }

    /// <inheritdoc/>
    public bool IsReadOnly => owner.IsReadOnly;

    /// <summary>The document's text made <paramref name="value"/>, as one step the reader can take back.</summary>
    public void SetValue(string? value)
    {
        if (owner.IsReadOnly) throw new ElementNotEnabledException();

        owner.Replace(0, owner.Editor.Written.LengthWritten, value ?? string.Empty);
    }

    // ── The links in it ─────────────────────────────────────────────────────

    private IReadOnlyList<LaidLink> _links = [];
    private List<AutomationPeer> _linkPeers = [];

    /// <summary>
    /// What stands in the surface — what is beside the page, its bars — and the links of what it draws among it: one invokable
    /// <see cref="AutomationControlType.Hyperlink"/> per link, named by its words, whose value is where it goes. The content is drawn rather than
    /// built from controls, so without these a document is one opaque rectangle to a screen reader and to a UI journey alike. The engine says what
    /// the links are and what following one does; this puts that where UI Automation reads it, and asks again whenever the content is laid out
    /// again (<see cref="Relaid"/>).
    /// </summary>
    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
    {
        var links = owner.LaidLinks();
        if (!links.SequenceEqual(_links))
        {
            _links = links;
            _linkPeers = [.. links.Select(link => (AutomationPeer)new LinkPeer(owner, this, link))];
        }

        return [.. base.GetChildrenCore() ?? [], .. _linkPeers];
    }

    /// <summary>The content was laid out again: the links a screen reader was told of are asked for again.</summary>
    internal void Relaid() => InvalidateChildren();

    /// <summary>One link. Pressed, it does what a click on it does.</summary>
    private sealed class LinkPeer(NexaTextSurface owner, NexaTextSurfaceAutomationPeer holder, LaidLink link) : AutomationPeer, IInvokeProvider, IValueProvider
    {
        /// <summary>Follows it as a click would. A link the content has since been laid out again without is gone.</summary>
        public void Invoke()
        {
            if (!owner.Holds(link)) throw new ElementNotAvailableException();
            owner.Open(link);
        }

        /// <summary>Where it goes — read, as a hyperlink's value is everywhere else, and never written.</summary>
        public string? Value => link.Target;

        public bool IsReadOnly => true;

        public void SetValue(string? value) => throw new ElementNotEnabledException();

        protected override string GetNameCore() => link.Text;

        protected override string? GetHelpTextCore() => link.Tip ?? link.Target;

        protected override string? GetItemStatusCore() => string.Empty;

        protected override string? GetItemTypeCore() => string.Empty;

        /// <summary>Where it stands, in the window's client area: drawn where the content laid it, measured from the view.</summary>
        protected override Rect GetBoundingRectangleCore() =>
            TopLevel.GetTopLevel(owner) is { } window && owner.FromContent(link.Bounds) is var local && owner.TranslatePoint(local.TopLeft, window) is { } corner
                ? new Rect(corner, local.Size)
                : default;

        protected override bool IsOffscreenCore() => !owner.IsEffectivelyVisible || !owner.ReachesScreen(link.Bounds);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Hyperlink;

        protected override string GetClassNameCore() => nameof(LaidLink);

        protected override string? GetAutomationIdCore() => string.Empty;

        protected override IReadOnlyList<AutomationPeer> GetOrCreateChildrenCore() => [];

        protected override AutomationPeer? GetParentCore() => holder;

        protected override bool IsEnabledCore() => owner.IsEffectivelyEnabled;

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;

        protected override bool IsKeyboardFocusableCore() => false;

        protected override bool HasKeyboardFocusCore() => false;

        protected override void SetFocusCore()
        {
        }

        protected override bool ShowContextMenuCore() => false;

        /// <summary>Brought into view as the page brings any place: the line it is laid on scrolled onto the screen.</summary>
        protected override void BringIntoViewCore() => owner.BringOnto(link.Bounds);

        protected override string? GetAcceleratorKeyCore() => string.Empty;

        protected override string? GetAccessKeyCore() => string.Empty;

        protected override AutomationPeer? GetLabeledByCore() => null;

        protected override bool TrySetParent(AutomationPeer? parent) => ReferenceEquals(parent, holder);
    }

    // ── Text ────────────────────────────────────────────────────────────────

    internal NexaTextSurface TextSurface => owner;

    /// <inheritdoc/>
    public ITextPatternRange DocumentRange => new SurfaceTextRange(this, 0, owner.Editor.Written.LengthWritten);

    /// <inheritdoc/>
    public TextSelectionSupport SupportedTextSelection => TextSelectionSupport.Single;

    /// <inheritdoc/>
    public IReadOnlyList<ITextPatternRange> GetSelection()
    {
        var editor = owner.Editor;
        if (!editor.HasSelection) return [new SurfaceTextRange(this, editor.Caret, editor.Caret)];

        return [.. editor.Selection.Select(range => new SurfaceTextRange(this, range.Start, range.End))];
    }

    /// <inheritdoc/>
    public IReadOnlyList<ITextPatternRange> GetVisibleRanges()
    {
        var lines = owner.LinesShown();
        var written = owner.Editor.Written;

        // Content laid without lines - rendered prose, a diagram - is the stretch drawn where the view stands, as the surface says it.
        if (lines.Count == 0)
            return owner.ShownFrom is >= 0 and var from
                ? [new SurfaceTextRange(this, Math.Min(from, written.LengthWritten), Math.Clamp(owner.ShownUntil, from, written.LengthWritten))]
                : [new SurfaceTextRange(this, 0, Math.Min(written.LengthWritten, ContentDocument.FlatBelow))];

        var start = written.LineWrittenAt(lines[0].Number - 1);
        var end = written.LineAroundWritten(written.LineWrittenAt(lines[^1].Number - 1)).End;

        return [new SurfaceTextRange(this, start, end)];
    }

    /// <inheritdoc/>
    /// <remarks>A link is laid in the document's own text, so its range is the document, as the WPF surface answers.</remarks>
    public ITextPatternRange RangeFromChild(AutomationPeer child) => DocumentRange;

    /// <inheritdoc/>
    public ITextPatternRange RangeFromPoint(Point point)
    {
        var window = TopLevel.GetTopLevel(owner);
        var onSurface = window is not null && window.TranslatePoint(point, owner) is { } at ? at : point;
        var offset = Math.Clamp(owner.LaidOut.OffsetAt(owner.InContent(onSurface)), 0, owner.Editor.Written.LengthWritten);

        return new SurfaceTextRange(this, offset, offset);
    }

    /// <inheritdoc/>
    public event EventHandler? TextSelectionChanged;

    /// <inheritdoc/>
    public event EventHandler? TextChanged;

    /// <summary>What is picked out changed: whoever reads the text is told.</summary>
    internal void Selected() => TextSelectionChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>What is written changed: whoever reads the text is told.</summary>
    internal void Rewritten() => TextChanged?.Invoke(this, EventArgs.Empty);

    // ── Scroll ──────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public bool VerticallyScrollable => owner.ScrollableHeight >= 1;

    /// <inheritdoc/>
    public bool HorizontallyScrollable => owner.ScrollableWidth >= 1;

    /// <inheritdoc/>
    public double VerticalScrollPercent =>
        VerticallyScrollable ? Math.Clamp(100 * owner.VerticalOffset / owner.ScrollableHeight, 0, 100) : ScrollPatternIdentifiers.NoScroll;

    /// <inheritdoc/>
    public double HorizontalScrollPercent =>
        HorizontallyScrollable ? Math.Clamp(100 * owner.HorizontalOffset / owner.ScrollableWidth, 0, 100) : ScrollPatternIdentifiers.NoScroll;

    /// <inheritdoc/>
    public double VerticalViewSize => owner.ExtentHeight > 0 ? Math.Min(100, 100 * owner.ViewportHeight / owner.ExtentHeight) : 100;

    /// <inheritdoc/>
    public double HorizontalViewSize => owner.ExtentWidth > 0 ? Math.Min(100, 100 * owner.ViewportWidth / owner.ExtentWidth) : 100;

    /// <summary>The view moved by a step — a notch of the wheel — or a page, either way, along whichever way is asked.</summary>
    public void Scroll(ScrollAmount horizontalAmount, ScrollAmount verticalAmount)
    {
        if (!IsEnabled()) throw new ElementNotEnabledException();

        if (horizontalAmount != ScrollAmount.NoAmount)
        {
            if (!HorizontallyScrollable) throw new InvalidOperationException("The view does not slide sideways.");
            owner.ScrollToHorizontalOffset(owner.HorizontalOffset + Stepped(horizontalAmount, owner.ViewportWidth));
        }

        if (verticalAmount != ScrollAmount.NoAmount)
        {
            if (!VerticallyScrollable) throw new InvalidOperationException("The view does not scroll.");
            owner.ScrollToVerticalOffset(owner.VerticalOffset + Stepped(verticalAmount, owner.ViewportHeight));
        }
    }

    /// <summary>The view moved to a share of the way along, either way — <see cref="ScrollPatternIdentifiers.NoScroll"/> leaving that way as it is.</summary>
    public void SetScrollPercent(double horizontalPercent, double verticalPercent)
    {
        if (!IsEnabled()) throw new ElementNotEnabledException();

        if (horizontalPercent != ScrollPatternIdentifiers.NoScroll) owner.ScrollToHorizontalOffset(owner.ScrollableWidth * Share(horizontalPercent));
        if (verticalPercent != ScrollPatternIdentifiers.NoScroll) owner.ScrollToVerticalOffset(owner.ScrollableHeight * Share(verticalPercent));
    }

    /// <summary>How far <paramref name="amount"/> moves a view <paramref name="view"/> long: a notch of the wheel, or the view's length.</summary>
    private static double Stepped(ScrollAmount amount, double view) => amount switch
    {
        ScrollAmount.SmallDecrement => -NexaTextSurface.Notch,
        ScrollAmount.SmallIncrement => NexaTextSurface.Notch,
        ScrollAmount.LargeDecrement => -Math.Max(1, view),
        ScrollAmount.LargeIncrement => Math.Max(1, view),
        _ => 0,
    };

    /// <summary>A percentage as the share of the way it says, refused outside nought to a hundred.</summary>
    private static double Share(double percent) =>
        percent is >= 0 and <= 100 ? percent / 100 : throw new ArgumentOutOfRangeException(nameof(percent), percent, "A share of the way runs from 0 to 100.");

    /// <summary>Where the view stood as a screen reader was last told, null before it has been told anything.</summary>
    private (double Across, double Down, double Wide, double Tall, bool Slides, bool Scrolls)? _told;

    /// <summary>Tells whoever is listening that the view moved, or what it stands over changed size — each thing that changed since last told.</summary>
    internal void Scrolled()
    {
        var now = (HorizontalScrollPercent, VerticalScrollPercent, HorizontalViewSize, VerticalViewSize, HorizontallyScrollable, VerticallyScrollable);
        var was = _told ?? now;
        _told = now;

        if (was.Across != now.HorizontalScrollPercent) RaisePropertyChangedEvent(ScrollPatternIdentifiers.HorizontalScrollPercentProperty, was.Across, now.HorizontalScrollPercent);
        if (was.Down != now.VerticalScrollPercent) RaisePropertyChangedEvent(ScrollPatternIdentifiers.VerticalScrollPercentProperty, was.Down, now.VerticalScrollPercent);
        if (was.Wide != now.HorizontalViewSize) RaisePropertyChangedEvent(ScrollPatternIdentifiers.HorizontalViewSizeProperty, was.Wide, now.HorizontalViewSize);
        if (was.Tall != now.VerticalViewSize) RaisePropertyChangedEvent(ScrollPatternIdentifiers.VerticalViewSizeProperty, was.Tall, now.VerticalViewSize);
        if (was.Slides != now.HorizontallyScrollable) RaisePropertyChangedEvent(ScrollPatternIdentifiers.HorizontallyScrollableProperty, was.Slides, now.HorizontallyScrollable);
        if (was.Scrolls != now.VerticallyScrollable) RaisePropertyChangedEvent(ScrollPatternIdentifiers.VerticallyScrollableProperty, was.Scrolls, now.VerticallyScrollable);
    }
}

/// <summary>
/// A stretch of a surface's document as automation reads it: two places, moved by characters, words, lines and the whole; read a slice at a time;
/// bounded on the screen where it is laid.
/// </summary>
internal sealed class SurfaceTextRange(NexaTextSurfaceAutomationPeer peer, int start, int end) : ITextPatternRange
{
    private int _start = start;
    private int _end = end;

    /// <summary>What is written, asked of the parser of what the surface shows.</summary>
    private IWrittenSource Written => peer.TextSurface.Editor.Written;

    /// <summary>Both ends kept inside the document as it now reads, and in order.</summary>
    private (int Start, int End) Ends
    {
        get
        {
            var length = Written.LengthWritten;
            var (low, high) = (Math.Clamp(_start, 0, length), Math.Clamp(_end, 0, length));

            return low <= high ? (low, high) : (high, low);
        }
    }

    public ITextPatternRange Clone() => new SurfaceTextRange(peer, _start, _end);

    public bool Compare(ITextPatternRange range) => range is SurfaceTextRange other && other.Ends == Ends;

    public int CompareEndpoints(TextRangeEndpoint endpoint, ITextPatternRange targetRange, TextRangeEndpoint targetEndpoint)
    {
        if (targetRange is not SurfaceTextRange other) throw new ArgumentException("A range of another control.", nameof(targetRange));

        return Endpoint(endpoint).CompareTo(other.Endpoint(targetEndpoint));
    }

    public void ExpandToEnclosingUnit(TextRangeUnit unit) => (_start, _end) = ContentTextUnits.Enclosing(Written, Ends.Start, Unit(unit));

    public ITextPatternRange? FindAttribute(TextRangeAttribute attribute, object? value, bool backward) => null;

    public ITextPatternRange? FindText(string text, bool backward, bool ignoreCase)
    {
        var (from, to) = Ends;

        return ContentTextUnits.Found(Written, from, to, text, backward, ignoreCase) is { } found ? new SurfaceTextRange(peer, found.Start, found.End) : null;
    }

    public object? GetAttributeValue(TextRangeAttribute attribute) =>
        attribute == TextRangeAttribute.IsReadOnly ? peer.TextSurface.IsReadOnly : TextAttributeValue.NotSupported;

    public IReadOnlyList<Rect> GetBoundingRectangles()
    {
        var (from, to) = Ends;
        var shown = peer.TextSurface;
        if (TopLevel.GetTopLevel(shown) is not { } window) return [];

        var rects = to > from ? shown.Root.RangeRects(from, to - from) : [shown.Root.CaretRect(from)];
        var bounds = new List<Rect>(rects.Count);

        foreach (var rect in rects)
        {
            if (rect.IsEmpty) continue;

            // Where it stands on the element, measured from the view where there is one, and so in the window.
            var on = shown.FromContent(rect);
            if (shown.TranslatePoint(on.TopLeft, window) is { } corner) bounds.Add(new Rect(corner, on.Size));
        }

        return bounds;
    }

    public AutomationPeer GetEnclosingElement() => peer;

    public string GetText(int maxLength)
    {
        var (from, to) = Ends;
        var length = maxLength < 0 ? to - from : Math.Min(maxLength, to - from);

        return Written.WrittenBetween(from, length);
    }

    public int Move(TextRangeUnit unit, int count)
    {
        // A range moved is first made one unit wide, then moved that many units, as UI Automation says.
        var (written, read) = (Written, Unit(unit));
        var start = ContentTextUnits.Enclosing(written, Ends.Start, read).Start;
        var (at, moved) = ContentTextUnits.Stepped(written, start, read, count);

        (_start, _end) = ContentTextUnits.Enclosing(written, at, read);
        return moved;
    }

    public int MoveEndpointByUnit(TextRangeEndpoint endpoint, TextRangeUnit unit, int count)
    {
        var (at, moved) = ContentTextUnits.Stepped(Written, Endpoint(endpoint), Unit(unit), count);

        Set(endpoint, at);
        return moved;
    }

    public void MoveEndpointByRange(TextRangeEndpoint endpoint, ITextPatternRange targetRange, TextRangeEndpoint targetEndpoint)
    {
        if (targetRange is not SurfaceTextRange other) throw new ArgumentException("A range of another control.", nameof(targetRange));

        Set(endpoint, other.Endpoint(targetEndpoint));
    }

    public void Select()
    {
        var (from, to) = Ends;
        var editor = peer.TextSurface.Editor;

        // An empty range picked out is where the caret goes: it is how a screen reader puts the caret at a place.
        if (to == from) editor.MoveCaretTo(from);
        else editor.Select(from, to - from);
    }

    public void AddToSelection() => throw new InvalidOperationException("Only one stretch is picked out at a time.");

    public void RemoveFromSelection() => throw new InvalidOperationException("Only one stretch is picked out at a time.");

    public void ScrollIntoView(bool alignToTop) =>
        peer.TextSurface.ScrollToLine(Written.LineOfWritten(Ends.Start), alignToTop ? ShownPlace.Top : ShownPlace.Nearest);

    public IReadOnlyList<AutomationPeer> GetChildren() => [];

    // ── Mechanics ───────────────────────────────────────────────────────────

    private int Endpoint(TextRangeEndpoint endpoint) => endpoint == TextRangeEndpoint.Start ? Ends.Start : Ends.End;

    /// <summary>One end moved to <paramref name="at"/>, the other with it where it would otherwise be passed.</summary>
    private void Set(TextRangeEndpoint endpoint, int at)
    {
        var (from, to) = Ends;

        if (endpoint == TextRangeEndpoint.Start) (_start, _end) = (at, Math.Max(at, to));
        else (_start, _end) = (Math.Min(from, at), at);
    }

    /// <summary>
    /// The unit automation names, as the document is read by (<see cref="ContentTextUnits"/>): a format run is read as a word, a paragraph as a line,
    /// a page as the whole.
    /// </summary>
    private static ContentTextUnit Unit(TextRangeUnit unit) => unit switch
    {
        TextRangeUnit.Character => ContentTextUnit.Character,
        TextRangeUnit.Format or TextRangeUnit.Word => ContentTextUnit.Word,
        TextRangeUnit.Line or TextRangeUnit.Paragraph => ContentTextUnit.Line,
        _ => ContentTextUnit.Document,
    };
}
