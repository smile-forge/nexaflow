using Nexaflow.Markdown.Prose;

namespace Nexaflow.Markdown.Layout;

/// <summary>
/// What content is laid out <em>for</em>: the thing that shapes its words, makes its outlines and holds its colours.
///
/// <para>
/// <strong>A layout is made in a medium, not translated into one.</strong> A builder asks the medium for every resource it
/// draws with — a face, an ink, a run of words set, an outline, a pen — and holds what comes back as an opaque handle. The
/// handle is the medium's own object (a WPF medium's run of words <em>is</em> its formatted text), so measuring a word and
/// drawing it are one shaping, and painting hands the handle straight back to the medium that made it with nothing converted.
/// That is what keeps a layout tree free of any one renderer without making it a second copy of the drawing.
/// </para>
/// <para>
/// What a builder reads back — how wide words came out, where a letter landed, how far an outline reaches, whether a point is
/// inside it — is asked of the handle in the layout's own units, so a builder never names a renderer.
/// </para>
/// </summary>
public interface ILayoutMedium
{
    /// <summary>A colour to draw in.</summary>
    LayoutInk Ink(LayoutColor color);

    /// <summary>A face words are set in, found once and kept by whatever sets words in it.</summary>
    LayoutFace Face(string family, int weight = 400, bool italic = false);

    /// <summary>
    /// Whether a face this medium draws from answers to <paramref name="family"/>, so that a layout can stand in for a family that is
    /// not there as the program it reproduces would — <see cref="Face"/> draws a missing family in the medium's own default.
    /// </summary>
    bool Holds(string family);

    /// <summary>
    /// <paramref name="text"/> set as one run in <paramref name="face"/> at <paramref name="size"/>, measured at the layout's
    /// density — unbroken until it is given room.
    /// </summary>
    /// <param name="dots">The ink a <see cref="TextLines.Dotted"/> rule is drawn in, where it has one of its own.</param>
    /// <param name="faces">
    /// Stretches set in a face of their own, from where each starts and for how many characters — a chord's flat at a lighter
    /// weight than its letter — so the run is still one run, shaped and kerned as a whole.
    /// </param>
    /// <param name="letterSpacing">
    /// Room added after each letter, at the layout's density — a run spaced out, or drawn closer where it is less than nought — still shaped
    /// and kerned as a whole, every letter's box and the run's width taking it in.
    /// </param>
    /// <param name="features">Which of the font's own features its letters are shaped with.</param>
    IShapedText Shape(string text, LayoutFace face, double size, LayoutInk ink, TextLines lines = TextLines.None, LayoutInk? dots = null,
                      IReadOnlyList<(int Start, int Length, LayoutFace Face)>? faces = null, double letterSpacing = 0,
                      LayoutFontFeatures features = LayoutFontFeatures.FontsOwn);

    /// <summary>
    /// What measures words set in <paramref name="face"/> at <paramref name="size"/> without setting a run of them — found once
    /// for a paragraph, not once a word, and remembering what it measured — shaped with <paramref name="features"/> of the font's own.
    /// </summary>
    TextMeasure Measuring(LayoutFace face, double size, LayoutFontFeatures features = LayoutFontFeatures.FontsOwn);

    /// <summary>
    /// One line of characters set unbroken, to read where each of its letters stands — set once, every letter read off it,
    /// rather than the line set again for every letter.
    /// </summary>
    ShapedLine Line(string line, LayoutFace face, double size);

    /// <summary>
    /// Glyphs a typesetter has already chosen and placed, in <paramref name="face"/>'s font. The arrays are handed over, not
    /// lent: the medium keeps them as they are, so a formula's thousands of glyph runs are never copied on the way in.
    /// </summary>
    IShapedGlyphs Glyphs(LayoutFace face, double size, LayoutPoint origin, ushort[] indices, double[] advances,
                         LayoutVector[]? offsets = null);

    /// <summary>
    /// A face from a font file that content's own data names — the maths faces a typesetter's tables describe — opened from
    /// wherever this medium keeps such files.
    /// </summary>
    LayoutFace Font(string file);

    /// <summary>
    /// A picture written into the source as its own bytes (<see cref="EmbeddedPicture"/>), decoded and drawn at the size its writer asked
    /// for — measured in the size ordinary text is drawn at, <paramref name="textSize"/> — or at its own size where they said none; null where
    /// its bytes are no picture this medium reads. The same picture at the same size is the same handle, however often it is asked for.
    /// </summary>
    LayoutPicture? Decoded(EmbeddedPicture picture, double textSize);

