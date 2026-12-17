using System.Globalization;
using Nexaflow.Fonts;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Layout.Maths;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>The parts of a formula's structure, each set by the maths face's constants as OpenType's MATH table describes their use.</summary>
internal sealed partial class DocxMathSetter
{
    /// <summary>A part of a formula's structure, set: what its properties say, in what its marks are set in.</summary>
    private MathBox Structure(ContentPart part, DocxMathElement element, Setting s)
    {
        var own = s with { Look = element.Control };
        return element.Construct switch
        {
            DocxMathFraction fraction => Fraction(part, fraction, own),
            DocxMathRadical radical => Radical(part, radical, own),
            DocxMathNary nary => Nary(part, nary, own),
            DocxMathScripts scripts => Scripted(part, scripts, own),
            DocxMathDelimiter delimiter => Delimited(part, delimiter, own),
            DocxMathMatrix matrix => Matrix(part, matrix, own),
            DocxMathAccent accent => Accented(part, accent, own),
            DocxMathBar bar => Barred(part, bar, own),
            DocxMathBox box => Boxed(part, box, own),
            DocxMathBorderBox border => Bordered(part, border, own),
            DocxMathGroupCharacter group => Grouped(part, group, own),
            DocxMathLimit limit => Limited(part, limit, own),
            DocxMathFunction => Function(part, own),
            DocxMathEquationArray array => EquationArray(part, array, own),
            DocxMathPhantom phantom => Phantom(part, phantom, own),
            _ => Argument(part, own),
        };
    }

    /// <summary>The first argument of <paramref name="part"/> called <paramref name="name"/>, or null.</summary>
    private static ContentPart? ArgumentOf(ContentPart part, string name) => ArgumentsOf(part, name).FirstOrDefault();

    /// <summary>The arguments of <paramref name="part"/> called <paramref name="name"/>, in order.</summary>
    private static IEnumerable<ContentPart> ArgumentsOf(ContentPart part, string name)
    {
        foreach (var child in part.Children)
            if (child.Node is DocxMathElement { Ignored: false, Construct: DocxMathArgument argument } && argument.Name == name)
                yield return child;
    }

    /// <summary>The rows of a matrix, in order.</summary>
    private static IEnumerable<ContentPart> RowsOf(ContentPart part)
    {
        foreach (var child in part.Children)
            if (child.Node is DocxMathElement { Ignored: false, Construct: DocxMathMatrixRow })
                yield return child;
    }

    private static double C(Setting s, MathConstant constant) => s.Font.Constant(constant, Size(s));

    /// <summary><paramref name="box"/> raised by <paramref name="up"/> — lowered, where it is less than nought — as a box of its own.</summary>
    private static MathBox Raised(MathBox box, double up) => up == 0 ? box : new MathGroup([(box, 0, -up)])
    {
        Width = box.Width,
        Height = box.Height + up,
        Depth = box.Depth - up,
        Italic = box.Italic,
        Accent = box.Accent,
        Left = box.Left,
        Right = box.Right,
        Single = box.Single,
    };

    /// <summary>Pieces one after another, each at its place across and down from the baseline, gathered into one box of the given classes.</summary>
    private static MathGroup Together(IReadOnlyList<(MathBox Box, double X, double Y)> items, double width, MathClass left = MathClass.Ordinary,
                                      MathClass? right = null, double italic = 0)
    {
        var height = 0.0;
        var depth = 0.0;
        foreach (var (box, _, y) in items)
        {
            height = Math.Max(height, box.Height - y);
            depth = Math.Max(depth, box.Depth + y);
        }

        return new MathGroup(items) { Width = width, Height = height, Depth = depth, Left = left, Right = right ?? left, Italic = italic };
    }

    // ── Fractions ───────────────────────────────────────────────────────────

    private MathBox Fraction(ContentPart part, DocxMathFraction fraction, Setting s)
    {
        var small = s.Settings.SmallFractions;
        var numerator = ArgumentOf(part, "num");
        var denominator = ArgumentOf(part, "den");

        switch (fraction.Kind)
        {
            case "lin":
            {
                var top = Argument(numerator, s);
                var bottom = Argument(denominator, s);
                var slash = Character('/', s, MathClass.Ordinary);
                return Together([(top, 0, 0), (slash, top.Width, 0), (bottom, top.Width + slash.Width, 0)], top.Width + slash.Width + bottom.Width);
            }

            case "skw":
                return Skewed(Argument(numerator, s with { Style = s.Style.Superscript() }), Argument(denominator, s with { Style = s.Style.Subscript() }), s);

            default:
                var over = Argument(numerator, s with { Style = s.Style.Numerator(small) });
                var under = Argument(denominator, s with { Style = s.Style.Denominator(small) });
                return Stacked(over, under, fraction.Kind == "bar", s.Style.Display && !small, s);
        }
    }

