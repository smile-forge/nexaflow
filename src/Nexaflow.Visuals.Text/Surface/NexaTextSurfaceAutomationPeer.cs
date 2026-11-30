using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Automation.Text;

using System.Windows.Controls;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Text.Surface;

/// <summary>
/// A surface as automation sees it: a field whose text a screen reader reads a range at a time (<see cref="ITextProvider"/>) — the whole
/// document, what is picked out, what is on the page, a word or a line around a point — and whose value a test reads and sets as a text
/// box's. What the content draws, its links among it, is the content's own to say, beneath this.
///
/// <para>
/// <strong>Ranges read slices, never the whole.</strong> A range is two places in the document; what it reads is the characters between
/// them, so reading a line of a long file costs that line. Only the value is the whole text, and only for a document short enough to be
/// held as one string (<see cref="ContentDocument.RopeFrom"/>); past that its value is that much of the start, and the text pattern is the
/// way into the rest.
/// </para>
/// <para>
/// <strong>A pane it scrolls.</strong> Content that scrolls itself is scrolled as any pane is (<see cref="IScrollProvider"/>): by a step,
/// a page or to a share of the way, through the same view its bars and the wheel move — so a screen reader or a test moves through it as
/// a reader does.
/// </para>
/// </summary>
internal sealed class NexaTextSurfaceAutomationPeer(NexaTextSurface owner) : UserControlAutomationPeer(owner), IValueProvider, ITextProvider, IScrollProvider
{
    public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.Value or PatternInterface.Text => this,
        PatternInterface.Scroll when owner.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled => this,
        _ => base.GetPattern(patternInterface),
    };

    // ── Value ───────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public string Value
    {
        get
        {
            var document = owner.Document.Current;
            return document.Length <= ContentDocument.RopeFrom ? document.ToString() : document.Slice(0, ContentDocument.RopeFrom);
        }
    }

    /// <inheritdoc/>
    public bool IsReadOnly => owner.IsReadOnly;

    /// <summary>The document's text made <paramref name="value"/>, as one step the reader can take back.</summary>
    public void SetValue(string value)
    {
        if (owner.IsReadOnly) throw new ElementNotEnabledException();

        owner.Replace(0, owner.Document.Current.Length, value);
    }

    // ── Text ────────────────────────────────────────────────────────────────

    // ── The links in it ─────────────────────────────────────────────────────

    private IReadOnlyList<LaidLink> _links = [];
    private List<AutomationPeer> _linkPeers = [];

    /// <summary>
    /// What stands in the surface — what is beside the page, its bars — and the links of what it draws among it: one invokable
    /// <see cref="AutomationControlType.Hyperlink"/> per link, named by its words, whose value is where it goes. The content is drawn rather
    /// than built from controls, so without these a document is one opaque rectangle to a screen reader and to a UI journey alike. The engine
    /// says what the links are and what following one does; this puts that where UI Automation reads it, and asks again whenever the content
    /// is laid out again.
    /// </summary>
    protected override List<AutomationPeer> GetChildrenCore()
    {
        var links = owner.LaidLinks();
        if (!links.SequenceEqual(_links))
        {
            _links = links;
            _linkPeers = [.. links.Select(link => (AutomationPeer)new LinkPeer(owner, link))];
        }

        return [.. base.GetChildrenCore() ?? [], .. _linkPeers];
    }

    /// <summary>One link. Pressed, it does what a click on it does.</summary>
    private sealed class LinkPeer(NexaTextSurface owner, LaidLink link) : AutomationPeer, IInvokeProvider, IValueProvider
    {
        /// <summary>Follows it as a click would. A link the content has since been laid out again without is gone.</summary>
        public void Invoke()
        {
            if (!owner.Holds(link)) throw new ElementNotAvailableException();
            owner.Open(link);
        }

        /// <summary>Where it goes — read, as a hyperlink's value is everywhere else, and never written.</summary>
        public string Value => link.Target;
        public bool IsReadOnly => true;
        public void SetValue(string value) => throw new ElementNotEnabledException();

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface is PatternInterface.Invoke or PatternInterface.Value ? this : null;

        protected override string GetNameCore() => link.Text;
        protected override string GetHelpTextCore() => link.Tip ?? link.Target;
        protected override string GetItemStatusCore() => string.Empty;
        protected override string GetItemTypeCore() => string.Empty;

        protected override Rect GetBoundingRectangleCore()
        {
            if (PresentationSource.FromVisual(owner) is null) return Rect.Empty;
            var local = owner.FromContent(link.Bounds);
            return new Rect(owner.PointToScreen(local.TopLeft), owner.PointToScreen(local.BottomRight));
        }

        protected override Point GetClickablePointCore() =>
            PresentationSource.FromVisual(owner) is null
                ? new Point(double.NaN, double.NaN)
                : owner.PointToScreen(owner.FromContent(link.At));

        protected override bool IsOffscreenCore() => !owner.IsVisible || !owner.ReachesScreen(link.Bounds);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Hyperlink;
        protected override string GetClassNameCore() => nameof(LaidLink);
        protected override string GetAutomationIdCore() => string.Empty;
        protected override List<AutomationPeer>? GetChildrenCore() => null;
        protected override bool IsEnabledCore() => owner.IsEnabled;
        protected override bool IsContentElementCore() => true;
        protected override bool IsControlElementCore() => true;
        protected override bool IsKeyboardFocusableCore() => false;
        protected override bool HasKeyboardFocusCore() => false;
        protected override void SetFocusCore() { }
        protected override string GetAcceleratorKeyCore() => string.Empty;
        protected override string GetAccessKeyCore() => string.Empty;
        protected override AutomationPeer? GetLabeledByCore() => null;
        protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.None;
        protected override bool IsPasswordCore() => false;
        protected override bool IsRequiredForFormCore() => false;
    }

    internal NexaTextSurface TextSurface => owner;

    /// <inheritdoc/>
    public ITextRangeProvider DocumentRange => new SurfaceTextRange(this, 0, owner.Document.Current.Length);

    /// <inheritdoc/>
    public SupportedTextSelection SupportedTextSelection => SupportedTextSelection.Single;

    /// <inheritdoc/>
    public ITextRangeProvider[] GetSelection()
    {
        var editor = owner.Editor;
        if (!editor.HasSelection) return [new SurfaceTextRange(this, editor.Caret, editor.Caret)];

        return [.. editor.Selection.Select(range => new SurfaceTextRange(this, range.Start, range.End))];
    }

    /// <inheritdoc/>
    public ITextRangeProvider[] GetVisibleRanges()
    {
        var lines = owner.LinesShown();
        var document = owner.Document.Current;

        if (lines.Count == 0) return [new SurfaceTextRange(this, 0, Math.Min(document.Length, ContentDocument.FlatBelow))];

        var start = document.OffsetOf(lines[0].Number - 1);
        var end = document.LineAt(document.OffsetOf(lines[^1].Number - 1)).End;

        return [new SurfaceTextRange(this, start, end)];
    }

    /// <inheritdoc/>
    public ITextRangeProvider RangeFromChild(IRawElementProviderSimple childElement) => DocumentRange;

    /// <inheritdoc/>
    public ITextRangeProvider RangeFromPoint(Point screenLocation)
    {
        var at = Math.Clamp(owner.LaidOut.OffsetAt(owner.InContent(owner.PointFromScreen(screenLocation))), 0, owner.Document.Current.Length);

        return new SurfaceTextRange(this, at, at);
    }

    internal IRawElementProviderSimple Provider => ProviderFromPeer(this);

    // ── Scroll ──────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public bool VerticallyScrollable => owner.ScrollableHeight >= 1;

    /// <inheritdoc/>
    public bool HorizontallyScrollable => owner.ScrollableWidth >= 1;

    /// <inheritdoc/>
    public double VerticalScrollPercent => this.VerticallyScrollable ? Math.Clamp(100 * owner.VerticalOffset / owner.ScrollableHeight, 0, 100) : ScrollPatternIdentifiers.NoScroll;

    /// <inheritdoc/>
    public double HorizontalScrollPercent => this.HorizontallyScrollable ? Math.Clamp(100 * owner.HorizontalOffset / owner.ScrollableWidth, 0, 100) : ScrollPatternIdentifiers.NoScroll;

    /// <inheritdoc/>
    public double VerticalViewSize => owner.ExtentHeight > 0 ? Math.Min(100, 100 * owner.ViewportHeight / owner.ExtentHeight) : 100;

    /// <inheritdoc/>
    public double HorizontalViewSize => owner.ExtentWidth > 0 ? Math.Min(100, 100 * owner.ViewportWidth / owner.ExtentWidth) : 100;

    /// <summary>The view moved by a step — a notch of the wheel — or a page, either way, along whichever way is asked.</summary>
    public void Scroll(ScrollAmount horizontalAmount, ScrollAmount verticalAmount)
    {
        if (!this.IsEnabled()) throw new ElementNotEnabledException();

        if (horizontalAmount != ScrollAmount.NoAmount)
        {
            if (!this.HorizontallyScrollable) throw new InvalidOperationException("The view does not slide sideways.");
            owner.ScrollToHorizontalOffset(owner.HorizontalOffset + Stepped(horizontalAmount, owner.ViewportWidth));
        }

        if (verticalAmount != ScrollAmount.NoAmount)
        {
            if (!this.VerticallyScrollable) throw new InvalidOperationException("The view does not scroll.");
            owner.ScrollToVerticalOffset(owner.VerticalOffset + Stepped(verticalAmount, owner.ViewportHeight));
        }
    }

    /// <summary>The view moved to a share of the way along, either way — <see cref="ScrollPatternIdentifiers.NoScroll"/> leaving that way as it is.</summary>
    public void SetScrollPercent(double horizontalPercent, double verticalPercent)
    {
        if (!this.IsEnabled()) throw new ElementNotEnabledException();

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
        var now = (this.HorizontalScrollPercent, this.VerticalScrollPercent, this.HorizontalViewSize, this.VerticalViewSize, this.HorizontallyScrollable, this.VerticallyScrollable);
        var was = _told ?? now;
        _told = now;

        if (was.Across != now.Item1) this.RaisePropertyChangedEvent(ScrollPatternIdentifiers.HorizontalScrollPercentProperty, was.Across, now.Item1);
        if (was.Down != now.Item2) this.RaisePropertyChangedEvent(ScrollPatternIdentifiers.VerticalScrollPercentProperty, was.Down, now.Item2);
        if (was.Wide != now.Item3) this.RaisePropertyChangedEvent(ScrollPatternIdentifiers.HorizontalViewSizeProperty, was.Wide, now.Item3);
        if (was.Tall != now.Item4) this.RaisePropertyChangedEvent(ScrollPatternIdentifiers.VerticalViewSizeProperty, was.Tall, now.Item4);
        if (was.Slides != now.Item5) this.RaisePropertyChangedEvent(ScrollPatternIdentifiers.HorizontallyScrollableProperty, was.Slides, now.Item5);
        if (was.Scrolls != now.Item6) this.RaisePropertyChangedEvent(ScrollPatternIdentifiers.VerticallyScrollableProperty, was.Scrolls, now.Item6);
    }
}