    /// <summary>
    /// What <paramref name="laid"/> paints over <paramref name="area"/>, as a PNG of <paramref name="scale"/> pixels to each of the
    /// layout's — words that carry no ink of their own in <paramref name="text"/> — or null where nothing could be painted. What an
    /// export keeps of a picture another language drew, for a format that cannot draw the language.
    /// </summary>
    byte[]? PaintedPng(LayoutPiece laid, LayoutRect area, double scale, LayoutInk text);

    /// <summary>
    /// The glyph <paramref name="character"/> is drawn with in <paramref name="face"/>, set at <paramref name="size"/> with the left
    /// end of its baseline at <paramref name="origin"/> — or null where the face has no glyph for it.
    /// </summary>
    IShapedGlyphs? Character(LayoutFace face, char character, double size, LayoutPoint origin);

    /// <summary>How far one letter set in <paramref name="face"/> at a size of one reaches: across, above its baseline, and below it.</summary>
    LetterInk Letter(LayoutFace face, char character);

    /// <summary>
    /// The outline of the glyph <paramref name="codepoint"/> names in <paramref name="face"/>, set at <paramref name="size"/> with its
    /// baseline at <paramref name="baseline"/>, to be filled rather than set as text — a music glyph, whose thin strokes a text
    /// renderer's contrast would thicken — or null where the face has none.
    /// </summary>
    LayoutShape? GlyphOutline(LayoutFace face, int codepoint, double size, LayoutPoint baseline);

    /// <summary>How far the glyph <paramref name="codepoint"/> names in <paramref name="face"/>, set at <paramref name="size"/>, moves what follows it.</summary>
    double GlyphAdvance(LayoutFace face, int codepoint, double size);

    /// <summary>An outline made figure by figure — see <see cref="ShapeBuilder"/>.</summary>
    ShapeBuilder Outline(bool evenOdd = true);

    LayoutShape Rectangle(LayoutRect box, double radiusX = 0, double radiusY = 0);

    LayoutShape Ellipse(LayoutPoint centre, double radiusX, double radiusY);

    /// <summary>The ellipse filling <paramref name="box"/>.</summary>
    LayoutShape Ellipse(LayoutRect box);

    /// <summary>The straight line from <paramref name="from"/> to <paramref name="to"/>, as an outline of its own.</summary>
    LayoutShape Line(LayoutPoint from, LayoutPoint to);

    /// <summary>
    /// Several outlines held as one, each kept as it is — filled by <paramref name="evenOdd"/>'s rule where they overlap, rather than
    /// made one by a boolean, so a set of lines strokes as a set of lines.
    /// </summary>
    LayoutShape Group(IReadOnlyList<LayoutShape> shapes, bool evenOdd = true);

    /// <summary><paramref name="shape"/> carried by <paramref name="matrix"/> — moved, turned or scaled as a whole.</summary>
    LayoutShape Transformed(LayoutShape shape, LayoutMatrix matrix);