    /// <summary>
    /// A numerator over a denominator: each shifted from the baseline as far as the face says, and further where they would come nearer the
    /// bar — or each other, with none — than it allows; the bar on the axis.
    /// </summary>
    private MathBox Stacked(MathBox over, MathBox under, bool bar, bool display, Setting s)
    {
        var axis = C(s, MathConstant.AxisHeight);
        double up, down, thickness = 0;

        if (bar)
        {
            thickness = C(s, MathConstant.FractionRuleThickness);
            up = C(s, display ? MathConstant.FractionNumeratorDisplayStyleShiftUp : MathConstant.FractionNumeratorShiftUp);
            down = C(s, display ? MathConstant.FractionDenominatorDisplayStyleShiftDown : MathConstant.FractionDenominatorShiftDown);
            var aboveGap = C(s, display ? MathConstant.FractionNumDisplayStyleGapMin : MathConstant.FractionNumeratorGapMin);
            var belowGap = C(s, display ? MathConstant.FractionDenomDisplayStyleGapMin : MathConstant.FractionDenominatorGapMin);
            up = Math.Max(up, axis + (thickness / 2) + aboveGap + over.Depth);
            down = Math.Max(down, under.Height + belowGap - axis + (thickness / 2));
        }
        else
        {
            up = C(s, display ? MathConstant.StackTopDisplayStyleShiftUp : MathConstant.StackTopShiftUp);
            down = C(s, display ? MathConstant.StackBottomDisplayStyleShiftDown : MathConstant.StackBottomShiftDown);
            var gap = C(s, display ? MathConstant.StackDisplayStyleGapMin : MathConstant.StackGapMin);
            var actual = (up - over.Depth) - (under.Height - down);
            if (actual < gap)
            {
                up += (gap - actual) / 2;
                down += (gap - actual) / 2;
            }
        }

        var width = Math.Max(over.Width, under.Width);
        var items = new List<(MathBox, double, double)>
        {
            (over, (width - over.Width) / 2, -up),
            (under, (width - under.Width) / 2, down),
        };

        if (bar) items.Add((new MathRule(0, axis + (thickness / 2), width, thickness, Ink(s.Look)), 0, 0));

        return Together(items, width, MathClass.Inner);
    }

    /// <summary>A skewed fraction: the numerator raised and the denominator lowered either side of a slash, the gaps between them the face's.</summary>
    private MathBox Skewed(MathBox over, MathBox under, Setting s)
    {
        var axis = C(s, MathConstant.AxisHeight);
        var across = C(s, MathConstant.SkewedFractionHorizontalGap);
        var apart = C(s, MathConstant.SkewedFractionVerticalGap);
        var thickness = C(s, MathConstant.FractionRuleThickness);

        var up = axis + (apart / 2) + over.Depth;
        var down = under.Height - axis + (apart / 2);
        var top = up + over.Height;
        var bottom = down + under.Depth;

        var slash = new MathStroke(new LayoutPoint(over.Width, bottom), new LayoutPoint(over.Width + across, -top), thickness, Ink(s.Look));
        return Together([(over, 0, -up), (slash, 0, 0), (under, over.Width + across, down)], over.Width + across + under.Width, MathClass.Inner);
    }

    // ── Radicals ────────────────────────────────────────────────────────────