/// <summary>
/// A stretch of a surface's document as automation reads it: two places, moved by characters, words, lines and the whole; read a slice
/// at a time; bounded on the screen where it is laid.
/// </summary>
internal sealed class SurfaceTextRange(NexaTextSurfaceAutomationPeer peer, int start, int end) : ITextRangeProvider
{
    private int _start = start;
    private int _end = end;

    private ContentDocument Document => peer.TextSurface.Document.Current;

    /// <summary>Both ends kept inside the document as it now reads, and in order.</summary>
    private (int Start, int End) Ends
    {
        get
        {
            var length = this.Document.Length;
            var (low, high) = (Math.Clamp(_start, 0, length), Math.Clamp(_end, 0, length));

            return low <= high ? (low, high) : (high, low);
        }
    }

    public ITextRangeProvider Clone() => new SurfaceTextRange(peer, _start, _end);

    public bool Compare(ITextRangeProvider range) => range is SurfaceTextRange other && other.Ends == this.Ends;

    public int CompareEndpoints(TextPatternRangeEndpoint endpoint, ITextRangeProvider targetRange, TextPatternRangeEndpoint targetEndpoint)
    {
        if (targetRange is not SurfaceTextRange other) throw new ArgumentException("A range of another control.", nameof(targetRange));

        return Endpoint(endpoint).CompareTo(other.Endpoint(targetEndpoint));
    }

