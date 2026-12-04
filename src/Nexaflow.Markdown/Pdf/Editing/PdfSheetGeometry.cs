using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// What lies on a page carried onto another — a part of it made a page, the page placed on a sheet — carried with it: rectangles,
/// points, insets, turns and destinations, through a transform from the one page's user space to the other's that keeps axes as axes:
/// a move, a scale, quarter turns.
/// </summary>
internal static class PdfSheetGeometry
{
    /// <summary>Whether <paramref name="transform"/> turns a quarter turn either way, so what runs across the page runs up the other.</summary>
    public static bool SwapsAxes(LayoutMatrix transform) => Math.Abs(transform.M11) < Math.Abs(transform.M12);

    /// <summary>How far <paramref name="transform"/> turns, anticlockwise in user space, in degrees: 0, 90, 180 or 270.</summary>
    public static int Turn(LayoutMatrix transform)
    {
        var degrees = Math.Atan2(transform.M12, transform.M11) * 180 / Math.PI;
        return (((int)Math.Round(degrees / 90) * 90 % 360) + 360) % 360;
    }

    /// <summary>The turn alone, about the origin: what something drawn upright is turned by to lie as its page now does.</summary>
    public static LayoutMatrix Turning(LayoutMatrix transform) => Turn(transform) switch
    {
        90 => new LayoutMatrix(0, 1, -1, 0, 0, 0),
        180 => new LayoutMatrix(-1, 0, 0, -1, 0, 0),
        270 => new LayoutMatrix(0, -1, 1, 0, 0, 0),
        _ => LayoutMatrix.Identity,
    };

    /// <summary>How much <paramref name="transform"/> scales a length: the mean of its two scales.</summary>
    public static double Scale(LayoutMatrix transform) => Math.Sqrt(Math.Abs(transform.Determinant));

    /// <summary>The numbers <paramref name="value"/> holds, where it is an array of numbers; null otherwise.</summary>
    public static List<double>? Numbers(ContentNode? value, PdfLookup lookup)
    {
        if (lookup.Resolved(value) is not { Kind: PdfKinds.Array } array) return null;

        var numbers = new List<double>();
        foreach (var item in PdfValues.Items(array))
        {
            if (PdfValues.Number(lookup.Resolved(item)) is not { } number) return null;
            numbers.Add(number);
        }

        return numbers;
    }

    /// <summary>A rectangle as PDF writes one, any two opposite corners, as a box in user space; null where it is written otherwise.</summary>
    public static LayoutRect? Rectangle(ContentNode? value, PdfLookup lookup) =>
        Numbers(value, lookup) is { Count: 4 } n ? new LayoutRect(new LayoutPoint(n[0], n[1]), new LayoutPoint(n[2], n[3])) : null;

    /// <summary><paramref name="numbers"/> read as pairs of coordinates, each pair carried by <paramref name="transform"/> — null where they are not pairs.</summary>
    public static string? Points(IReadOnlyList<double>? numbers, LayoutMatrix transform)
    {
        if (numbers is null || numbers.Count % 2 != 0) return null;

        var moved = new List<string>(numbers.Count);
        for (var at = 0; at < numbers.Count; at += 2)
        {
            var point = transform.Transform(new LayoutPoint(numbers[at], numbers[at + 1]));
            moved.Add(PdfWritten.Number(point.X));
            moved.Add(PdfWritten.Number(point.Y));
        }

        return PdfWritten.Array(moved);
    }

    /// <summary>
    /// The insets <paramref name="insets"/> — left, top, right, bottom, as an annotation's <c>/RD</c> holds them — of a rectangle
    /// <paramref name="outer"/>, once it is carried: the inner rectangle carried within the outer, so a quarter turn passes each inset to
    /// the side it now lies on and a scale scales it; null where they are not four numbers.
    /// </summary>
    public static string? Insets(IReadOnlyList<double>? insets, LayoutRect outer, LayoutMatrix transform)
    {
        if (insets is not { Count: 4 } d) return null;

        var inner = new LayoutRect(new LayoutPoint(Left(outer) + d[0], Low(outer) + d[3]), new LayoutPoint(Right(outer) - d[2], High(outer) - d[1]));
        var movedOuter = LayoutRect.Transform(outer, transform);
        var movedInner = LayoutRect.Transform(inner, transform);
        return PdfWritten.Array(new[]
        {
            Left(movedInner) - Left(movedOuter), High(movedOuter) - High(movedInner), Right(movedOuter) - Right(movedInner), Low(movedInner) - Low(movedOuter),
        }.Select(PdfWritten.Number));
    }