    /// <summary>
    /// A radical: its sign grown to reach over what it holds with the face's gap and rule above it, the rule drawn from the sign's end over
    /// all of it, and its degree, where it shows one, set small in the crook of the sign.
    /// </summary>
    private MathBox Radical(ContentPart part, DocxMathRadical radical, Setting s)
    {
        var inside = Argument(ArgumentOf(part, "e"), s with { Style = s.Style.Crowded() });
        var thickness = C(s, MathConstant.RadicalRuleThickness);
        var gap = C(s, s.Style.Display ? MathConstant.RadicalDisplayStyleVerticalGap : MathConstant.RadicalVerticalGap);
        var extra = C(s, MathConstant.RadicalExtraAscender);

        var target = inside.Height + inside.Depth + gap + thickness;
        var sign = Stretched(0x221A, vertical: true, target, s, MathClass.Ordinary);
        var reach = sign.Height + sign.Depth;
        if (reach > target) gap += (reach - target) / 2;

        var ruleTop = inside.Height + gap + thickness;
        var signDown = sign.Height - ruleTop;

        var items = new List<(MathBox, double, double)>();
        var signAt = 0.0;
        var height = ruleTop + extra;

        var degree = radical.HideDegree ? null : ArgumentOf(part, "deg");
        if (degree is not null)
        {
            var set = Argument(degree, s with { Style = new MathStyle(false, 2, true) });
            if (set.Width > 0)
            {
                var before = C(s, MathConstant.RadicalKernBeforeDegree);
                var after = C(s, MathConstant.RadicalKernAfterDegree);
                var bottom = signDown + sign.Depth;
                var raise = s.Font.RadicalDegreeBottomRaise * reach;
                var degreeDown = bottom - raise;

                items.Add((set, before, degreeDown));
                signAt = Math.Max(0, before + set.Width + after);
                height = Math.Max(height, set.Height - degreeDown);
            }
        }

        var ruleAt = signAt + sign.Width;
        items.Add((sign, signAt, signDown));
        items.Add((new MathRule(ruleAt, ruleTop, inside.Width, thickness, Ink(s.Look)), 0, 0));
        items.Add((inside, ruleAt, 0));

        var group = Together(items, ruleAt + inside.Width);
        return group with { Height = Math.Max(group.Height, height) };
    }

    // ── N-ary operators ─────────────────────────────────────────────────────

    /// <summary>
    /// An n-ary operator: its character set large in a display — at least as tall as the face says such an operator is — and grown with what
    /// it operates on where it says so, on the axis; its limits over and under it or beside it as scripts, where it or the document's
    /// settings put them; and what it operates on after it.
    /// </summary>
    private MathBox Nary(ContentPart part, DocxMathNary nary, Setting s)
    {
        var body = Argument(ArgumentOf(part, "e"), s);
        var axis = C(s, MathConstant.AxisHeight);
        var size = Size(s);

        MathBox sign = MathSpace.Of(0);
        var codepoint = nary.Operator.Length == 0 ? -1 : char.ConvertToUtf32(nary.Operator, 0);
        if (codepoint > 0)
        {
            var least = s.Style.Display ? s.Font.DisplayOperatorMinHeight(size) : 0;
            if (nary.Grow) least = Math.Max(least, 2 * Math.Max(body.Height - axis, body.Depth + axis));

            var drawn = least > 0 ? Stretched(codepoint, vertical: true, least, s, MathClass.Operator) : Character(codepoint, s, MathClass.Operator);
            sign = Raised(drawn, axis - ((drawn.Height - drawn.Depth) / 2));
        }

        var integral = codepoint > 0 && DocxMathCharacters.Integral(codepoint);
        var limits = nary.Limits ?? (integral ? s.Settings.IntegralLimits : s.Settings.NaryLimits);

        var lower = nary.HideSubscript ? null : ArgumentOf(part, "sub");
        var upper = nary.HideSuperscript ? null : ArgumentOf(part, "sup");
        var under = lower is null ? null : Argument(lower, s with { Style = s.Style.Subscript() });
        var over = upper is null ? null : Argument(upper, s with { Style = s.Style.Superscript() });
        if (under is { Width: 0, Height: 0, Depth: 0 }) under = null;
        if (over is { Width: 0, Height: 0, Depth: 0 }) over = null;

        var operated = limits == "undOvr" ? Limits(sign, under, over, s) : Scripts(sign, under, over, s, large: true);
        operated = operated with { Left = MathClass.Operator, Right = MathClass.Operator };

        if (body is { Width: 0 }) return operated;

        var space = Spacing(MathClass.Operator, body.Left, s.Style.Depth > 0) * size / 18;
        return Together([(operated, 0, 0), (body, operated.Width + space, 0)], operated.Width + space + body.Width, MathClass.Operator,
                        body.Right, body.Italic);
    }

