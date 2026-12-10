using System;
using System.Collections.Generic;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// The view of the page the engine lays, held here in the content's own units, whatever draws it: which part of the page is on screen, how
/// large the page has come to, how far it scrolls and slides, the room kept round the content and the room it is laid in. What shows content
/// reads and moves the view here, and is told when it moved (<see cref="ContentChanged.View"/>).
///
/// <para>
/// <strong>The engine's, not the control's.</strong> The engine decides what to read and lay from what is on screen (<see cref="OnScreen"/>),
/// holds the reader still while what stands above them comes to its height, and brings a place onto the page; so where the view stands is its
/// to keep too. What shows the content draws the part the view stands over, measured from the view's corner (<see cref="Origin"/>), and turns
/// a scrollbar, the wheel and the keys into moves of the view.
/// </para>
/// <para>
/// <strong>Why it is measured from the view.</strong> Drawing takes its places in single precision: a line millions of pixels down a long
/// document, handed over where it stands on the page, lands somewhere else, or nowhere. Measured from the view, nothing drawn is ever further
/// than a screen or two from nought, however long the document.
/// </para>
/// <para>
/// Content shown whole inside something that scrolls it — a reply in a conversation — has no view of its own (<see cref="Scrolls"/> is false):
/// it is drawn where it stands, and whatever holds it says which part of it is on screen.
/// </para>
/// </summary>
public sealed class ContentView
{
    private readonly ContentEngine _engine;

    internal ContentView(ContentEngine engine) => _engine = engine;

    /// <summary>The part of the page on screen, in the content's own units, or null where all of it may be looked at.</summary>
    private LayoutRect? _showing;

    /// <summary>Room kept round the content inside the view — part of what scrolls, in the content's own units: left, top, right, bottom.</summary>
    private (double Left, double Top, double Right, double Bottom) _inset;

    /// <summary>How far the view could scroll through when it was last said to have moved.</summary>
    private LayoutSize _extentTold;

    /// <summary>The width a page of reading is set in, where nothing gives the content a width to keep to.</summary>
    private const double PageRoom = 680;

    /// <summary>Whether the content scrolls itself — the engine keeping a view of the page — rather than being shown whole inside something that scrolls it.</summary>
    public bool Scrolls { get; set; }

    /// <summary>Whether the view slides sideways as well — for lines kept whole that reach past the page's edge.</summary>
    public bool Slides { get; set; }

    /// <summary>The screen the view is drawn on, in the screen's own units — what it was last sized to (<see cref="Sized"/>).</summary>
    private (double Width, double Height) _screen;

    /// <summary>
    /// How many of the screen's units a unit of the content is drawn as, for content that scrolls itself: what is laid drawn larger or smaller,
    /// never laid again — content laid at its own size, a PDF's pages, is sharp at every size. One unless something magnifies it
    /// (<see cref="MagnifyTo"/>); text grows by being laid in a larger size instead, and is drawn at one.
    /// </summary>
    public double Magnification { get; private set; } = 1;

    /// <summary>Whether content narrower than the screen stands in the middle of it, as pages do, rather than at its leading edge.</summary>
    public bool Centres { get; set; }

    /// <summary>How far, in the screen's units, content narrower than the screen stands in from its leading edge to stand in its middle.</summary>
    public double CentredBy => Scrolls && Centres ? Math.Max(0, (_screen.Width - (Extent.Width * Magnification)) / 2) : 0;

    /// <summary>
    /// Draws the content <paramref name="magnification"/> times as large, the place under <paramref name="about"/> — a point on the screen, its
    /// middle where none is said — kept where it is on the screen.
    /// </summary>
    public void MagnifyTo(double magnification, LayoutPoint? about = null)
    {
        if (!Scrolls || magnification <= 0 || !double.IsFinite(magnification) || magnification == Magnification) return;

        var at = about ?? new LayoutPoint(_screen.Width / 2, _screen.Height / 2);
        var under = ToContent(at);
        Magnification = magnification;

        ViewAt(under.X - ((at.X - CentredBy) / magnification), under.Y - (at.Y / magnification), _screen.Width / magnification, _screen.Height / magnification);
        _engine.ViewMoved();
    }

    /// <summary>A point on the screen, as a place on the page under it.</summary>
    public LayoutPoint ToContent(LayoutPoint onScreen) =>
        new(Origin.X + ((onScreen.X - CentredBy) / Magnification), Origin.Y + (onScreen.Y / Magnification));

