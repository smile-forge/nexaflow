using Nexaflow.Markdown;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Engine.Code;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Ast;

/// <summary>
/// A node's children (<see cref="ContentList{T}"/>): what a long list is held as — runs shared between a list and the list a change makes of it —
/// is never seen. Whatever is changed, however often, the list holds what a plain list changed the same way holds, read by place, walked and
/// copied out; it stays shallow; two lists one was made from the other are told apart exactly where they differ; and what the runs keep of the
/// pieces they hold — the width they print as, where each begins — is what adding them up one by one says.
/// </summary>
[TestClass]
[CoversNode("markdown-long-reading")]
public class ContentListTests
{
    [TestMethod]
    public void ChangedAnyWayAnyNumberOfTimes_ItHoldsWhatAPlainListChangedTheSameWayHolds()
    {
        var random = new Random(7);
        foreach (var length in new[] { 0, 1, 31, 32, 33, 64, 1000, 5000 })
        {
            var plain = Enumerable.Range(0, length).Select(Item).ToList();
            var list = (ContentList<string>)plain.ToArray();
            var made = length;

            for (var change = 0; change < 600; change++)
            {
                var what = random.Next(4);
                if (what == 0 && plain.Count > 0)
                {
                    var at = random.Next(plain.Count);
                    var value = Item(made++);
                    plain[at] = value;
                    list = list.With(at, value);
                }
                else if (what == 1 && plain.Count > 0)
                {
                    var from = random.Next(plain.Count);
                    var count = random.Next(plain.Count - from + 1);
                    plain = plain.GetRange(from, count);
                    list = list.Slice(from, count);
                    if (plain.Count < 10) (plain, list) = Grown(plain, list, random.Next(2000), ref made);
                }
                else if (what == 2)
                {
                    (plain, list) = Grown(plain, list, random.Next(200), ref made);
                }
                else
                {
                    var at = random.Next(plain.Count + 1);
                    var removed = random.Next(Math.Min(plain.Count - at, 90) + 1);
                    var inserted = Enumerable.Range(0, random.Next(90)).Select(_ => Item(made++)).ToArray();

                    plain.RemoveRange(at, removed);
                    plain.InsertRange(at, inserted);
                    list = list.Spliced(at, removed, inserted);
                }

                AssertHolds(plain, list, $"{length} long, change {change}");
            }
        }
    }

    [TestMethod]
    public void HoweverOftenItIsChanged_ItStaysShallow()
    {
        var random = new Random(11);
        var list = (ContentList<string>)Enumerable.Range(0, 50_000).Select(Item).ToArray();

        for (var change = 0; change < 5000; change++)
        {
            var at = random.Next(list.Count + 1);
            var removed = random.Next(Math.Min(list.Count - at, 40) + 1);
            list = list.Spliced(at, removed, Enumerable.Range(0, random.Next(40)).Select(Item).ToArray());
        }

        // Fifty thousand in runs of thirty-two, thirty-two to a node, stand three high; changed five thousand times they may stand one higher.
        Assert.IsTrue(list.RunHeight <= 4, $"{list.Count} parts stand {list.RunHeight} high");
    }

    [TestMethod]
    public void ALongListChangedInOnePlace_IsToldApartFromWhatItWasThereAlone()
    {
        var random = new Random(3);
        var was = (ContentList<string>)Enumerable.Range(0, 20_000).Select(Item).ToArray();

        for (var trial = 0; trial < 200; trial++)
        {
            var at = random.Next(was.Count);
            var removed = random.Next(Math.Min(was.Count - at, 50) + 1);
            var inserted = Enumerable.Range(0, random.Next(50)).Select(index => Item(100_000 + index)).ToArray();
            var now = was.Spliced(at, removed, inserted);
            var grown = inserted.Length - removed;

            var before = new List<int>();
            now.Differing(was, 0, at, 0, index => { before.Add(index); return true; });
            Assert.AreEqual(0, before.Count, "nothing before the change differs");

            var after = new List<int>();
            now.Differing(was, at + inserted.Length, now.Count - at - inserted.Length, -grown, index => { after.Add(index); return true; });
            Assert.AreEqual(0, after.Count, "nothing after the change differs, standing where it stood less what the change grew by");

            var within = new List<int>();
            now.Differing(was, at, inserted.Length, -grown, index => { within.Add(index); return true; });
            Assert.AreEqual(inserted.Length, within.Count, "what the change put there differs");

            Assert.IsFalse(now.HoldsTheSameAs(was) && (removed > 0 || inserted.Length > 0), "a list changed is not the list it was");
            Assert.IsTrue(now.HoldsTheSameAs(was.Spliced(at, removed, inserted)), "the same change made twice holds the same");
        }
    }