    /// <summary>Limits over and under a base, centred on it — each as far from it as the face says, the upper moved right and the lower left by half its italic correction.</summary>
    private MathBox Limits(MathBox nucleus, MathBox? under, MathBox? over, Setting s)
    {
        var width = Math.Max(nucleus.Width, Math.Max(under?.Width ?? 0, over?.Width ?? 0));
        var italic = nucleus.Italic;
        var items = new List<(MathBox, double, double)> { (nucleus, (width - nucleus.Width) / 2, 0) };

        if (over is not null)
        {
            var gap = Math.Max(C(s, MathConstant.UpperLimitGapMin), C(s, MathConstant.UpperLimitBaselineRiseMin) - over.Depth);
            items.Add((over, ((width - over.Width) / 2) + (italic / 2), -(nucleus.Height + gap + over.Depth)));
        }

        if (under is not null)
        {
            var gap = Math.Max(C(s, MathConstant.LowerLimitGapMin), C(s, MathConstant.LowerLimitBaselineDropMin) - under.Height);
            items.Add((under, ((width - under.Width) / 2) - (italic / 2), nucleus.Depth + gap + under.Height));
        }

        return Together(items, width, nucleus.Left, nucleus.Right);
    }

    // ── Scripts ─────────────────────────────────────────────────────────────

    private MathBox Scripted(ContentPart part, DocxMathScripts scripts, Setting s)
    {
        var nucleus = Argument(ArgumentOf(part, "e"), s);
        var under = scripts.Kind is "sSub" or "sSubSup" or "sPre" ? Argument(ArgumentOf(part, "sub"), s with { Style = s.Style.Subscript() }) : null;
        var over = scripts.Kind is "sSup" or "sSubSup" or "sPre" ? Argument(ArgumentOf(part, "sup"), s with { Style = s.Style.Superscript() }) : null;

        return scripts.Kind == "sPre" ? Prescripts(nucleus, under, over, s) : Scripts(nucleus, under, over, s, large: false);
    }

    /// <summary>
    /// How far a subscript and a superscript on <paramref name="nucleus"/> stand from its baseline: as far as the face says, further where the
    /// base reaches further — unless it is one character — and apart by at least the face's gap between them.
    /// </summary>
    private static (double Down, double Up) Shifts(MathBox nucleus, MathBox? under, MathBox? over, Setting s, bool large)
    {
        var drops = large || !nucleus.Single;
        double down = 0, up = 0;

        if (under is not null)
            down = Math.Max(C(s, MathConstant.SubscriptShiftDown),
                            Math.Max(drops ? nucleus.Depth + C(s, MathConstant.SubscriptBaselineDropMin) : 0, under.Height - C(s, MathConstant.SubscriptTopMax)));

        if (over is not null)
            up = Math.Max(C(s, s.Style.Cramped ? MathConstant.SuperscriptShiftUpCramped : MathConstant.SuperscriptShiftUp),
                          Math.Max(drops ? nucleus.Height - C(s, MathConstant.SuperscriptBaselineDropMax) : 0, C(s, MathConstant.SuperscriptBottomMin) + over.Depth));

        if (under is not null && over is not null)
        {
            var gap = (up - over.Depth) - (under.Height - down);
            var least = C(s, MathConstant.SubSuperscriptGapMin);
            if (gap < least) down += least - gap;

            var lift = C(s, MathConstant.SuperscriptBottomMaxWithSubscript) - (up - over.Depth);
            if (lift > 0)
            {
                up += lift;
                down -= lift;
            }
        }

        return (down, up);
    }

    /// <summary>Scripts after a base: the superscript past its italic correction, the subscript — a large operator's — drawn back by it; the face's room after them.</summary>
    private MathBox Scripts(MathBox nucleus, MathBox? under, MathBox? over, Setting s, bool large)
    {
        if (under is null && over is null) return nucleus;

        var (down, up) = Shifts(nucleus, under, over, s, large);
        var italic = nucleus.Italic;
        var overAt = nucleus.Width + (large ? 0 : italic);
        var underAt = nucleus.Width - (large ? italic : 0);

        var items = new List<(MathBox, double, double)> { (nucleus, 0, 0) };
        var end = nucleus.Width;
        if (over is not null)
        {
            items.Add((over, overAt, -up));
            end = Math.Max(end, overAt + over.Width);
        }

        if (under is not null)
        {
            items.Add((under, underAt, down));
            end = Math.Max(end, underAt + under.Width);
        }

        return Together(items, end + C(s, MathConstant.SpaceAfterScript), nucleus.Left, nucleus.Right);
    }