    /// <summary>A place on the page, as the point on the screen it is drawn at.</summary>
    public LayoutPoint ToScreen(LayoutPoint content) =>
        new(((content.X - Origin.X) * Magnification) + CentredBy, (content.Y - Origin.Y) * Magnification);

    /// <summary>
    /// The part of the page on screen, or null where all of it may be looked at: only what is near it is laid and painted, and what is far from
    /// it let go. Content shown whole is told this by whatever holds it; told it at all, wherever the screen was being moved to has been reached.
    /// </summary>
    public LayoutRect? OnScreen
    {
        get => _showing;
        set
        {
            Moving = false;
            if (_showing == value) return;

            _showing = value;
            _engine.ScreenMoved();
        }
    }

    /// <summary>
    /// The screen moved down the page by <paramref name="by"/> with what the reader was looking at, as the page under it came to another
    /// height — the same stretch of content on screen, so nothing is told and nothing more is laid for it.
    /// </summary>
    internal void Carried(double by)
    {
        if (_showing is { } screen) _showing = new LayoutRect(screen.X, screen.Y + by, screen.Width, screen.Height);
    }

    /// <summary>
    /// Whether whatever shows the content is moving the screen — a place brought onto the page, or the page put somewhere — and has not said
    /// where it came to: the page is not held still by what was on screen, which the reader is leaving. Set where the engine brings a place onto
    /// the page and by whatever moves the screen itself; let go when the screen is next said (<see cref="OnScreen"/>), and by whatever shows
    /// the content once the move is done.
    /// </summary>
    public bool Moving { get; set; }

    /// <summary>Where the view's top-left stands on the page — what everything drawn is measured from. Nought for content shown whole.</summary>
    public LayoutVector Origin => Scrolls && _showing is { } view ? new LayoutVector(view.X, view.Y) : default;

    /// <summary>What the page is laid as now: what a carry would make of it while one is being dragged, and what is laid otherwise.</summary>
    private Laid Page => _engine.Preview?.Laid ?? _engine.Laid;

    /// <summary>How large the page has come to, room round it and all.</summary>
    public LayoutSize Extent
    {
        get
        {
            var size = Page.Size;
            return new LayoutSize(size.Width + _inset.Left + _inset.Right, size.Height + _inset.Top + _inset.Bottom);
        }
    }

    /// <summary>How far down the page the view's top stands, the room above the content counted.</summary>
    public double ScrolledDown => _showing is { } view ? view.Y + _inset.Top : 0;

    /// <summary>How far along the page the view's left edge stands, the room before the content counted.</summary>
    public double ScrolledAcross => _showing is { } view ? view.X + _inset.Left : 0;

    /// <summary>The room kept at either side of the content inside the view, which is room it is not laid in.</summary>
    internal double Sides => _inset.Left + _inset.Right;

    /// <summary>
    /// Keeps <paramref name="left"/>, <paramref name="top"/>, <paramref name="right"/> and <paramref name="bottom"/> of room round the content,
    /// in its own units — part of the page, so it scrolls away with the first line — and lays it again where the room at its sides changed,
    /// since that is room it is no longer laid in.
    /// </summary>
    public void Inset(double left, double top, double right, double bottom)
    {
        if (_inset == (left, top, right, bottom)) return;

        var (x, y) = _showing is { } view ? (view.X + _inset.Left, view.Y + _inset.Top) : (0, 0);
        var sides = Sides != left + right;
        _inset = (left, top, right, bottom);

        if (sides) _engine.Reroomed();

        // Where the view stood against the room kept round the content stays where it stood.
        ViewAt(x - left, y - top, _showing?.Width ?? 0, _showing?.Height ?? 0);
    }

    /// <summary>
    /// The screen the view is drawn on is <paramref name="width"/> by <paramref name="height"/> of its own units — the view as much of the page
    /// as that shows at its magnification, standing where it stood, as far as the content lets it.
    /// </summary>
    public void Sized(double width, double height)
    {
        _screen = (width, height);

        var (x, y) = _showing is { } view ? (view.X, view.Y) : (-_inset.Left, -_inset.Top);
        ViewAt(x, y, width / Magnification, height / Magnification);
    }

