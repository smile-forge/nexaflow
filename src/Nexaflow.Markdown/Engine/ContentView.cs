using System.Collections.Generic;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// The engine's view of the page it lays, in the content's own units, whatever draws it: how large the page has come to, where on it the
/// view stands, how far it scrolls and slides, and the room the content is laid in. What shows content reads and moves the view here; the
/// engine keeps it, and says when it moved (<see cref="ContentChanged.View"/>).
/// </summary>
public sealed class ContentView
{
    private readonly ContentEngine _engine;

    internal ContentView(ContentEngine engine) => _engine = engine;

    /// <summary>Whether the content scrolls itself — the engine keeping a view of the page — rather than being shown whole inside something that scrolls it.</summary>
    public bool Scrolls
    {
        get => _engine.Scrolls;
        set => _engine.Scrolls = value;
    }

    /// <summary>Whether the view slides sideways along lines kept whole, rather than the lines being laid in its width.</summary>
    public bool Slides
    {
        get => _engine.ViewSlides;
        set => _engine.ViewSlides = value;
    }

    /// <summary>Where the view's top-left stands on the page — nought for content shown whole.</summary>
    public LayoutVector Origin => _engine.ViewOrigin;

    /// <summary>How large the page has come to, room round it and all.</summary>
    public LayoutSize Extent => _engine.Extent;

    /// <summary>
    /// The part of the page on screen, or null where all of it may be looked at: only what is near it is painted, and what is far from it let
    /// go. Content shown whole is told this by whatever holds it.
    /// </summary>
    public LayoutRect? OnScreen
    {
        get => _engine.OnScreen;
        set => _engine.OnScreen = value;
    }

    /// <summary>How far down the page the view's top stands, the room above the content counted.</summary>
    public double ScrolledDown => _engine.ScrolledDown;

    /// <summary>How far along the page the view's left edge stands, the room before the content counted.</summary>
    public double ScrolledAcross => _engine.ScrolledAcross;

    /// <summary>Room kept round the content inside what scrolls — part of the page, so it scrolls away with the first line.</summary>
    public void Inset(double left, double top, double right, double bottom) => _engine.Inset(left, top, right, bottom);

    /// <summary>The view is <paramref name="width"/> by <paramref name="height"/>.</summary>
    public void Sized(double width, double height) => _engine.ViewSized(width, height);

    /// <summary>Scrolls the view so its top stands <paramref name="down"/> down the page.</summary>
    public void ScrollTo(double down) => _engine.ScrollTo(down);

    /// <summary>Scrolls the view <paramref name="by"/> down the page, up where it is less than nought — and whether it moved.</summary>
    public bool ScrollBy(double by) => _engine.ScrollBy(by);

    /// <summary>Whether the view could scroll <paramref name="by"/>: false at the end it would go past.</summary>
    public bool CanScroll(double by) => _engine.CanScroll(by);

    /// <summary>Slides the view so its left edge stands <paramref name="across"/> along the page.</summary>
    public void SlideTo(double across) => _engine.SlideViewTo(across);

    /// <summary>Slides the view <paramref name="by"/> along the page — and whether it moved.</summary>
    public bool SlideBy(double by) => _engine.SlideViewBy(by);

    /// <summary>
    /// Whether what holds content shown whole is moving its screen to a place it was brought to — the view not held to where it was meanwhile.
    /// Set by whatever holds it, and let go once its screen has moved.
    /// </summary>
    public bool Moving
    {
        get => _engine.ScreenMoving;
        set => _engine.ScreenMoving = value;
    }

    /// <summary>The width the content is laid in while what holds it slides sideways, or null where it is laid in the room it is offered.</summary>
    public double? SlidingRoom
    {
        get => _engine.SlidingRoom;
        set => _engine.SlidingRoom = value;
    }

    /// <summary>The room the content is laid in, given <paramref name="offered"/> — with none to keep to where <paramref name="unlimited"/> says so.</summary>
    public double RoomOffered(double offered, bool unlimited) => _engine.RoomOffered(offered, unlimited);

    /// <summary>Lays the content in <paramref name="room"/>, where it is not laid in it already.</summary>
    public void Fit(double room) => _engine.Fit(room);

    /// <summary>
    /// Moves the view so line <paramref name="line"/>, counting from nought, stands where <paramref name="place"/> says on a page
    /// <paramref name="pageHeight"/> tall — or, for content shown whole, the stretch whatever holds it is to bring onto its screen.
    /// </summary>
    public LayoutRect? ScrollToLine(int line, ShownPlace place, double pageHeight) => _engine.ScrollToLine(line, place, pageHeight);

    /// <summary>The first place in the source with somewhere to stand at or below the view's top.</summary>
    public int ShownFrom => _engine.ShownFrom;

    /// <summary>Moves the view so <paramref name="offset"/> stands at its top — or the stretch to bring onto the screen of whatever holds content shown whole.</summary>
    public LayoutRect? StandFrom(int offset) => _engine.StandFrom(offset);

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