    /// <summary>
    /// An ink running through <paramref name="stops"/> along the line from <paramref name="from"/> to <paramref name="to"/>, both measured
    /// in the box of whatever it fills — nought to one across and down it.
    /// </summary>
    LayoutInk Gradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint from, LayoutPoint to);

    /// <summary>
    /// An ink running through <paramref name="stops"/> from <paramref name="from"/> to <paramref name="to"/>, measured where what it
    /// fills is drawn — in the outline's own coordinates, not its box — once <paramref name="transform"/> has carried them there.
    /// </summary>
    LayoutInk LinearGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint from, LayoutPoint to, LayoutMatrix transform);

    /// <summary>
    /// An ink running through <paramref name="stops"/> out from <paramref name="focus"/> to the ellipse of <paramref name="radiusX"/> by
    /// <paramref name="radiusY"/> about <paramref name="centre"/>, measured where what it fills is drawn, as <see cref="LinearGradient"/> is.
    /// </summary>
    LayoutInk RadialGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint centre, double radiusX, double radiusY, LayoutPoint focus,
                             LayoutMatrix transform);

    /// <summary>Two outlines made one by <paramref name="combine"/>.</summary>
    LayoutShape Combine(LayoutShape a, LayoutShape b, ShapeCombine combine);

    /// <summary>The outline a pen of <paramref name="thickness"/> would ink tracing <paramref name="shape"/>.</summary>
    LayoutShape Widen(LayoutShape shape, double thickness);

    /// <summary>
    /// <paramref name="shape"/> made cheap to ask about: a combination worked out once, so a press asking whether it is inside
    /// does not do the boolean again.
    /// </summary>
    LayoutShape Resolved(LayoutShape shape);

    /// <summary>
    /// What an outline is stroked with. Without an ink, it strokes in whatever the content did not ask for — the theme's,
    /// handed over when it is painted.
    /// </summary>
    LayoutStroke Stroke(LayoutInk? ink, double thickness, ReadOnlySpan<double> dashes = default, StrokeEnds? ends = null);

    /// <summary>A turn a piece is drawn in, about its own anchor.</summary>
    LayoutTurn Turn(LayoutMatrix matrix);

    /// <summary>
    /// A turn of <paramref name="degrees"/> clockwise about <paramref name="about"/> — what nearly every turn is, said as itself so a
    /// medium can make the rotation it has rather than one worked out from a matrix.
    /// </summary>
    LayoutTurn Rotation(double degrees, LayoutPoint about);

    /// <summary>The pixel grid a piece's edges land on, across and down, in its own frame. The arrays are handed over.</summary>
    LayoutGuides Guides(double[] across, double[] down);

    /// <summary><paramref name="ink"/> at <paramref name="opacity"/> — itself, where that is whole.</summary>
    LayoutInk Faded(LayoutInk ink, double opacity);

    /// <summary>
    /// The outline of the letters <paramref name="text"/> was set in, with its top left at <paramref name="origin"/> — for content that
    /// packs or clips by the shape of its words rather than by their box — or null where it has none.
    /// </summary>
    LayoutShape? TextOutline(IShapedText text, LayoutPoint origin);

    /// <summary>
    /// What a stretch of <paramref name="text"/> covers, measured from <paramref name="at"/> — a box for each line it runs over, not one
    /// round all of them, so a press between its lines is not a press on it — or null where it covers nothing.
    /// </summary>
    LayoutShape? Covering(IShapedText text, LayoutPoint at, int from, int count);

    /// <summary>
    /// <paramref name="shape"/> as straight lines, its curves broken no further than <paramref name="tolerance"/> from where they run —
    /// each figure the points it passes through, from where it starts.
    /// </summary>
    IReadOnlyList<LayoutFigure> Flattened(LayoutShape shape, double tolerance);

    /// <summary><paramref name="pixels"/> as a picture this medium draws, a pixel of it to a device-independent pixel where nothing sizes it.</summary>
    LayoutPicture Picture(LayoutPixels pixels);

    /// <summary>
    /// An ink that paints <paramref name="picture"/> stretched over <paramref name="box"/>, the whole carried by
    /// <paramref name="placement"/> — a picture filling an outline it is turned, skewed or mirrored into, or the stencil a picture
    /// makes where it masks what is drawn through it.
    /// </summary>
    LayoutInk PictureInk(LayoutPicture picture, LayoutRect box, LayoutMatrix placement);

    /// <summary>
    /// An ink that paints <paramref name="cell"/> over and over: what it draws inside <paramref name="cellBox"/>, repeated every
    /// <paramref name="step"/> across and down, the whole carried by <paramref name="placement"/>. Where <paramref name="tint"/> is
    /// said, the cell paints in it wherever it paints at all, whatever it was laid in — a pattern that brings only its shapes.
    /// <paramref name="reach"/> is as far as anything filled with it can be drawn, so a cell repeated only once there is drawn as itself.
    /// </summary>
    LayoutInk TileInk(LayoutPiece cell, LayoutRect cellBox, LayoutVector step, LayoutMatrix placement, LayoutRect reach, LayoutInk? tint = null);

    /// <summary>
    /// An ink to mask with (<see cref="LayoutPaint.Mask"/>) whose alpha is what <paramref name="drawn"/> paints, read as
    /// <paramref name="reads"/> says: its own alpha, or its brightness where it is drawn over <paramref name="backdrop"/>. Each level
    /// goes through <paramref name="transfer"/> where one is said, 256 levels to 256. Over the rest of <paramref name="reach"/>, where
    /// nothing is drawn, the level is the backdrop's — none read as alpha, its brightness read as luminosity — through the transfer too.
    /// </summary>
    LayoutInk MaskInk(LayoutPiece drawn, LayoutMaskReads reads, LayoutColor backdrop, byte[]? transfer, LayoutRect reach);

    /// <summary>
    /// An ink running through <paramref name="stops"/> between two circles: from the one of <paramref name="fromRadius"/> about
    /// <paramref name="fromCentre"/> to the one of <paramref name="toRadius"/> about <paramref name="toCentre"/>, each stop on the circle
    /// as far between them, and padded with its end colours past them — measured where what it fills is drawn, as
    /// <see cref="LinearGradient"/> is. Where neither circle has room it paints nothing.
    /// </summary>
    LayoutInk RadialGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint fromCentre, double fromRadius, LayoutPoint toCentre,
                             double toRadius, LayoutMatrix transform);

    /// <summary>The outline <paramref name="stroke"/> would ink tracing <paramref name="shape"/>: its thickness, its ends, its corners and its dashes.</summary>
    LayoutShape Widen(LayoutShape shape, LayoutStroke stroke);
}

