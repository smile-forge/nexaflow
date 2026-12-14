using System.Collections.Generic;
using System.Linq;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Lines;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.PlainText;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Lines;

/// <summary>
/// The lines of content read line by line, grouped: into the blocks its language says belong together, nested as it nests them, and every
/// run of lines no block holds into runs — and, told what a change read again, followed: the lines made put where the lines they replace stood,
/// every group the change did not reach the very group it was.
/// </summary>
[TestClass]
[CoversNode("markdown-long-reading")]
public class LineGroupsTests
{
    [TestMethod]
    public void LinesNoBlockHolds_AreGroupedInRunsOfAtMostThirtyTwo_AndPrintAsWritten()
    {
        var text = Numbered(100);
        var grouped = LineGroups.Grouped(TextParser.Parse(text), []);

        Assert.AreEqual(text, grouped.Print());
        Assert.IsTrue(grouped.Children.All(group => group.Kind == LineKinds.Run && group.IsOrigin), "a stretch's own parts are runs naming no place");
        Assert.AreEqual(4, grouped.Children.Count, "a hundred lines are four runs");
        Assert.IsTrue(grouped.Children.All(run => run.Children.Count <= LineGroups.RunLength));
    }

    [TestMethod]
    public void ABlockHoldsItsLines_AndTheBlocksInsideIt_AndABlockOfOneLineOrReachingPastWhatHoldsItIsNone()
    {
        var text = Numbered(10);

        // 1–8 holds 2–4; 5 is one line; 6–9 reaches past 1–8.
        var grouped = LineGroups.Grouped(TextParser.Parse(text), [(1, 8), (2, 4), (5, 5), (6, 9)]);

        Assert.AreEqual(text, grouped.Print());
        CollectionAssert.AreEqual(new[] { LineKinds.Run, LineKinds.Block, LineKinds.Run }, grouped.Children.Select(group => group.Kind).ToArray());

        var block = grouped.Children[1];
        CollectionAssert.AreEqual(new[] { TextKinds.Line, LineKinds.Block, TextKinds.Line, TextKinds.Line, TextKinds.Line, TextKinds.Line },
                                  block.Children.Select(child => child.Kind).ToArray(), "a few lines a block holds stand in it as they are");
        Assert.AreEqual(3, block.Children[1].Children.Count, "the block inside it holds its three lines");
    }

    [TestMethod]
    public void ALetterTyped_MakesAgainTheRunItIsIn_AndEveryOtherRunIsTheRunItWas()
    {
        var text = Numbered(100);
        var (first, grouped) = Grouped(text, []);

        var at = Start(text, 50);
        var (typed, followed) = Followed(text, first, grouped, at, 0, "x");

        Assert.AreEqual(typed, followed.Tree.Print());
        Assert.AreEqual(grouped.Children.Count, followed.Tree.Children.Count);

        var holding = Holding(grouped, at);
        for (var run = 0; run < grouped.Children.Count; run++)
            if (run == holding) Assert.AreNotSame(grouped.Children[run], followed.Tree.Children[run], "the run typed in is made again");
            else Assert.AreSame(grouped.Children[run], followed.Tree.Children[run], $"run {run} is the very run it was");

        var change = followed.Change!.Children.Single();
        Assert.AreEqual((holding, 1, 1), (change.At, change.Removed, change.Inserted), "what changed of the groups is said");
    }

    [TestMethod]
    public void ALetterTypedInABlock_MakesAgainTheBlock_AndWhatIsOutsideItIsWhatItWas()
    {
        var text = Numbered(10);
        var (first, grouped) = Grouped(text, [(1, 8), (2, 4)]);

        var (typed, followed) = Followed(text, first, grouped, Start(text, 3) + 2, 0, "x");

        Assert.AreEqual(typed, followed.Tree.Print());
        Assert.AreSame(grouped.Children[0], followed.Tree.Children[0]);
        Assert.AreSame(grouped.Children[2], followed.Tree.Children[2]);

        var (was, now) = (grouped.Children[1], followed.Tree.Children[1]);
        Assert.AreEqual(LineKinds.Block, now.Kind);
        Assert.AreNotSame(was.Children[1], now.Children[1], "the block inside it, typed in, is made again");
        Assert.AreSame(was.Children[0], now.Children[0], "a line it holds that was not typed in is the very line it was");
        Assert.AreSame(was.Children[1].Children[0], now.Children[1].Children[0]);
    }