    public void ExpandToEnclosingUnit(TextUnit unit) => (_start, _end) = ContentTextUnits.Enclosing(this.Document, this.Ends.Start, Unit(unit));

    public ITextRangeProvider? FindAttribute(int attribute, object value, bool backward) => null;

    public ITextRangeProvider? FindText(string text, bool backward, bool ignoreCase)
    {
        var (from, to) = this.Ends;

        return ContentTextUnits.Found(this.Document, from, to, text, backward, ignoreCase) is { } found ? new SurfaceTextRange(peer, found.Start, found.End) : null;
    }

    public object GetAttributeValue(int attribute) =>
        attribute == TextPattern.IsReadOnlyAttribute.Id ? peer.TextSurface.IsReadOnly : AutomationElementIdentifiers.NotSupported;

    public double[] GetBoundingRectangles()
    {
        var (from, to) = this.Ends;
        var shown = peer.TextSurface;
        var rects = to > from ? shown.Root.RangeRects(from, to - from) : [shown.Root.CaretRect(from)];
        var bounds = new List<double>(rects.Count * 4);

        foreach (var rect in rects)
        {
            if (rect.IsEmpty) continue;

            // Where it stands on the element, measured from the view where there is one, and so on the screen.
            var on = shown.FromContent(rect);
            var corner = shown.PointToScreen(on.TopLeft);
            bounds.AddRange([corner.X, corner.Y, on.Width, on.Height]);
        }

        return [.. bounds];
    }