    /// <summary>
    /// The point of its page an explicit destination brings into view, in its page's user space — its corner, its line's start, its
    /// rectangle's centre, or the top left of what the page shows, <paramref name="shown"/>, for one that fits the page.
    /// </summary>
    public static LayoutPoint Point(ContentNode destination, LayoutRect shown, PdfLookup lookup)
    {
        var (kind, at) = Read(destination, lookup);
        return kind switch
        {
            "XYZ" => new LayoutPoint(at(2) ?? Left(shown), at(3) ?? High(shown)),
            "FitH" or "FitBH" => new LayoutPoint(Left(shown), at(2) ?? High(shown)),
            "FitV" or "FitBV" => new LayoutPoint(at(2) ?? Left(shown), High(shown)),
            "FitR" => new LayoutPoint(((at(2) ?? Left(shown)) + (at(4) ?? Right(shown))) / 2, ((at(3) ?? Low(shown)) + (at(5) ?? High(shown))) / 2),
            _ => new LayoutPoint(Left(shown), High(shown)),
        };
    }

    /// <summary>
    /// The explicit destination <paramref name="destination"/> into a page whose content is carried by <paramref name="transform"/> onto
    /// page object <paramref name="page"/>, carried with it. A destination is the part of its page it brings into view — from its point,
    /// or its line, to the far corner of what the page shows, <paramref name="shown"/> — so that part is carried, and the destination made
    /// the one that brings the part carried into view: across a quarter turn a line along the page becomes one up the other, and one
    /// that fits the page fits the rectangle the page now covers.
    /// </summary>
    public static string Destination(ContentNode destination, long page, LayoutRect shown, LayoutMatrix transform, PdfLookup lookup)
    {
        var (kind, at) = Read(destination, lookup);
        var swaps = SwapsAxes(transform);
        var target = PdfWritten.Reference(page);

        LayoutRect Area(double left, double bottom, double right, double top) =>
            LayoutRect.Transform(new LayoutRect(new LayoutPoint(left, bottom), new LayoutPoint(right, top)), transform);

        string Written(string name, params double[] numbers) => PdfWritten.Array([target, PdfWritten.Name(name), .. numbers.Select(PdfWritten.Number)]);

        switch (kind)
        {
            case "XYZ":
                var corner = Area(at(2) ?? Left(shown), Low(shown), Right(shown), at(3) ?? High(shown));
                var items = PdfValues.Items(lookup.Resolved(destination)!).ToList();
                var zoom = items.Count > 4 ? items[4].Print() : "null";
                return PdfWritten.Array([target, "/XYZ", PdfWritten.Number(Left(corner)), PdfWritten.Number(High(corner)), zoom]);

            case "FitH" or "FitBH":
                var across = Area(Left(shown), Low(shown), Right(shown), at(2) ?? High(shown));
                return swaps ? Written(kind == "FitH" ? "FitV" : "FitBV", Left(across)) : Written(kind, High(across));

            case "FitV" or "FitBV":
                var down = Area(at(2) ?? Left(shown), Low(shown), Right(shown), High(shown));
                return swaps ? Written(kind == "FitV" ? "FitH" : "FitBH", High(down)) : Written(kind, Left(down));

            case "FitR":
                var box = Area(at(2) ?? Left(shown), at(3) ?? Low(shown), at(4) ?? Right(shown), at(5) ?? High(shown));
                return Written("FitR", Left(box), Low(box), Right(box), High(box));

            default:
                // Fit and FitB fit the page, which is now the rectangle it covers.
                var whole = LayoutRect.Transform(shown, transform);
                return Written("FitR", Left(whole), Low(whole), Right(whole), High(whole));
        }
    }

    /// <summary>An explicit destination's kind, and its numbers by place — null for one that is null, or no number.</summary>
    private static (string? Kind, Func<int, double?> At) Read(ContentNode destination, PdfLookup lookup)
    {
        var items = lookup.Resolved(destination) is { Kind: PdfKinds.Array } array ? PdfValues.Items(array).ToList() : [];
        var kind = items.Count > 1 ? PdfValues.Name(lookup.Resolved(items[1])) : null;
        return (kind, at => at < items.Count ? PdfValues.Number(lookup.Resolved(items[at])) : null);
    }

    // A rectangle in user space keeps y up: its Y is its bottom edge, and its Bottom — Y and its height — its top.
    private static double Left(LayoutRect rect) => rect.X;

    private static double Right(LayoutRect rect) => rect.X + rect.Width;

    private static double Low(LayoutRect rect) => rect.Y;

    private static double High(LayoutRect rect) => rect.Y + rect.Height;
}