    /// <summary>The view kept inside the content, after the content was laid again — and said to have moved where that moved it.</summary>
    internal void Kept()
    {
        if (_showing is { } view) ViewAt(view.X, view.Y, view.Width, view.Height);
    }

    /// <summary>Scrolls the view so its top stands <paramref name="down"/> down the page, as a scrollbar counts it.</summary>
    public void ScrollTo(double down)
    {
        if (_showing is not { } view) return;

        ViewAt(view.X, down - _inset.Top, view.Width, view.Height);
    }

    /// <summary>Stands the view's top at <paramref name="top"/> on the page — what a line gone to is stood at.</summary>
    internal void TopAt(double top)
    {
        if (_showing is not { } view) return;

        ViewAt(view.X, top, view.Width, view.Height);
    }

    /// <summary>Slides the view so its left edge stands <paramref name="across"/> along the page, as a scrollbar counts it.</summary>
    public void SlideTo(double across)
    {
        if (_showing is not { } view || !Slides) return;

        ViewAt(across - _inset.Left, view.Y, view.Width, view.Height);
    }

    /// <summary>Scrolls the view <paramref name="by"/> down the page, up where it is less than nought — and whether it moved.</summary>
    public bool ScrollBy(double by)
    {
        if (_showing is not { } view) return false;

        return ViewAt(view.X, view.Y + by, view.Width, view.Height);
    }

    /// <summary>Slides the view <paramref name="by"/> along the page, towards the end of the lines where positive — and whether it moved.</summary>
    public bool SlideBy(double by)
    {
        if (_showing is not { } view || !Slides) return false;

        return ViewAt(view.X + by, view.Y, view.Width, view.Height);
    }

    /// <summary>Whether the view could scroll <paramref name="by"/>: false at the end it would go past — where a turn of the wheel goes on to what holds the content.</summary>
    public bool CanScroll(double by)
    {
        if (!Scrolls || _showing is not { } view || by == 0) return false;

        var (top, bottom) = Reach(view.Height);
        return by < 0 ? view.Y > top : view.Y < bottom;
    }

    /// <summary>Page Up or Page Down, for content that scrolls itself: its view moved a screen up or down. False where it has no view of its own.</summary>
    internal bool Paged(bool up)
    {
        if (!Scrolls || _showing is not { } view) return false;

        ScrollBy((up ? -1 : 1) * view.Height);
        return true;
    }

    /// <summary>
    /// Moves the view no further than it must for <paramref name="place"/> to stand in it — what a caret moving keeps to, so the page moves a
    /// line at a time as it goes, and not at all while it stays on screen.
    /// </summary>
    internal void KeepInView(LayoutRect place)
    {
        if (_showing is not { } view || place.IsEmpty) return;

        var y = place.Y < view.Y || place.Height > view.Height ? place.Y
              : place.Bottom > view.Bottom ? place.Bottom - view.Height
              : view.Y;
        var x = !Slides ? view.X
              : place.X < view.X ? place.X
              : place.Right > view.Right ? place.Right - view.Width
              : view.X;

        ViewAt(x, y, view.Width, view.Height);
    }

    /// <summary>
    /// Brings <paramref name="place"/> onto the view as a place gone to is brought: left where it stands where it is on the screen already, and
    /// otherwise stood half way down it, so what comes before and after it is there to read it by — or, taller than the screen, its top at
    /// the top.
    /// </summary>
    internal void BringToView(LayoutRect place)
    {
        if (_showing is not { } view || place.IsEmpty) return;

        if (view.Contains(place) || (place.Height > view.Height && view.Y <= place.Y && place.Y < view.Bottom)) return;

        var y = place.Height < view.Height ? place.Y + (place.Height / 2) - (view.Height / 2) : place.Y;
        var x = !Slides || (place.X >= view.X && place.Right <= view.Right) ? view.X : place.X - (view.Width / 4);

        ViewAt(x, y, view.Width, view.Height);
    }

    /// <summary>How far up and down the view's top can stand, for a view <paramref name="height"/> tall.</summary>
    private (double Top, double Bottom) Reach(double height) =>
        (-_inset.Top, Math.Max(-_inset.Top, Page.Size.Height + _inset.Bottom - height));