/// <summary>
/// A turn a piece is drawn in, as a medium holds it — made once with the piece, so painting it again hands the medium what it
/// made rather than making it again. What a press and a caret are carried through is <see cref="Matrix"/>.
/// </summary>
public abstract class LayoutTurn
{
    public abstract LayoutMatrix Matrix { get; }
}

/// <summary>The pixel grid a piece's edges land on, as a medium holds it.</summary>
public abstract class LayoutGuides
{
}

/// <summary>How far one letter's ink reaches, set at a size of one: across, above its baseline, and below it.</summary>
public readonly record struct LetterInk(double Width, double Height, double Depth);

/// <summary>One figure of an outline, flattened into straight lines: the corners it runs through, and whether it closes back on itself.</summary>
public readonly record struct LayoutFigure(LayoutPoint[] Points, bool Closed);

/// <summary>A colour, straight alpha.</summary>
public readonly record struct LayoutColor(byte A, byte R, byte G, byte B)
{
    public static LayoutColor Of(byte r, byte g, byte b) => new(255, r, g, b);
}

/// <summary>A colour as a medium draws it.</summary>
public abstract class LayoutInk
{
    public abstract LayoutColor Color { get; }

    /// <summary>Whether it is one colour all over — false for one running through several, whose <see cref="Color"/> says nothing.</summary>
    public virtual bool Solid => true;
}

/// <summary>A face words are set in, as a medium found it.</summary>
public abstract class LayoutFace
{
    public abstract string Family { get; }

    public abstract int Weight { get; }

    public abstract bool Italic { get; }
}

/// <summary>Rules a run of words is drawn with.</summary>
[Flags]
public enum TextLines
{
    None = 0,
    Under = 1,
    Through = 2,

    /// <summary>A rule of dots under the words: what says a word stands for more than itself.</summary>
    Dotted = 4,
}

/// <summary>
/// Which of a font's own features a run's letters are shaped with. <see cref="FontsOwn"/> is what a font turns on of itself; a writer that
/// shapes otherwise — Word, which kerns and joins letters only where a run says to — names just the ones it wants.
/// </summary>
[Flags]
public enum LayoutFontFeatures
{
    None = 0,

    /// <summary>Pairs of letters set closer or further apart, as the font's kerning says (<c>kern</c>).</summary>
    Kerning = 1,

    /// <summary>Letters joined into one wherever the font joins them (<c>liga</c>).</summary>
    StandardLigatures = 2,

    /// <summary>Letters joined where those around them say (<c>clig</c>).</summary>
    ContextualLigatures = 4,

    /// <summary>Joins a font keeps for display, drawn only when asked for (<c>dlig</c>).</summary>
    DiscretionalLigatures = 8,

    /// <summary>Joins of an older hand (<c>hlig</c>).</summary>
    HistoricalLigatures = 16,

    /// <summary>A letter's form chosen by the letters beside it (<c>calt</c>).</summary>
    ContextualAlternates = 32,

    /// <summary>What a font shapes with unless told otherwise.</summary>
    FontsOwn = Kerning | StandardLigatures | ContextualLigatures | ContextualAlternates,
}

/// <summary>How wide words come out in one face at one size — measured, not set.</summary>
public abstract class TextMeasure
{
    /// <summary>How wide <paramref name="text"/> is set, trailing space left off, and how far along it moves what follows.</summary>
    public abstract (double Width, double Advance) Of(ReadOnlySpan<char> text);
}

/// <summary>One line of characters as a medium set it, asked where its letters stand.</summary>
public abstract class ShapedLine : IDisposable
{
    public abstract double Height { get; }