    /// <summary>Scripts before a base, each set against it.</summary>
    private MathBox Prescripts(MathBox nucleus, MathBox? under, MathBox? over, Setting s)
    {
        if (under is null && over is null) return nucleus;

        var (down, up) = Shifts(nucleus, under, over, s, large: false);
        var room = C(s, MathConstant.SpaceAfterScript);
        var width = Math.Max(under?.Width ?? 0, over?.Width ?? 0) + room;

        var items = new List<(MathBox, double, double)> { (nucleus, width, 0) };
        if (over is not null) items.Add((over, width - room - over.Width, -up));
        if (under is not null) items.Add((under, width - room - under.Width, down));

        return Together(items, width + nucleus.Width, MathClass.Ordinary, nucleus.Right, nucleus.Italic);
    }

    // ── Delimiters ──────────────────────────────────────────────────────────

    /// <summary>
    /// Delimiters round what they hold: each grown, where they grow, to reach over all of it — centred on the axis, or matching its height
    /// and depth — and the separator between each two of what they hold grown the same.
    /// </summary>
    private MathBox Delimited(ContentPart part, DocxMathDelimiter delimiter, Setting s)
    {
        var held = ArgumentsOf(part, "e").Select(argument => Argument(argument, s)).ToList();
        var height = held.Count == 0 ? 0 : held.Max(box => box.Height);
        var depth = held.Count == 0 ? 0 : held.Max(box => box.Depth);
        var axis = C(s, MathConstant.AxisHeight);

        var target = delimiter.Matched ? height + depth : 2 * Math.Max(height - axis, depth + axis);
        var middle = delimiter.Matched ? (height - depth) / 2 : axis;

        MathBox? Fence(string written, MathClass kind)
        {
            if (written.Length == 0) return null;

            var codepoint = char.ConvertToUtf32(written, 0);
            var drawn = delimiter.Grow ? Stretched(codepoint, vertical: true, target, s, kind) : Character(codepoint, s, kind);
            return delimiter.Grow ? Raised(drawn, middle - ((drawn.Height - drawn.Depth) / 2)) : drawn;
        }

        var items = new List<(MathBox, double, double)>();
        var x = 0.0;

        void Put(MathBox box)
        {
            items.Add((box, x, 0));
            x += box.Width;
        }

        var opening = Fence(delimiter.Begin, MathClass.Opening);
        if (opening is not null) Put(opening);

        for (var at = 0; at < held.Count; at++)
        {
            if (at > 0 && Fence(delimiter.Separator, MathClass.Ordinary) is { } separator) Put(separator);
            Put(held[at]);
        }

        var closing = Fence(delimiter.End, MathClass.Closing);
        if (closing is not null) Put(closing);

        return Together(items, x, opening is null ? held.FirstOrDefault()?.Left ?? MathClass.Ordinary : MathClass.Opening,
                        closing is null ? held.LastOrDefault()?.Right ?? MathClass.Ordinary : MathClass.Closing);
    }

    // ── Matrices and arrays ─────────────────────────────────────────────────

    /// <summary>
    /// A matrix: its cells set in columns as wide as their widest cell, each standing in its column as the column says, the columns apart by
    /// the room its properties say; its rows apart by theirs; its baseline where its properties put it.
    /// </summary>
    private MathBox Matrix(ContentPart part, DocxMathMatrix matrix, Setting s)
    {
        var rows = RowsOf(part).Select(row => ArgumentsOf(row, "e").Select(cell => Argument(cell, s)).ToList()).ToList();
        if (rows.Count == 0) return MathSpace.Of(0);

        var columns = rows.Max(row => row.Count);
        var widths = new double[columns];
        foreach (var row in rows)
            for (var at = 0; at < row.Count; at++)
                widths[at] = Math.Max(widths[at], row[at].Width);

        var em = Size(s);
        var gap = matrix.ColumnGapRule switch
        {
            1 => 1.5 * em,
            2 => 2 * em,
            3 => DocxUnits.Dip(matrix.ColumnGap / DocxValues.TwipsPerPoint),
            4 => matrix.ColumnGap / 2.0 * em,
            _ => em,
        };
        gap = Math.Max(gap, DocxUnits.Dip(matrix.ColumnSpacing));

        var starts = new double[columns];
        for (var at = 1; at < columns; at++) starts[at] = starts[at - 1] + widths[at - 1] + gap;
        var width = columns == 0 ? 0 : starts[^1] + widths[^1];

        var items = new List<(MathBox, double, double)>();
        var baselines = Baselines(rows.Select(row => (row.Count == 0 ? 0 : row.Max(cell => cell.Height), row.Count == 0 ? 0 : row.Max(cell => cell.Depth))).ToList(),
                                  matrix.RowRule, matrix.RowSpacing, s);

        for (var r = 0; r < rows.Count; r++)
            for (var c = 0; c < rows[r].Count; c++)
            {
                var cell = rows[r][c];
                var room = widths[c] - cell.Width;
                var shift = matrix.Columns.Of(c) switch
                {
                    "left" => 0,
                    "right" => room,
                    _ => room / 2,
                };

                items.Add((cell, starts[c] + shift, baselines[r]));
            }

        return Based(Together(items, width), matrix.BaseJustification, baselines, s);
    }

