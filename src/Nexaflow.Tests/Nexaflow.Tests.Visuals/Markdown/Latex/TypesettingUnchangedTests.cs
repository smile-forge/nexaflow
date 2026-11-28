using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Nexaflow.Tests.Features.Fixtures;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Text.Editing;
using Nexaflow.Visuals.Text.Markdown.Latex;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine.Latex;

namespace Nexaflow.Tests.Visuals.Markdown.Latex;

/// <summary>
/// That the typesetting engine still sets things where it used to.
///
/// <para>
/// This replaces something. The engine was a library with 762 approval tests of its own, which caught
/// every accidental change to the shape of what it built; ingesting the engine and not its test project
/// would have left the largest and most intricate part of the maths stack with nothing watching it. The
/// approvals asserted a serialized object graph, which was the right instrument while we were sending
/// changes upstream and is not what matters here.
/// </para>
/// <para>
/// What matters here is where things land. So this hashes the <em>geometry</em>: every piece of the
/// layout and the rectangle it occupies. Any change to a fraction's shift, a
/// script's position, the growth of a delimiter or a single glyph's width moves a hash and this fails
/// with the formula that moved.
/// </para>
/// <para>
/// Geometry rather than pixels on purpose. Rasterising depends on the machine — antialiasing, ClearType,
/// the display — and a golden test that fails on somebody else's laptop is worse than no test. Box
/// positions are arithmetic over font metrics: same input, same numbers, anywhere.
/// </para>
/// <para>
/// <b>When one of these changes.</b> A moved hash is either a bug or an improvement, and only a person
/// can say which. The failure prints the new value; look at the formula, decide, and paste it in.
/// </para>
///
/// Needs an STA thread for WPF's font machinery. It opens no window and takes no focus.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("latex-source-map")]
public class TypesettingUnchangedTests
{
    private const double Scale = 16;

    /// <summary>
    /// The shape of each construct formula's layout, as it has been set since the engine was ingested.
    /// <para>
    /// Rewritten once, when this stopped counting the boxes that hold things and started counting only
    /// the ones that draw something. Every hash moved and no formula did — which is the point of the
    /// change, and the reason the old numbers are not worth keeping beside the new ones.
    /// </para>
    /// <para>
    /// Recorded again when the check was put back after going unrun, by which time every hash had moved with the
    /// leaf rules. Nothing here says which of those formulas moved for a good reason; the corpus sweep is what
    /// holds them against LaTeX's own renderings.
    /// </para>
    /// </summary>
    private static readonly Dictionary<string, string> Settled = new(StringComparer.Ordinal)
    {
        ["fractions and binomials"] = "013DDD0E2CE9C3F5",
        ["roots, bars and boxes"] = "EE52D9AB5FB6ED7E",
        // Moved 2026-08-30. A script on something typed as a big operator is a limit, set over and under
        // the sign rather than beside it. Only an atom that *was* a BigOperatorAtom got that, so \sum did
        // and \mathop{X} did not — and \mathop is how a paper writes an operator of its own.
        //
        // Moved again 2026-10-23, and both moves are TeX's rule 13. An operator's sign is shifted by half its height less
        // its depth, less the axis; it had been shifted by half its height *plus* its depth, which is the same thing only
        // for a glyph with no height. The display \sum, \prod and their family stand 0.1em above the baseline in cmex, so
        // they had been set 0.1em high; \int and \oint have none and did not move.
        ["scripts, primes and big operators"] = "FD5A7089EE5B42CF",
        ["accents and arrows"] = "2A255E3A539DA8D9",
        ["fences and delimiters"] = "C86116062C9363D2",
        ["matrices and environments"] = "27CBEAB5C83474E3",
        // Moved 2026-08-29 with the array work: an array is strutted like the table it is, and no longer
        // spaced by a bare 0.35 of padding, so its rows sit a line apart. And a row taller than its strut
        // keeps at least TeX %s lineskip beneath the one above, which is what stopped `\frac T m` over
        // `\frac 1 3` putting the m and the 1 in the same pixels.
        ["aligned and gathered blocks"] = "083F700A655BC7F3",
        ["stacked and gathered"] = "47339FF03EBE02A1",
        // These three moved 2026-08-29, when the engine's own parser stopped being a fallback and every
        // formula started being set from our reading. All three contain constructs that used to decline
        // — the `\text` family, `\mod`, the overlap commands — so what changed hands is who set them,
        // not what anybody asked for. The other ten did not move at all, which is the useful half of
        // this: the change was confined to what had been falling through.
        //
        // Held against the corpus's own LaTeX renderings across all 238,329 formulas, the same change
        // put the mean ink overlap at 0.7727 where the fallback had it at 0.7733, and took the count
        // that draw nothing at all from 8 to 0.
        // These three moved 2026-08-30. A stretch shown as its own characters now has a thin space at
        // each end, so two of them in a row stop running together into one unreadable word; every family
        // holding one moved with it. And \mod and \genfrac are set rather than shown — both had a reader
        // and nothing that built them, so both had been dead in the app since the old reader stopped
        // drawing, while the test that watched them was asking that same reader.
        // Moved when `\text{…}` stopped being padded with a thin space at each end. That padding was
        // meant for a stretch shown because it could not be read, and reached every text command by
        // sharing the same builder — see LatexBuilder.LettersItem.
        ["text styles and fonts"] = "402805D413B24375",
        // These two moved 2026-08-29 because two things stopped being set as their own characters. `\ `
        // is drawn by the builder and was not in the table the reading asks whether anything can draw it,
        // so it came out red; and characters shown because nothing could read or draw them are now set as
        // text rather than as maths, where a backslash and a brace have no glyph worth the name.
        ["spacing, dots and modular arithmetic"] = "7AE4CF9BC2F64409",
        ["colour, phantoms and overlap"] = "5EBB82F1708AB4AD",
        // Moved 2026-10-23: \mathop{l} is one character typed as an operator, which TeX centres on the axis (rule 13) —
        // the rule mathtools' \vcentcolon is built on.
        ["styles and sizes"] = "D601A05242EB42A9",
        // Moved 2026-08-29, and for the reason this guard exists to make somebody give: \mapsto is now
        // set as TeX sets it. Computer Modern has a \mapstochar — zero width, on the axis, made for
        // exactly this — sitting beside \not in cmsy and never named in our symbol table, so the bar had
        // been faked with a full-height \vert pulled back five mu. Held against the corpus's own LaTeX
        // renderings of the 528 formulas that use it, the change moved 430 closer and 98 further, mean
        // ink overlap 0.6907 → 0.7069.
        ["greek, relations and symbols"] = "F4865C6BBC7481E6",
    };