    public IRawElementProviderSimple GetEnclosingElement() => peer.Provider;

    public string GetText(int maxLength)
    {
        var (from, to) = this.Ends;
        var length = maxLength < 0 ? to - from : Math.Min(maxLength, to - from);

        return this.Document.Slice(from, length);
    }

    public int Move(TextUnit unit, int count)
    {
        // A range moved is first made one unit wide, then moved that many units, as UI Automation says.
        var (document, read) = (this.Document, Unit(unit));
        var start = ContentTextUnits.Enclosing(document, this.Ends.Start, read).Start;
        var (at, moved) = ContentTextUnits.Stepped(document, start, read, count);

        (_start, _end) = ContentTextUnits.Enclosing(document, at, read);
        return moved;
    }

    public int MoveEndpointByUnit(TextPatternRangeEndpoint endpoint, TextUnit unit, int count)
    {
        var (at, moved) = ContentTextUnits.Stepped(this.Document, this.Endpoint(endpoint), Unit(unit), count);

        this.Set(endpoint, at);
        return moved;
    }

    public void MoveEndpointByRange(TextPatternRangeEndpoint endpoint, ITextRangeProvider targetRange, TextPatternRangeEndpoint targetEndpoint)
    {
        if (targetRange is not SurfaceTextRange other) throw new ArgumentException("A range of another control.", nameof(targetRange));

        this.Set(endpoint, other.Endpoint(targetEndpoint));
    }

    public void Select()
    {
        var (from, to) = this.Ends;
        peer.TextSurface.Editor.Select(from, to - from);
    }

    public void AddToSelection() => throw new InvalidOperationException("Only one stretch is picked out at a time.");

    public void RemoveFromSelection() => throw new InvalidOperationException("Only one stretch is picked out at a time.");

    public void ScrollIntoView(bool alignToTop) =>
        peer.TextSurface.ScrollToLine(this.Document.LineOf(this.Ends.Start), alignToTop ? ShownPlace.Top : ShownPlace.Nearest);

    public IRawElementProviderSimple[] GetChildren() => [];

    // ── Mechanics ───────────────────────────────────────────────────────────

    private int Endpoint(TextPatternRangeEndpoint endpoint) => endpoint == TextPatternRangeEndpoint.Start ? this.Ends.Start : this.Ends.End;

    /// <summary>One end moved to <paramref name="at"/>, the other with it where it would otherwise be passed.</summary>
    private void Set(TextPatternRangeEndpoint endpoint, int at)
    {
        var (from, to) = this.Ends;

        if (endpoint == TextPatternRangeEndpoint.Start) (_start, _end) = (at, Math.Max(at, to));
        else (_start, _end) = (Math.Min(from, at), at);
    }

    /// <summary>The unit automation names, as the document is read by (<see cref="ContentTextUnits"/>): a format run is read as a word, a paragraph as a line, a page as the whole.</summary>
    private static ContentTextUnit Unit(TextUnit unit) => unit switch
    {
        TextUnit.Character => ContentTextUnit.Character,
        TextUnit.Format or TextUnit.Word => ContentTextUnit.Word,
        TextUnit.Line or TextUnit.Paragraph => ContentTextUnit.Line,
        _ => ContentTextUnit.Document,
    };
}