    /// <summary>
    /// Stands the view at <paramref name="x"/>, <paramref name="y"/>, <paramref name="width"/> by <paramref name="height"/>, kept inside the
    /// content — and returns whether that moved or sized it. Says so where it did, and where the page under it has come to another length or
    /// width since last said, which a scrollbar stands for as much as for where the view is.
    /// </summary>
    private bool ViewAt(double x, double y, double width, double height)
    {
        var (top, bottom) = Reach(height);
        var across = Page.Size.Width + _inset.Right - width;

        var next = new LayoutRect(
            Slides ? Math.Clamp(x, -_inset.Left, Math.Max(-_inset.Left, across)) : -_inset.Left,
            Math.Clamp(y, top, bottom),
            Math.Max(0, width),
            Math.Max(0, height));

        var (moved, extent) = (_showing != next, Extent);
        if (!moved && extent == _extentTold) return false;

        if (moved) OnScreen = next;
        _extentTold = extent;
        _engine.ViewMoved();

        return moved;
    }

    /// <summary>
    /// The width the content is laid in where what holds it gives it as much as it asks for, because it slides sideways — a code page whose
    /// lines are kept whole — or null where it is laid in whatever it is given. Laid in this, it asks for as much as its widest line reaches.
    /// </summary>
    public double? SlidingRoom { get; set; }

    /// <summary>
    /// The width the content is laid in when <paramref name="offered"/> is what it is given: the room it slides in, where it slides and is given
    /// as much as it asks for; what it is given, where that is a width; none to keep to, where it is given none and may be as wide as it comes
    /// to (<paramref name="unlimited"/>); and otherwise a page of reading.
    /// </summary>
    public double RoomOffered(double offered, bool unlimited) =>
        SlidingRoom is { } sliding && double.IsPositiveInfinity(offered) ? sliding
        : offered is > 0 and < double.PositiveInfinity ? offered
        : unlimited && double.IsPositiveInfinity(offered) ? double.PositiveInfinity
        : PageRoom;

    /// <summary>Lays the content in <paramref name="room"/>, where it is not laid in it already.</summary>
    public void Fit(double room) => _engine.Fit(room);

    /// <summary>
    /// Moves the view so line <paramref name="line"/>, counting from nought, stands where <paramref name="place"/> says on a page
    /// <paramref name="pageHeight"/> tall — or, for content shown whole, the stretch whatever holds it is to bring onto its screen.
    /// </summary>
    public LayoutRect? ScrollToLine(int line, ShownPlace place, double pageHeight) => _engine.ScrollToLine(line, place, pageHeight);

    /// <summary>The first place in the source with somewhere to stand at or below the view's top.</summary>
    public int ShownFrom => _engine.ShownFrom;

    /// <summary>Where what the page shows ends, <paramref name="height"/> tall (<see cref="ContentEngine.ShownUntil"/>).</summary>
    public int ShownUntil(double height) => _engine.ShownUntil(height);

    /// <summary>Moves the view so <paramref name="offset"/> stands at its top — or the stretch to bring onto the screen of whatever holds content shown whole.</summary>
    public LayoutRect? StandFrom(int offset) => _engine.StandFrom(offset);

    /// <summary>
    /// Stands the view's top <paramref name="below"/>, in the content's own units, below the top of what was laid for the part of the source
    /// starting at <paramref name="start"/> — a PDF's page, and a height on it — and gives where that was laid; null where nothing laid starts there.
    /// </summary>
    public LayoutRect? StandOn(int start, double below = 0) => _engine.StandOn(start, below);

    /// <summary>Whether <paramref name="block"/> is on a page <paramref name="pageHeight"/> tall, all of it.</summary>
    public bool ShowsWhole((int Start, int Length) block, double pageHeight) => _engine.ShowsWhole(block, pageHeight);

    /// <summary>Whether <paramref name="stretch"/> fits on a page <paramref name="pageHeight"/> tall, all at once.</summary>
    public bool ShowsAtOnce((int Start, int Length) stretch, double pageHeight) => _engine.ShowsAtOnce(stretch, pageHeight);

    /// <summary>The lines standing between <paramref name="top"/> and <paramref name="bottom"/> on the page: each one's number, and where its rows stand.</summary>
    public IReadOnlyList<ShownLine> LinesBetween(double top, double bottom) => _engine.LinesBetween(top, bottom);

    /// <summary>
    /// Brings the caret into the view — scrolling it, for content that scrolls itself — and says where it stands for whatever holds content
    /// shown whole to bring onto its screen; null where there is nothing to bring.
    /// </summary>
    public LayoutRect? RevealCaret() => _engine.RevealCaret();
}