    [TestMethod]
    public void WhatTheRunsKeep_IsWhatAddingThePiecesUpOneByOneSays()
    {
        var random = new Random(5);
        var pieces = new List<ContentNode>();
        var offset = 0;

        for (var at = 0; at < 3000; at++)
        {
            var text = new string('x', random.Next(1, 9));
            var placed = random.Next(10) == 0;
            pieces.Add(placed ? ContentNode.Leaf("word", text, offset: offset + random.Next(3)) : ContentNode.Leaf("word", text));
            offset += text.Length;
        }

        var node = ContentNode.Branch("block", pieces.ToArray());
        Assert.AreEqual(pieces.Sum(piece => piece.Width), node.Width, "the width is the pieces' widths added up");

        var part = ContentPart.Of(node, 40);
        var (stands, shift) = (40, 40 - (node.Offset ?? 0));
        for (var at = 0; at < pieces.Count; at++)
        {
            var piece = pieces[at];
            var expected = piece.Offset is { } begins ? begins + shift : stands;
            Assert.AreEqual(expected, part.ChildSpan(at).Start, $"where piece {at} begins");
            Assert.AreEqual(expected, part.ChildAt(at).Start, $"where piece {at} is placed");
            stands = expected + piece.Width;
        }

        CollectionAssert.AreEqual(Enumerable.Range(0, pieces.Count).Select(at => part.ChildAt(at)).ToList(), part.Children.ToList(),
                                  "the parts made one at a time are the parts made all at once");
    }

    private static (List<string>, ContentList<string>) Grown(List<string> plain, ContentList<string> list, int by, ref int made)
    {
        var more = new string[by];
        for (var at = 0; at < by; at++) more[at] = Item(made++);

        plain.AddRange(more);
        return (plain, list.Concat(more));
    }

    private static void AssertHolds(List<string> plain, ContentList<string> list, string what)
    {
        Assert.AreEqual(plain.Count, list.Count, $"{what}: how many");
        for (var at = 0; at < plain.Count; at++)
            if (!ReferenceEquals(plain[at], list[at])) Assert.Fail($"{what}: part {at} is {list[at]}, not {plain[at]}");

        var walked = new List<string>();
        foreach (var part in list) walked.Add(part);

        CollectionAssert.AreEqual(plain, walked, $"{what}: walked");
        CollectionAssert.AreEqual(plain, list.ToArray(), $"{what}: copied out");
        Assert.IsTrue(list.HoldsTheSameAs(plain.ToArray()), $"{what}: holds the same as a list made of the same parts");
    }

    private static string Item(int at) => $"part {at}";

    [TestMethod]
    public void PlacedFromWhereAChangeReaches_TheChildrenStandWherePlacingEveryOneSays()
    {
        // Lines that are origins naming no place, in a body, beside pieces naming one: long enough to be held as runs.
        var source = string.Concat(Enumerable.Range(0, 700).Select(line => $"let value{line} = {line};\n"));
        var lined = CodeParser.Parse(source, "javascript");
        var mixed = ContentNode.Branch("mixed", [.. Enumerable.Range(0, 300).Select(at => at % 3 == 0
            ? ContentNode.Leaf("named", "abcd", Roles.Body, offset: at * 4)
            : ContentNode.Leaf("follows", "abcd", Roles.Body))], Roles.Body, offset: 0);

        foreach (var tree in new[] { lined, lined.Children[0], mixed })
        {
            var placed = new List<(ContentNode Part, int Start, int Shift)>();
            foreach (var part in tree.PartsPlaced(10, 10)) placed.Add(part);
            var reachings = placed.SelectMany(part => new[] { part.Start, part.Start + part.Part.Width, part.Start + 1 }).Append(int.MaxValue).Distinct();

            foreach (var reaching in reachings)
            {
                var first = placed.FindIndex(part => part.Start + part.Part.Width >= reaching);
                var from = new List<(ContentNode Part, int Start, int Shift, int Index)>();
                foreach (var part in tree.PartsPlacedFrom(10, 10, reaching)) from.Add(part);

                Assert.AreEqual(first < 0 ? 0 : placed.Count - first, from.Count, $"{tree.Kind} from {reaching}: how many are placed");
                for (var at = 0; at < from.Count; at++)
                {
                    var (part, start, shift) = placed[first + at];
                    Assert.AreEqual((first + at, start, shift), (from[at].Index, from[at].Start, from[at].Shift), $"{tree.Kind} from {reaching}: the child at {first + at}");
                    Assert.AreSame(part, from[at].Part);
                }
            }
        }
    }

    [TestMethod]
    public void MovedAlong_IsEveryChildMovedAlongOneByOne_AndWhatNamesNoPlaceIsTheChildItWas()
    {
        var mixed = Enumerable.Range(0, 500).Select(at => at % 7 == 0
            ? ContentNode.Leaf("named", "ab", Roles.Body, offset: at * 2)
            : ContentNode.Leaf("follows", "ab", Roles.Body)).ToArray();
        var children = (ContentList<ContentNode>)mixed;

        foreach (var (from, by) in new[] { (0, 3), (1, -2), (250, 5), (499, 1), (500, 4), (40, 0) })
        {
            var moved = children.MovedAlong(from, by);

            Assert.AreEqual(children.Count, moved.Count);
            for (var at = 0; at < moved.Count; at++)
            {
                var was = mixed[at];
                if (at < from || !was.Moves || by == 0) Assert.AreSame(was, moved[at], $"from {from} by {by}: the child at {at} is the child it was");
                else Assert.AreEqual(was.Offset + by, moved[at].Offset, $"from {from} by {by}: the child at {at} moved along");
            }
        }
    }
}