    /// <summary>
    /// Where each letter of the line stands, in order — all of its pieces where it was set in several, empty where it draws nothing — worked out in
    /// one pass over the line, so a line however long costs its length to ask.
    /// </summary>
    public abstract IReadOnlyList<LayoutRect> Letters();

    public abstract void Dispose();
}

/// <summary>Where a run of words stands in the room it was given.</summary>
public enum LayoutAlign
{
    Left,
    Right,
    Centre,
    Justify,
}

/// <summary>
/// A run of words as a medium set it — what is drawn, and what is measured, at once.
///
/// <para>
/// An interface rather than a base class so a medium can make its own text type <em>be</em> one: a run of words is the most
/// numerous thing a document makes, and a wrapper round each is an object for every one of them.
/// </para>
/// </summary>
public interface IShapedText
{
    string Text { get; }

    /// <summary>How wide it is set, trailing space left off.</summary>
    double Width { get; }

    /// <summary>How wide it is set, trailing space and all.</summary>
    double WidthWithSpace { get; }

    double Height { get; }

    /// <summary>How far below its top its first line's baseline is.</summary>
    double Baseline { get; }

    /// <summary>How far its ink reaches, top to bottom.</summary>
    double Extent { get; }

    /// <summary>How far its ink reaches past the bottom of its box — less than nothing where it stops short of it.</summary>
    double Overhang { get; }

    /// <summary>The room it is broken into lines to fit, or infinity where it is not broken.</summary>
    double Room { get; }

    LayoutAlign Align { get; }

    /// <summary>
    /// Whether a word in it is wider than the room it is broken into lines to fit (<see cref="Bound"/>), so that it is set cut
    /// short — what a reader cannot read whole where it is drawn, and so has to be told some other way.
    /// </summary>
    bool CutShort { get; }

    /// <summary>
    /// Gives it room and an alignment — only where they differ from what it has, since either set throws away everything the
    /// medium worked out about it.
    /// </summary>
    void Bound(double room, LayoutAlign align);

    /// <summary>
    /// What a stretch of it covers, measured from <paramref name="at"/> — one rectangle round every line it runs over; empty where
    /// it covers nothing.
    /// </summary>
    LayoutRect Covers(LayoutPoint at, int from, int count);

    /// <summary>
    /// Where letter <paramref name="index"/> is set, measured from where the text is drawn; empty where it covers nothing. A press is
    /// weighed against every letter of the run it lands in, each time it lands, so a medium whose covering costs anything works each
    /// letter out once and keeps it.
    /// </summary>
    LayoutRect LetterAt(int index) => Covers(default, index, 1);
}

/// <summary>Glyphs placed by a typesetter, as a medium holds them.</summary>
public interface IShapedGlyphs
{
    /// <summary>How far their ink reaches, where they were placed.</summary>
    LayoutRect Covers { get; }
}

/// <summary>An outline, as a medium holds it: frozen once made.</summary>
public abstract class LayoutShape
{
    /// <summary>How far it reaches.</summary>
    public abstract LayoutRect Bounds { get; }

    /// <summary>Whether <paramref name="point"/> is inside it.</summary>
    public abstract bool Contains(LayoutPoint point);

    /// <summary>Whether any of it is inside <paramref name="area"/>.</summary>
    public abstract bool Touches(LayoutRect area);
}

/// <summary>How two outlines are made one.</summary>
public enum ShapeCombine
{
    Union,
    Intersect,
    Exclude,
    Xor,
}

/// <summary>
/// An outline made figure by figure, then frozen into a <see cref="LayoutShape"/>. A medium's own builder writes each
/// segment straight into its own geometry, so nothing is recorded to be read again.
/// </summary>
public abstract class ShapeBuilder
{
    /// <param name="stroked">
    /// Whether a pen tracing the outline draws this figure's edges — false for one that is only ever filled, so a renderer need not
    /// keep its edges for a pen.
    /// </param>
    public abstract void Begin(LayoutPoint at, bool filled = true, bool closed = true, bool stroked = true);

    /// <param name="stroked">Whether a pen tracing the outline draws this segment — null for whatever its figure says.</param>
    /// <param name="smooth">Whether the corner the segment starts at is drawn as a curve rather than as a corner a pen turns.</param>
    public abstract void LineTo(LayoutPoint to, bool? stroked = null, bool smooth = false);

    /// <summary>Straight lines through each of <paramref name="points"/> in turn, as one segment.</summary>
    /// <inheritdoc cref="LineTo"/>
    public abstract void PolyLineTo(IReadOnlyList<LayoutPoint> points, bool? stroked = null, bool smooth = false);