    [TestMethod]
    public void ManyLinesPutIn_AreCutInRunsAgain_AndLinesTakenOutAcrossGroups_LeaveWhatTheyDidNotReach()
    {
        var text = Numbered(200);
        var (first, grouped) = Grouped(text, []);

        // A hundred lines pasted into a run: grown past twice a run's length, it is cut in runs again.
        var pasted = Numbered(100);
        var (typed, followed) = Followed(text, first, grouped, Start(text, 10), 0, pasted);

        Assert.AreEqual(typed, followed.Tree.Print());
        Assert.IsTrue(followed.Tree.Children.All(run => run.Kind == LineKinds.Run && run.Children.Count <= 2 * LineGroups.RunLength));
        Assert.IsTrue(grouped.Children.Skip(1).All(run => followed.Tree.Children.Any(now => ReferenceEquals(now, run))), "every run after the one pasted into is the run it was");

        // Every line from the 40th to the 120th taken out, across several runs — the first run holding the first thirty.
        var again = TextParser.Windowed()(Whole(typed));
        var lines = LineGroups.Grouped(again.Tree, []);
        var (from, to) = (Start(typed, 40), Start(typed, 120));
        var (left, taken) = Followed(typed, again.Tree, lines, from, to - from, string.Empty);

        Assert.AreEqual(left, taken.Tree.Print());
        Assert.AreSame(lines.Children[0], taken.Tree.Children[0], "the run before what was taken out is the run it was");
        Assert.AreSame(lines.Children[^1], taken.Tree.Children[^1], "and the last run too");
    }

    /// <summary><paramref name="count"/> numbered lines, each ending with a line feed.</summary>
    private static string Numbered(int count) => string.Concat(Enumerable.Range(0, count).Select(line => $"line {line}\n"));

    /// <summary>Where the line numbered <paramref name="line"/> of <paramref name="text"/> starts.</summary>
    private static int Start(string text, int line)
    {
        var at = 0;
        for (var each = 0; each < line; each++) at = text.IndexOf('\n', at) + 1;

        return at;
    }

    /// <summary>Which of <paramref name="grouped"/>'s own groups holds the character at <paramref name="at"/>.</summary>
    private static int Holding(ContentNode grouped, int at)
    {
        var start = 0;
        for (var group = 0; group < grouped.Children.Count; group++)
        {
            start += grouped.Children[group].Width;
            if (start > at) return group;
        }

        return grouped.Children.Count - 1;
    }

    private static ContentStretch Whole(string text) => new(ContentDocument.Of(text), 0, text.Length, ends: true, softMaxLength: int.MaxValue);

    /// <summary><paramref name="text"/> read into lines, and those grouped as <paramref name="blocks"/> says.</summary>
    private static (ContentNode Read, ContentNode Grouped) Grouped(string text, IReadOnlyList<(int First, int Last)> blocks)
    {
        var read = TextParser.Windowed()(Whole(text)).Tree;
        return (read, LineGroups.Grouped(read, blocks));
    }

    /// <summary>
    /// <paramref name="text"/>, read as <paramref name="read"/> and grouped as <paramref name="grouped"/>, with the <paramref name="length"/> characters
    /// at <paramref name="at"/> written over with <paramref name="written"/>: read again from what it was read as, and the groups followed.
    /// </summary>
    private static (string Text, StagedTree Followed) Followed(string text, ContentNode read, ContentNode grouped, int at, int length, string written)
    {
        var typed = text[..at] + written + text[(at + length)..];
        var again = TextParser.Windowed()(new ContentStretch(ContentDocument.Of(typed), 0, typed.Length, ends: true, softMaxLength: int.MaxValue)
        {
            ReadBefore = read,
            WrittenSince = (at, at + length, written.Length - length),
        });

        Assert.IsNotNull(again.Change, "read again only where the change reached");
        var followed = LineGroups.Followed(again.Tree, again.Change, read, grouped, static (line, _) => line);
        Assert.IsNotNull(followed, "the groups are followed");

        return (typed, followed.Value);
    }
}