    [TestMethod]
    public void EveryConstructIsStillSetWhereItWas() => UiThread.Run(() =>
    {
        var moved = new List<string>();

        foreach (var (what, written) in LatexConstructs.Everything)
        {
            var settled = Shape(Formula.Lay(LatexConstructs.Flatten(written), Scale));

            if (!Settled.TryGetValue(what, out var was))
            {
                moved.Add($"[\"{what}\"] = \"{settled}\",   // new");
                continue;
            }

            if (was != settled) moved.Add($"[\"{what}\"] = \"{settled}\",   // was {Short(was)}");
        }

        Assert.AreEqual(0, moved.Count,
            "the typesetting moved. Look at each formula, decide whether it moved for a good reason, "
            + "and paste these in:\n" + string.Join("\n", moved));
    });

    /// <summary>
    /// Where every piece of the layout went, as one string: what each piece is and the rectangle it
    /// occupies.
    /// <para>
    /// Where each piece was <em>named from</em> is deliberately not in here, though it used to be. The
    /// two are different claims and only one of them is this test's: a reading that names a construct
    /// differently has not moved anything on the page, and mixing them made a change of naming read as
    /// "the typesetting moved" — which is the one thing this exists to say. What each piece is named
    /// from is checked by the tests that use it, which is every selection and caret test there is.
    /// </para>
    /// <para>
    /// Nor are the containers, for exactly the same reason and learned the same way. A formula that
    /// starts being built from our own reading rather than the typesetter's keeps groups the parser
    /// collapsed, so it gains boxes that hold things without drawing any — and every one of those moved
    /// this hash while the page stayed pixel-identical. A reading that <em>nests</em> a construct
    /// differently has not moved anything either. So this counts the boxes that draw something, which is
    /// the same line the corpus sweep draws between a picture and a tree.
    /// </para>
    /// </summary>
    private static string Shape(Laid layout)
    {
        var text = new StringBuilder();
        text.Append(Number(layout.Size.Width)).Append('x').Append(Number(layout.Size.Height)).Append('\n');

        foreach (var node in layout.Root.SelfAndDescendants().Where(node => node.Children.Count == 0))
            text.Append(node.Kind).Append(' ')
                .Append(Number(node.Bounds.X)).Append(',').Append(Number(node.Bounds.Y)).Append(' ')
                .Append(Number(node.Bounds.Width)).Append('x').Append(Number(node.Bounds.Height))
                .Append('\n');

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16];
    }

    /// <summary>
    /// To four places. The numbers are arithmetic over font metrics and come out identical run to run,
    /// but a hash has no tolerance at all and the last bit of a double is not worth a red build.
    /// </summary>
    private static string Number(double value) =>
        value.ToString("F4", CultureInfo.InvariantCulture);

    private static string Short(string hash) => hash.Length == 0 ? "nothing recorded" : hash;
}