    /// <inheritdoc cref="LineTo"/>
    public abstract void BezierTo(LayoutPoint first, LayoutPoint second, LayoutPoint to, bool? stroked = null, bool smooth = false);

    /// <inheritdoc cref="LineTo"/>
    public abstract void QuadraticTo(LayoutPoint control, LayoutPoint to, bool? stroked = null, bool smooth = false);

    /// <inheritdoc cref="LineTo"/>
    public abstract void ArcTo(LayoutPoint to, double radiusX, double radiusY, double rotation, bool large, bool clockwise,
                               bool? stroked = null, bool smooth = false);

    /// <summary>The outline, finished. Nothing may be added afterwards.</summary>
    public abstract LayoutShape Close();
}

/// <summary>A picture a host handed over, as a medium draws it.</summary>
public abstract class LayoutPicture
{
    public abstract double Width { get; }

    public abstract double Height { get; }

    /// <summary>
    /// What it is drawn as, a pixel at a time and no wider than <paramref name="widest"/> pixels — scaled down to that where it is wider —
    /// or null where it is no picture made of pixels.
    /// </summary>
    public abstract LayoutPixels? Pixels(double widest);
}

/// <summary>
/// A picture read as pixels, a row at a time from the top, each row starting on a whole byte: four bytes to each — blue, green,
/// red, alpha — unless <paramref name="Format"/> says otherwise. A picture drawn in two colours keeps a bit to a pixel, and one
/// drawn in greys a byte, so a page scanned at a printer's resolution is not held four times over.
/// </summary>
/// <param name="Palette">The colours an <see cref="LayoutPixelFormat.Indexed1"/> picture's bits stand for: nought, then one.</param>
public sealed record LayoutPixels(byte[] Bytes, int Across, int Down, LayoutPixelFormat Format = LayoutPixelFormat.Bgra32,
                                  IReadOnlyList<LayoutColor>? Palette = null)
{
    /// <summary>How many bytes one row takes.</summary>
    public int Stride => Format switch
    {
        LayoutPixelFormat.Rgb24 => Across * 3,
        LayoutPixelFormat.Gray8 => Across,
        LayoutPixelFormat.Indexed1 => (Across + 7) / 8,
        _ => Across * 4,
    };
}

/// <summary>How a picture's pixels are held (<see cref="LayoutPixels"/>).</summary>
public enum LayoutPixelFormat
{
    /// <summary>Blue, green, red, alpha, the colour as it is however much of it shows.</summary>
    Bgra32,

    /// <summary>Blue, green, red, alpha, the colour already multiplied by how much of it shows.</summary>
    Pbgra32,

    /// <summary>Red, green, blue, nothing see-through.</summary>
    Rgb24,

    /// <summary>A grey, nought black to 255 white.</summary>
    Gray8,

    /// <summary>A bit to a pixel, the first leftmost in its byte, standing for one of the two colours of its palette.</summary>
    Indexed1,
}

/// <summary>What an ink made to mask with reads of what it was drawn from (<see cref="ILayoutMedium.MaskInk"/>).</summary>
public enum LayoutMaskReads
{
    /// <summary>How much of each part is drawn on.</summary>
    Alpha,

    /// <summary>How bright each part comes out, drawn over its backdrop.</summary>
    Luminosity,
}

/// <summary>What an outline is stroked with, as a medium holds it.</summary>
public abstract class LayoutStroke
{
    /// <summary>Its own ink, or null where it strokes in whatever it is handed.</summary>
    public abstract LayoutInk? Ink { get; }

    public abstract double Thickness { get; }
}

/// <summary>How a stroke's ends and corners are drawn.</summary>
public enum StrokeCap
{
    Flat,
    Square,
    Round,
    Triangle,
}

/// <summary>How a stroke turns a corner.</summary>
public enum StrokeJoin
{
    Miter,
    Bevel,
    Round,
}

/// <summary>
/// How a stroked outline is drawn beyond its ink, thickness and dashes: its ends, its corners, and where along its dashes it
/// starts. The defaults are a pen's own.
/// </summary>
public sealed record StrokeEnds(StrokeCap StartCap = StrokeCap.Flat, StrokeCap EndCap = StrokeCap.Flat,
                                StrokeCap DashCap = StrokeCap.Square, StrokeJoin Join = StrokeJoin.Miter,
                                double MiterLimit = 10, double DashOffset = 0);