    /// <summary>
    /// An equation array: its rows one under another, each cut at its <c>&amp;</c>s into columns that stand under one another — the first of
    /// each pair set against its end, the second against its start, and rows with no <c>&amp;</c> in any centred — its baseline where its
    /// properties put it.
    /// </summary>
    private MathBox EquationArray(ContentPart part, DocxMathEquationArray array, Setting s)
    {
        var inArray = s with { InArray = true };
        var rows = ArgumentsOf(part, "e").Select(row => Compose(Gathered(row, Sized(row, inArray)).Items, Sized(row, inArray))).ToList();
        if (rows.Count == 0) return MathSpace.Of(0);

        var columns = rows.Max(row => row.Columns.Count) + 1;
        var cells = rows.Select(row =>
        {
            var cut = new List<MathBox>(columns);
            for (var at = 0; at <= row.Columns.Count; at++)
                cut.Add(row.Between(at == 0 ? -1 : row.Columns[at - 1], at < row.Columns.Count ? row.Columns[at] : row.Pieces.Count));
            return cut;
        }).ToList();

        var widths = new double[columns];
        foreach (var row in cells)
            for (var at = 0; at < row.Count; at++)
                widths[at] = Math.Max(widths[at], row[at].Width);

        var starts = new double[columns];
        for (var at = 1; at < columns; at++) starts[at] = starts[at - 1] + widths[at - 1];

        var baselines = Baselines(rows.Select(row => (row.Height, row.Depth)).ToList(), array.RowRule, array.RowSpacing, s);
        var items = new List<(MathBox, double, double)>();
        for (var r = 0; r < cells.Count; r++)
            for (var c = 0; c < cells[r].Count; c++)
            {
                var cell = cells[r][c];
                var shift = columns == 1 ? (widths[c] - cell.Width) / 2 : c % 2 == 0 ? widths[c] - cell.Width : 0;
                items.Add((cell, starts[c] + shift, baselines[r]));
            }

        return Based(Together(items, starts[^1] + widths[^1]), array.BaseJustification, baselines, s);
    }

    /// <summary>
    /// Where each row of a stack of them stands below the first's baseline: as far apart as the rule says — single, one and a half or double
    /// the face's lines, exactly the amount written in twentieths of a point, or a multiple of the face's lines in halves — and never nearer
    /// than their ink and the face's leading allow, but where the rule says exactly.
    /// </summary>
    private List<double> Baselines(List<(double Height, double Depth)> rows, int rule, int amount, Setting s)
    {
        var size = Size(s);
        var line = s.Font.Tables is { } tables ? tables.LineSpacing * size / tables.UnitsPerEm : 1.2 * size;
        var leading = C(s, MathConstant.MathLeading);
        var apart = rule switch
        {
            1 => 1.5 * line,
            2 => 2 * line,
            3 => DocxUnits.Dip(amount / DocxValues.TwipsPerPoint),
            4 => amount / 2.0 * line,
            _ => line,
        };

        var baselines = new List<double>(rows.Count) { 0 };
        for (var at = 1; at < rows.Count; at++)
        {
            var natural = rows[at - 1].Depth + leading + rows[at].Height;
            baselines.Add(baselines[^1] + (rule == 3 ? apart : Math.Max(apart, natural)));
        }

        return baselines;
    }

    /// <summary>A stack of rows given its baseline: the first row's (<c>top</c>), the last's (<c>bot</c>), or with its middle on the axis.</summary>
    private static MathBox Based(MathGroup stack, string justification, List<double> baselines, Setting s)
    {
        var up = justification switch
        {
            "top" => 0,
            "bot" => baselines[^1],
            _ => ((stack.Depth - stack.Height) / 2) + C(s, MathConstant.AxisHeight),
        };

        return Raised(stack, up);
    }

    // ── Accents, bars and boxes ─────────────────────────────────────────────

