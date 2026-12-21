namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>
/// A hatched brush as GDI and GDI+ draw one: a cell eight device pixels square, repeated from the picture's corner, its lines a pixel wide
/// over the back colour where there is one. GDI+'s styles past the six lined ones are dot patterns by how much of the cell they cover, and
/// are drawn as their two colours mixed by that much — which is what they come to a few pixels off.
/// </summary>
internal static class MetafileHatches
{
    // GDI+'s percentage styles, 6 to 17: five to ninety percent of the cell in the fore colour.
    private static readonly double[] Percents = [0.05, 0.10, 0.20, 0.25, 0.30, 0.40, 0.50, 0.60, 0.70, 0.75, 0.80, 0.90];

    public static LayoutInk Ink(ILayoutMedium medium, int style, LayoutColor fore, LayoutColor? back, double pixel, LayoutRect reach)
    {
        if (style > 5)
        {
            var share = style - 6 < Percents.Length ? Percents[style - 6] : 0.5;
            var under = back ?? fore with { A = 0 };
            byte Mix(byte a, byte b) => (byte)Math.Round(b + ((a - b) * share));
            return medium.Ink(new LayoutColor(Mix(fore.A, under.A), Mix(fore.R, under.R), Mix(fore.G, under.G), Mix(fore.B, under.B)));
        }

        var cell = 8 * pixel;
        var box = new LayoutRect(0, 0, cell, cell);
        var build = new LayoutBuilder(medium);
        build.Open("metafile-hatch", stops: LayoutStops.None);
        if (back is { } behind) build.Draw(new RuleMark(box, medium.Ink(behind)));

        var line = medium.Stroke(medium.Ink(fore), pixel);
        var middle = cell / 2;
        void Rule(double x0, double y0, double x1, double y1) =>
            build.Draw(new GeometryMark(medium.Line(new LayoutPoint(x0, y0), new LayoutPoint(x1, y1)), null, line));

        switch (style)
        {
            case 0: Rule(0, middle, cell, middle); break;
            case 1: Rule(middle, 0, middle, cell); break;
            case 2: Rule(0, 0, cell, cell); break;
            case 3: Rule(0, cell, cell, 0); break;
            case 4: Rule(0, middle, cell, middle); Rule(middle, 0, middle, cell); break;
            default: Rule(0, 0, cell, cell); Rule(0, cell, cell, 0); break;
        }

        build.Covers(box);
        build.Close();
        return medium.TileInk(build.Seal().Root, box, new LayoutVector(cell, cell), LayoutMatrix.Identity, reach);
    }
}
