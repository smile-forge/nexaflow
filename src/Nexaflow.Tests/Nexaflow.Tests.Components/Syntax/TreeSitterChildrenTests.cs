using System.Diagnostics;
using System.Linq;
using System.Text;

using Nexaflow.Tests.Fixtures;

using TreeSitter;

namespace Nexaflow.Tests.Components.Syntax;

/// <summary>
/// A node's children, read in turn, are the ones indexing them gives in the same order — every child and the named ones alone — and are
/// read in one pass however many there are: a file of a hundred thousand comments is a root with a hundred thousand children, and the
/// code map reads them all whenever the file opens.
/// </summary>
[TestClass]
[CoversNode("syntax")]
public class TreeSitterChildrenTests
{
    [TestMethod]
    public void ANodesChildren_ReadInTurn_AreThoseIndexingGives_EveryOneAndTheNamedOnes()
    {
        using var language = new Language("c-sharp");
        using var parser = new Parser(language);
        using var tree = parser.Parse("// first\nnamespace N { class A { int x; } }\n// last\nclass B { }\n")!;
        var root = tree.RootNode;

        CollectionAssert.AreEqual(
            Enumerable.Range(0, root.Children.Count).Select(at => root.Children[at].Type).ToArray(),
            root.Children.Select(child => child.Type).ToArray());
        CollectionAssert.AreEqual(
            Enumerable.Range(0, root.NamedChildren.Count).Select(at => root.NamedChildren[at].Type).ToArray(),
            root.NamedChildren.Select(child => child.Type).ToArray());
        CollectionAssert.AreEqual(new[] { "comment", "namespace_declaration", "comment", "class_declaration" },
            root.NamedChildren.Select(child => child.Type).ToArray());
    }

    [TestMethod]
    public void AHundredThousandChildren_AreReadInOnePass()
    {
        var source = new StringBuilder();
        for (var line = 0; line < 100_000; line++) source.Append("// line ").Append(line).Append('\n');

        using var language = new Language("c-sharp");
        using var parser = new Parser(language);
        using var tree = parser.Parse(source.ToString())!;

        var clock = Stopwatch.StartNew();
        var named = tree.RootNode.NamedChildren.Count(child => child.Type == "comment");
        var every = tree.RootNode.Children.Count();
        clock.Stop();

        Assert.AreEqual(100_000, named);
        Assert.AreEqual(100_000, every);
        // In one pass this is a few milliseconds; read by index, every child walked to from the first, it is minutes.
        Assert.IsTrue(clock.Elapsed.TotalSeconds < 5, $"reading the children took {clock.Elapsed.TotalSeconds:0.0}s");
    }
}