    /// <summary>
    /// An accent over its base: grown across, where the face grows it, as wide as the base without passing it; attached where the face says
    /// each attaches; a combining mark set as it is designed to stand over a letter as tall as the face's accent base height, raised by as
    /// much as the base is taller — any other character set clear above the base.
    /// </summary>
    private MathBox Accented(ContentPart part, DocxMathAccent accent, Setting s)
    {
        var nucleus = Argument(ArgumentOf(part, "e"), s with { Style = s.Style.Crowded() });
        if (accent.Character.Length == 0) return nucleus;

        var codepoint = char.ConvertToUtf32(accent.Character, 0);
        var mark = nucleus.Single ? Character(codepoint, s, MathClass.Ordinary) : Fitted(codepoint, nucleus.Width, s);

        var combining = CharUnicodeInfo.GetUnicodeCategory(codepoint) == UnicodeCategory.NonSpacingMark;
        var up = combining
            ? Math.Max(0, nucleus.Height - C(s, MathConstant.AccentBaseHeight))
            : nucleus.Height + C(s, MathConstant.OverbarVerticalGap) + mark.Depth;

        var across = nucleus.Attachment - mark.Attachment;
        var group = Together([(nucleus, 0, 0), (mark, across, -up)], nucleus.Width, nucleus.Left, nucleus.Right, nucleus.Italic);
        return group with { Depth = nucleus.Depth, Accent = nucleus.Accent };
    }

    /// <summary>A bar over (<c>top</c>) or under its base, as thick and as far from it as the face says, with the room the face keeps past it.</summary>
    private MathBox Barred(ContentPart part, DocxMathBar bar, Setting s)
    {
        var nucleus = Argument(ArgumentOf(part, "e"), bar.Top ? s with { Style = s.Style.Crowded() } : s);
        var ink = Ink(s.Look);

        if (bar.Top)
        {
            var gap = C(s, MathConstant.OverbarVerticalGap);
            var thickness = C(s, MathConstant.OverbarRuleThickness);
            var group = Together([(nucleus, 0, 0), (new MathRule(0, nucleus.Height + gap + thickness, nucleus.Width, thickness, ink), 0, 0)], nucleus.Width,
                                 nucleus.Left, nucleus.Right);
            return group with { Height = nucleus.Height + gap + thickness + C(s, MathConstant.OverbarExtraAscender) };
        }

        var under = C(s, MathConstant.UnderbarVerticalGap);
        var rule = C(s, MathConstant.UnderbarRuleThickness);
        var below = Together([(nucleus, 0, 0), (new MathRule(0, -(nucleus.Depth + under), nucleus.Width, rule, ink), 0, 0)], nucleus.Width, nucleus.Left,
                             nucleus.Right);
        return below with { Depth = nucleus.Depth + under + rule + C(s, MathConstant.UnderbarExtraDescender), Height = nucleus.Height };
    }

    /// <summary>
    /// A box (<c>m:box</c>): what it holds, set as it is — as one operator where it emulates one, taking the class of what it holds or, for
    /// what is ordinary, a relation's; as a differential, with a thin space before it.
    /// </summary>
    private MathBox Boxed(ContentPart part, DocxMathBox box, Setting s)
    {
        var inside = Argument(ArgumentOf(part, "e"), s);
        if (box.OperatorEmulator)
        {
            var kind = inside.Left == inside.Right && inside.Left is not MathClass.Ordinary and not MathClass.None ? inside.Left : MathClass.Relation;
            return inside with { Left = kind, Right = kind };
        }

        return box.Differential ? inside with { Left = MathClass.Operator } : inside;
    }

    /// <summary>A box drawn round its base, the sides it does not hide drawn and the strikes it asks for drawn through it.</summary>
    private MathBox Bordered(ContentPart part, DocxMathBorderBox border, Setting s)
    {
        var inside = Argument(ArgumentOf(part, "e"), s);
        var pad = C(s, MathConstant.OverbarVerticalGap);
        var thickness = C(s, MathConstant.OverbarRuleThickness);
        var ink = Ink(s.Look);

        var top = inside.Height + pad + thickness;
        var bottom = inside.Depth + pad + thickness;
        var width = inside.Width + (2 * (pad + thickness));

        var items = new List<(MathBox, double, double)> { (inside, pad + thickness, 0) };
        if (!border.HideTop) items.Add((new MathRule(0, top, width, thickness, ink), 0, 0));
        if (!border.HideBottom) items.Add((new MathRule(0, -bottom + thickness, width, thickness, ink), 0, 0));
        if (!border.HideLeft) items.Add((new MathRule(0, top, thickness, top + bottom, ink), 0, 0));
        if (!border.HideRight) items.Add((new MathRule(width - thickness, top, thickness, top + bottom, ink), 0, 0));

        var middle = (bottom - top) / 2;
        if (border.StrikeHorizontal) items.Add((new MathStroke(new LayoutPoint(0, middle), new LayoutPoint(width, middle), thickness, ink), 0, 0));
        if (border.StrikeVertical) items.Add((new MathStroke(new LayoutPoint(width / 2, -top), new LayoutPoint(width / 2, bottom), thickness, ink), 0, 0));
        if (border.StrikeRising) items.Add((new MathStroke(new LayoutPoint(0, bottom), new LayoutPoint(width, -top), thickness, ink), 0, 0));
        if (border.StrikeFalling) items.Add((new MathStroke(new LayoutPoint(0, -top), new LayoutPoint(width, bottom), thickness, ink), 0, 0));

        var group = Together(items, width, inside.Left, inside.Right);
        return group with { Height = top, Depth = bottom };
    }

