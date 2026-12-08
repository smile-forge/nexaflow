namespace Nexaflow.Features.Images.Model;

/// <summary>A part of a picture framed: its left, top, width and height, each a fraction of the picture's own.</summary>
public readonly record struct FramedPart(double X, double Y, double Width, double Height)
{
    public double CentreX => X + Width / 2;
    public double CentreY => Y + Height / 2;
}

/// <summary>
/// A picture's slow move across a frame: the part framed as it comes on and the part framed as it goes, both at the frame's shape,
/// and the way between them — the size changing at an even rate, as a camera moving in, the middle drifting with it.
/// </summary>
public sealed record KenBurnsMove(FramedPart From, FramedPart To)
{
    /// <summary>The part framed <paramref name="progress"/> of the way through, eased in and out so the move starts and ends at rest.</summary>
    public FramedPart At(double progress)
    {
        if (progress <= 0) return From;
        if (progress >= 1) return To;
        double t = progress;
        double s = t * t * (3 - 2 * t);
        double grown = Math.Pow(To.Width / From.Width, s);
        double width = From.Width * grown, height = From.Height * grown;
        double cx = From.CentreX + (To.CentreX - From.CentreX) * s, cy = From.CentreY + (To.CentreY - From.CentreY) * s;
        return new FramedPart(cx - width / 2, cy - height / 2, width, height);
    }
}

/// <summary>
/// The Ken Burns moves a slideshow gives its pictures: each between the whole of the picture the frame's shape can hold and a part
/// of it <see cref="Closer"/> times closer, on one of its thirds — where a photographer puts what matters — alternately moving in
/// and drawing back, so one picture after another is never the same move twice running.
/// </summary>
public static class KenBurns
{
    /// <summary>How much closer the near framing is than the wide one.</summary>
    public const double Closer = 1.3;

    /// <summary>Where the near framing is centred, a fraction of the way across and down: the thirds, then the middle.</summary>
    private static readonly (double X, double Y)[] Thirds = [(1 / 3.0, 1 / 3.0), (2 / 3.0, 2 / 3.0), (2 / 3.0, 1 / 3.0), (1 / 3.0, 2 / 3.0), (0.5, 0.5)];

    /// <summary>The move for a picture <paramref name="width"/> × <paramref name="height"/> in a frame <paramref name="frameAspect"/>
    /// wide to its height; the <paramref name="seed"/> — its place in the slideshow — chooses which.</summary>
    public static KenBurnsMove For(double width, double height, double frameAspect, int seed)
    {
        if (width <= 0 || height <= 0 || frameAspect <= 0) return new KenBurnsMove(new FramedPart(0, 0, 1, 1), new FramedPart(0, 0, 1, 1));

        // The widest part at the frame's shape: the whole height of a picture wider than the frame, the whole width of a taller one.
        double pictureAspect = width / height;
        double wideWidth = pictureAspect > frameAspect ? frameAspect / pictureAspect : 1;
        double wideHeight = pictureAspect > frameAspect ? 1 : pictureAspect / frameAspect;
        var wide = new FramedPart((1 - wideWidth) / 2, (1 - wideHeight) / 2, wideWidth, wideHeight);

        double nearWidth = wideWidth / Closer, nearHeight = wideHeight / Closer;
        var (tx, ty) = Thirds[Math.Abs(seed) % Thirds.Length];
        double nx = Math.Clamp(tx - nearWidth / 2, 0, 1 - nearWidth), ny = Math.Clamp(ty - nearHeight / 2, 0, 1 - nearHeight);
        var near = new FramedPart(nx, ny, nearWidth, nearHeight);

        return seed % 2 == 0 ? new KenBurnsMove(wide, near) : new KenBurnsMove(near, wide);
    }
}

/// <summary>
/// The order a slideshow shows a set in: by when each picture was taken — a picture nothing dates keeps its place after those that
/// are dated — with the rejected left out, and of each burst only its sharpest shot, so a run of near-identical frames plays as one.
/// </summary>
public static class SlideshowOrder
{
    /// <summary>The indices of the set's pictures to show, in order.</summary>
    public static IReadOnlyList<int> Of(IReadOnlyList<ShotFacts> facts, IReadOnlyList<PictureRating> ratings, IReadOnlyList<Burst> bursts)
    {
        var repeats = bursts.SelectMany(b => b.Shots.Where(s => s != b.Sharpest)).ToHashSet();
        return [.. Enumerable.Range(0, facts.Count)
                             .Where(i => !ratings[i].IsRejected && !repeats.Contains(i))
                             .OrderBy(i => facts[i].When is null)
                             .ThenBy(i => facts[i].When ?? DateTime.MaxValue)
                             .ThenBy(i => i)];
    }
}
