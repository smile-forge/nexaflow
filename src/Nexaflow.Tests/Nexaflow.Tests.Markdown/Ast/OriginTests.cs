using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Prose;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Ast;

/// <summary>
/// An origin is where the offsets inside it count from (<see cref="ContentNode.IsOrigin"/>). A reading whose pieces are made origins — some
/// saying where they stand, some following the piece before them — is the same reading: it prints as what was read, every piece is placed
/// where it stood, and restated as counting from its top it is the reading it was made from. Moving an origin moves it alone.
/// </summary>
[TestClass]
[CoversNode("windowed-reading")]
public class OriginTests
{
    [TestMethod]
    public void EverySample_ItsPiecesMadeOrigins_PrintsAndStandsAsItWasRead()
    {
        foreach (var path in TestSampleData.Files("markdown"))
        {
            var source = File.ReadAllText(path);
            var read = MarkdownParser.Parsing()(source).Tree;
            var count = 0;
            var originated = Originated(read, ref count);
            var what = Path.GetFileName(path);

            Assert.IsTrue(count > 0, $"{what}: some piece is made an origin");
            Assert.AreEqual(source, originated.Print(), $"{what}: prints as what was read");
            Assert.IsTrue(originated.Prints(source), $"{what}: says it prints as what was read");

            CollectionAssert.AreEqual(read.Placed().Select(place => place.Start).ToList(), originated.Placed().Select(place => place.Start).ToList(),
                                      $"{what}: every piece is placed where it stood");
            AssertPartsStandAlike(ContentPart.Of(read), ContentPart.Of(originated), what);

            AssertCountedFromTheTop(read.WithoutOrigins(), originated.WithoutOrigins(), what);
        }
    }

    [TestMethod]
    public void AnOriginMovedAlong_IsMovedByItsOwnOffsetAlone()
    {
        var inside = ContentNode.Leaf("word", "inside", offset: 13);
        var origin = ContentNode.Branch("held", [ContentNode.Leaf("mark", "[", offset: 12), inside], offset: 12).AsOrigin();

        var moved = origin.FurtherOn(7);
        Assert.AreEqual(19, moved.Offset);
        Assert.AreSame(origin.Children[0], moved.Children[0], "what is inside counts from the origin, so it is not rebuilt");
        Assert.AreSame(origin.Children[1], moved.Children[1]);
        Assert.AreEqual(1, origin.Children[1].Offset, "what is inside counts from where the origin starts");

        var following = origin.With(origin.Children, null);
        Assert.AreSame(following, following.FurtherOn(7), "an origin saying no offset follows the piece before it, wherever that is");
    }

    [TestMethod]
    public void AnOriginInsideAnOtherIsPlacedFromIt()
    {
        var word = ContentNode.Leaf("word", "deep", offset: 6);
        var inner = ContentNode.Branch("inner", [ContentNode.Leaf("mark", "(", offset: 5), word], offset: 5).AsOrigin();
        var outer = ContentNode.Branch("outer", [ContentNode.Leaf("mark", "--", offset: 3), inner], offset: 3).AsOrigin();
        var tree = ContentNode.Branch("top", [ContentNode.Leaf("lead", "abc", offset: 0), outer], offset: 0);

        Assert.AreEqual("abc--(deep", tree.Print());
        Assert.AreEqual(2, outer.Children[1].Offset, "the inner origin counts from the outer one");
        Assert.AreEqual(1, inner.Children[1].Offset, "and what is inside it from it");
        Assert.AreSame(inner.Children[1], outer.Children[1].Children[1], "made an origin of, the outer one leaves what is inside the inner as it is");

        var placed = ContentPart.Of(tree).SelfAndDescendants().Single(part => ReferenceEquals(part.Node, inner.Children[1]));
        Assert.AreEqual(6, placed.Start);
        Assert.AreEqual(6, tree.Placed().Single(place => ReferenceEquals(place.Node, inner.Children[1])).Start);
    }

    [TestMethod]
    public void AnOriginReadCountingFromItself_IsTheOriginMadeOfOneReadCountingFromTheTop()
    {
        var made = ContentNode.Branch("held", [ContentNode.Leaf("mark", "[", offset: 12), ContentNode.Leaf("word", "inside", offset: 13)], offset: 12).AsOrigin();
        var read = ContentNode.OriginBranch("held", [ContentNode.Leaf("mark", "[", offset: 0), ContentNode.Leaf("word", "inside", offset: 1)], offset: 12);

        Assert.IsTrue(made.Same(read));
    }

    /// <summary>
    /// <paramref name="node"/> with every other piece saying where it stands made an origin — and every third of those, where it follows the
    /// piece before it exactly, saying nothing of where it stands.
    /// </summary>
    private static ContentNode Originated(ContentNode node, ref int count)
    {
        if (node.IsLeaf || node.IsDerived) return node;

        var children = new ContentNode[node.Children.Count];
        var at = node.Offset;
        for (var index = 0; index < children.Length; index++)
        {
            var child = node.Children[index];
            var made = Originated(child, ref count);

            if (made.IsOrigin && made.Offset is { } stood && stood == at && count % 3 == 0) made = made.With(made.Children, null);

            children[index] = made;
            at = child.Offset is { } begins ? begins + child.Width : at + child.Width;
        }

        var whole = node.With(children);
        if (whole.Offset is null || count++ % 2 == 1) return whole;

        return whole.AsOrigin();
    }

    private static void AssertPartsStandAlike(ContentPart read, ContentPart originated, string what)
    {
        Assert.AreEqual(read.Start, originated.Start, $"{what}: {read.Kind} starts where it was read");
        Assert.AreEqual(read.Length, originated.Length, $"{what}: {read.Kind} is as long as it was read");
        Assert.AreEqual(read.Children.Count, originated.Children.Count, what);

        for (var index = 0; index < read.Children.Count; index++) AssertPartsStandAlike(read.Children[index], originated.Children[index], what);
    }

    /// <summary>
    /// Whether <paramref name="restated"/> is <paramref name="read"/> again, counted from its top: no origin in it, and every piece saying
    /// where it stands saying what the reading said — a piece made to follow the one before it still saying nothing.
    /// </summary>
    private static void AssertCountedFromTheTop(ContentNode read, ContentNode restated, string what)
    {
        Assert.IsFalse(restated.IsOrigin, $"{what}: no origin is left");
        Assert.AreEqual(read.Kind, restated.Kind, what);
        if (restated.Offset is { } offset) Assert.AreEqual(read.Offset, offset, $"{what}: {read.Kind} says where it was read");
        Assert.AreEqual(read.Children.Count, restated.Children.Count, what);

        for (var index = 0; index < read.Children.Count; index++) AssertCountedFromTheTop(read.Children[index], restated.Children[index], what);
    }
}