    /// <summary>
    /// A character grouping its base — a brace over or under it — grown across as wide as the base, as far from it as the face keeps a
    /// stretched stack's parts; the base on the baseline, or the character, as the group's vertical justification says.
    /// </summary>
    private MathBox Grouped(ContentPart part, DocxMathGroupCharacter group, Setting s)
    {
        var nucleus = Argument(ArgumentOf(part, "e"), s);
        if (group.Character.Length == 0) return nucleus;

        var mark = Stretched(char.ConvertToUtf32(group.Character, 0), vertical: false, nucleus.Width, s, MathClass.Ordinary);
        var over = group.Position == "top";
        var markDown = over
            ? -(nucleus.Height + C(s, MathConstant.StretchStackGapAboveMin) + mark.Depth)
            : nucleus.Depth + C(s, MathConstant.StretchStackGapBelowMin) + mark.Height;

        var width = Math.Max(nucleus.Width, mark.Width);
        var stack = Together([(nucleus, (width - nucleus.Width) / 2, 0), (mark, (width - mark.Width) / 2, markDown)], width, nucleus.Left, nucleus.Right);

        // The base stands on the baseline where the justification names the side it is on; else the character does.
        var baseStands = over ? group.VerticalJustification == "bot" : group.VerticalJustification == "top";
        return baseStands ? stack : Raised(stack, markDown);
    }

    /// <summary>A limit under or over its base, set as a script and centred on it, as far from it as the face keeps a limit.</summary>
    private MathBox Limited(ContentPart part, DocxMathLimit limit, Setting s)
    {
        var nucleus = Argument(ArgumentOf(part, "e"), s);
        var bound = Argument(ArgumentOf(part, "lim"), s with { Style = limit.Lower ? s.Style.Subscript() : s.Style.Superscript() });

        return limit.Lower ? Limits(nucleus with { Italic = 0 }, bound, null, s) : Limits(nucleus with { Italic = 0 }, null, bound, s);
    }

    /// <summary>A function applied: its name, an operator to what follows, then its argument with the room an operator keeps before it.</summary>
    private MathBox Function(ContentPart part, Setting s)
    {
        var name = Argument(ArgumentOf(part, "fName"), s) with { Left = MathClass.Operator, Right = MathClass.Operator };
        var argument = Argument(ArgumentOf(part, "e"), s);
        if (argument.Width == 0) return name;

        var space = Spacing(MathClass.Operator, argument.Left, s.Style.Depth > 0) * Size(s) / 18;
        return Together([(name, 0, 0), (argument, name.Width + space, 0)], name.Width + space + argument.Width, MathClass.Operator, argument.Right,
                        argument.Italic);
    }

    /// <summary>A phantom: what it holds taking its room — less what it zeroes — shown or not, and transparent to the spacing round it or not.</summary>
    private MathBox Phantom(ContentPart part, DocxMathPhantom phantom, Setting s)
    {
        var inside = Argument(ArgumentOf(part, "e"), s);
        MathBox shown = phantom.Show ? inside : MathSpace.Of(inside.Width);

        var group = new MathGroup([(shown, 0, 0)])
        {
            Width = phantom.ZeroWidth ? 0 : inside.Width,
            Height = phantom.ZeroAscent ? 0 : inside.Height,
            Depth = phantom.ZeroDescent ? 0 : inside.Depth,
            Left = phantom.Transparent ? inside.Left : MathClass.Ordinary,
            Right = phantom.Transparent ? inside.Right : MathClass.Ordinary,
        };

        return group;
    }
}
