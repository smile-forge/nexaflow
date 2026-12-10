using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Mermaid;
using Nexaflow.Markdown.Mermaid.Flowchart;
using Nexaflow.Markdown.Mermaid.Swimlane;
using Nexaflow.Markdown.Prose;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Markdown.Mermaid;
using Nexaflow.Tests.Markdown.Mermaid.Swimlane;

namespace Nexaflow.Tests.Markdown.Mermaid.Flowchart;

/// <summary>
/// What a flowchart's stages say its lines mean where no one line says it: which subgraph each line is in, what each link joins
/// and is styled with, which names are subgraphs, what each <c>id@{ … }</c> line is about and says, and what styles each node.
/// </summary>
[TestClass]
[CoversNode("flowchart-ast")]
public class FlowchartStagesTests
{
    private static IReadOnlyList<FlowchartJoin> Joins(string source) =>
        [.. FlowchartParserTests.Staged(source).SelfAndDescendants().OfType<FlowchartLinkNode>().SelectMany(link => link.Joins)];

    private static string[] Pairs(string source) => [.. Joins(source).Select(join => $"{join.From}-{join.To}")];

    private static FlowchartMetadataNode Metadata(ContentNode tree, string id) =>
        tree.SelfAndDescendants().OfType<FlowchartMetadataNode>().Single(said => said.Words()?.Text == id);

    /// <summary>What the name first writing an id is styled with, as the stages said on it.</summary>
    private static MermaidStyle Style(ContentNode tree, string id) =>
        tree.SelfAndDescendants().OfType<StyledNode>().Single(name => name.Words()?.Text == id).Style;

    /// <summary>The graph the chart amounts to, which is one derived part of the block.</summary>
    private static ContentNode Graph(string source) =>
        FlowchartParserTests.Staged(source).SelfAndDescendants().Single(node => node.Kind == FlowchartKinds.Graph);

    private static IEnumerable<ContentNode> Nodes(ContentNode graph) =>
        graph.SelfAndDescendants().Where(node => node.Kind == FlowchartKinds.GraphNode);

    private static string[] Ids(ContentNode graph) => [.. Nodes(graph).Select(node => node.Part(Roles.Name)!.Text)];

    private static ContentNode Node(ContentNode graph, string id) =>
        Nodes(graph).Single(node => node.Part(Roles.Name)!.Text == id);

    /// <summary>Every connection, by the names of its two ends.</summary>
    private static string[] Between(ContentNode graph) =>
        [.. graph.SelfAndDescendants()
              .Where(node => node.Kind == FlowchartKinds.GraphLink)
              .Select(link => $"{link.Part(FlowchartRoles.From)!.Text}-{link.Part(FlowchartRoles.To)!.Text}")];

    /// <summary>What a node says, wherever it says it — inside the link it leads by, where it leads anywhere.</summary>
    private static string? Says(ContentNode graph, string id) =>
        Node(graph, id) is var node && node.Children.FirstOrDefault(child => child.Kind == Kinds.Link) is { } link
            ? link.Part(Roles.Body)?.Text
            : node.Part(Roles.Body)?.Text;

    [TestMethod]
    public void ALinkJoinsTheNodesEitherSideOfIt()
    {
        CollectionAssert.AreEqual(new[] { "a-b", "b-c" }, Pairs("flowchart LR\n  a --> b\n  b -.-> c"));
    }

    [TestMethod]
    public void AChainOfLinksCarriesOnFromWhatTheOneBeforeItReached()
    {
        CollectionAssert.AreEqual(new[] { "a-b", "b-c", "c-d" }, Pairs("flowchart LR\n  a --> b --> c --> d"));
    }

    [TestMethod]
    public void AnAmpersandJoinsEveryNodeOnOneSideToEveryNodeOnTheOther()
    {
        CollectionAssert.AreEqual(new[] { "a-c", "a-d", "b-c", "b-d" }, Pairs("flowchart TB\n  a & b --> c & d"));
        Assert.AreEqual(1, FlowchartParserTests.Staged("flowchart TB\n  a & b --> c & d").SelfAndDescendants().OfType<FlowchartLinkNode>().Count(),
                        "one link written, making four joins");
    }

    [TestMethod]
    public void AFanOutCarriesOnAsTheChainsLeftSide()
    {
        CollectionAssert.AreEqual(new[] { "a-b", "a-c", "b-d", "c-d" }, Pairs("flowchart LR\n  a --> b & c --> d"));
    }

    [TestMethod]
    public void ASemicolonStartsWhatFollowsItAfresh()
    {
        CollectionAssert.AreEqual(new[] { "a-b", "c-d" }, Pairs("flowchart LR\n  a --> b;c --> d"));
    }

    [TestMethod]
    public void ALinkWithNothingOnOneSideJoinsNothing_AndSaysSo()
    {
        var tree = FlowchartParserTests.Staged("flowchart LR\n  a -->");

        Assert.AreEqual(0, tree.SelfAndDescendants().OfType<FlowchartLinkNode>().Count());
        Assert.IsTrue(tree.SelfAndDescendants().Any(node => node.Kind == FlowchartKinds.Link && node.Trouble is not null));
    }

    [TestMethod]
    public void ALinkStyleStylesTheJoinsItNumbers_CountedInTheOrderTheyAreWritten()
    {
        var joins = Joins("flowchart LR\n  a --> b\n  b --> c & d\n  linkStyle 0,2 stroke:#f00");

        CollectionAssert.AreEqual(new[] { "#f00", null, "#f00" }, joins.Select(join => join.Style.Stroke).ToArray(),
                                  "each join of b --> c & d is numbered on its own");
    }

    [TestMethod]
    public void ALinkStyleWrittenAboveTheLinksItNumbersStylesThemToo()
    {
        var joins = Joins("flowchart LR\n  linkStyle 1 stroke:#0f0\n  a --> b\n  b --> c");

        Assert.AreEqual("#0f0", joins[1].Style.Stroke);
    }

    [TestMethod]
    public void ALinkStyleSayingDefaultStylesEveryLink_AndOneNumberingItOverThat()
    {
        var joins = Joins("flowchart LR\n  a --> b\n  b --> c\n  linkStyle default stroke:#333\n  linkStyle 1 stroke:#f00");

        CollectionAssert.AreEqual(new[] { "#333", "#f00" }, joins.Select(join => join.Style.Stroke).ToArray());
    }

    [TestMethod]
    public void MetadataSaysHowALinkOfItsOwnIsCurved_WrittenAboveItOrBelow()
    {
        var links = FlowchartParserTests.Staged("flowchart LR\n  e2@{ curve: basis }\n  A e1@--> B\n  B e2@--> C\n  e1@{ curve: linear }")
                                 .SelfAndDescendants().OfType<FlowchartLinkNode>().ToList();

        CollectionAssert.AreEqual(new[] { "linear", "basis" }, links.Select(link => link.Curve).ToArray());
        Assert.IsNull(FlowchartParserTests.Staged("flowchart LR\n  A --> B").SelfAndDescendants().OfType<FlowchartLinkNode>().Single().Curve);
    }

    [TestMethod]
    public void MetadataSaysTheShapeAndTheLabelANodeIsDrawnWith()
    {
        var said = Metadata(FlowchartParserTests.Staged("flowchart TD\n  a\n  a@{ shape: cyl, label: \"The store\" }"), "a");

        Assert.AreEqual(FlowchartSaid.Node, said.About);
        Assert.AreEqual(MermaidShape.Cylinder, said.Shape);
        Assert.AreEqual("The store", said.Label, "its quotes belong to the metadata");
        Assert.AreEqual(MermaidShape.Rectangle, Metadata(FlowchartParserTests.Staged("flowchart TD\n  a@{ shape: nothing }"), "a").Shape,
                        "a shape Mermaid has none by is drawn as a rectangle, and said to be wrong");
    }

    [TestMethod]
    public void MetadataSaysThePictureOrIconANodeIsDrawnAs()
    {
        var tree = FlowchartParserTests.Staged("flowchart TD\n  A@{ icon: \"fa:user\", form: \"square\", pos: \"t\", h: 60 }\n  B@{ img: \"a.png\", w: 40, constraint: \"on\" }\n  C@{ shape: rect }");

        var icon = Metadata(tree, "A").Picture!;
        Assert.AreEqual(("fa:user", "square", true, 60d), (icon.Icon, icon.Form, icon.Above, icon.Height!.Value));

        var image = Metadata(tree, "B").Picture!;
        Assert.IsNull(image.Icon, "a picture names no icon");
        Assert.AreEqual(40, image.Width);
        Assert.IsNull(image.Height);
        Assert.IsTrue(image.Keeps);
        Assert.IsFalse(image.Above, "its label below it where nothing says");

        Assert.IsNull(Metadata(tree, "C").Picture, "and a node naming neither is drawn as its shape");
    }

    [TestMethod]
    public void MetadataIsAboutWhatItNames_WrittenAboveItOrBelow_OrMakesANodeOfNothingWritten()
    {
        var tree = FlowchartParserTests.Staged("flowchart TD\n  a@{ shape: circle }\n  n@{ shape: hex }\n  e1@{ curve: linear }\n  s@{ shape: rect }\n"
                                      + "  a e1@--> b\n  subgraph s\n    b\n  end");

        Assert.AreEqual(FlowchartSaid.Node, Metadata(tree, "a").About, "a node written below it");
        Assert.AreEqual(FlowchartSaid.New, Metadata(tree, "n").About, "nothing written, which it makes a node of");
        Assert.AreEqual(FlowchartSaid.Link, Metadata(tree, "e1").About);
        Assert.AreEqual(FlowchartSaid.Group, Metadata(tree, "s").About, "a subgraph called that, which is the subgraph");
    }

    [TestMethod]
    public void ANodeNamingASubgraphIsThatSubgraph_WrittenAboveItOrBelow()
    {
        var tree = FlowchartParserTests.Staged("flowchart TB\n  one --> two\n  subgraph one\n    a\n  end\n  subgraph two\n    b\n  end\n  two --> c");
        var named = tree.SelfAndDescendants().OfType<GroupReferenceNode>().ToList();

        CollectionAssert.AreEqual(new[] { 0, 1, 1 }, named.Select(reference => reference.Group).ToArray(),
                                  "each by where its subgraph stands among those written");
        Assert.IsFalse(tree.SelfAndDescendants().OfType<GroupReferenceNode>().Any(reference => reference.Words()?.Text is "a" or "b" or "c"));
    }

    [TestMethod]
    public void EachSubgraphHoldsTheLinesWrittenInIt_AndStillPrintsAsWritten()
    {
        const string source = "flowchart TB\n  subgraph one\n    subgraph two\n      a\n    end\n    direction LR\n  end\n  b";
        var tree = FlowchartParserTests.Staged(source);
        var groups = tree.SelfAndDescendants().Where(node => node.Kind == MermaidKinds.Group).ToList();

        Assert.AreEqual(2, groups.Count);
        Assert.IsTrue(groups[0].SelfAndDescendants().Contains(groups[1]), "a subgraph nests in the one it is written in");
        Assert.IsTrue(groups[0].SelfAndDescendants().Any(node => node.Kind == FlowchartKinds.Direction), "and a direction line in the one it lays out");
        Assert.AreEqual(source, tree.Print());
    }

    [TestMethod]
    public void ASubgraphNothingEndsIsSaidToBe()
    {
        var tree = FlowchartParserTests.Staged("flowchart TB\n  subgraph one\n    a");

        Assert.IsTrue(tree.SelfAndDescendants().Any(node => node.Kind == FlowchartKinds.Opens && node.Trouble is not null));
    }

    [TestMethod]
    public void AStyleIsWhatTheClassesAndTheStyleLinesAddUpTo_TheNearestWinning()
    {
        var tree = FlowchartParserTests.Staged("flowchart LR\n  a --> b\n  c:::hot\n  classDef default fill:#eee,stroke:#111\n"
            + "  classDef hot fill:#f00\n  class a hot\n  style a stroke:#00f");

        Assert.AreEqual("#f00", Style(tree, "a").Fill, "the class it is given wins over the default");
        Assert.AreEqual("#00f", Style(tree, "a").Stroke, "and the style line over the class");
        Assert.AreEqual("#eee", Style(tree, "b").Fill, "a node given nothing takes the default");
        Assert.AreEqual("#f00", Style(tree, "c").Fill, "a class given where the node is written counts too");
    }

    [TestMethod]
    public void AClassDefNamingSeveralClassesWritesTheStyleForEveryOneOfThem()
    {
        var tree = FlowchartParserTests.Staged("flowchart LR\n  a --> b\n  classDef one,two fill:#f96\n  class a one\n  class b two");

        Assert.AreEqual("#f96", Style(tree, "a").Fill);
        Assert.AreEqual("#f96", Style(tree, "b").Fill, "both classes the line names take the style");
    }

    [TestMethod]
    public void AStyleIsSaidOnTheNameFirstWritingWhatItStyles_ASubgraphsToo()
    {
        var tree = FlowchartParserTests.Staged("flowchart LR\n  a --> b\n  a --> c\n  subgraph s\n    b\n  end\n  style s fill:#abc\n  style a fill:#123");

        Assert.AreEqual(1, tree.SelfAndDescendants().OfType<StyledNode>().Count(name => name.Words()?.Text == "a"), "once, where a is first written");
        Assert.AreEqual("#abc", Style(tree, "s").Fill);
    }

    [TestMethod]
    public void AChartIsReadAsItsNodesAndTheConnectionsBetweenThem()
    {
        // A graph is not a tree, so the reading of one is a list of each and the connections name their ends.
        var graph = Graph("flowchart LR\n  a[\"A\"] --> b\n  b --> c\n");

        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, Ids(graph), "each node once, in the order first written");
        CollectionAssert.AreEqual(new[] { "a-b", "b-c" }, Between(graph));
    }

    [TestMethod]
    public void ANodeWrittenTwiceIsOneNode_SaidByTheLastWordsALineGivesIt()
    {
        var graph = Graph("flowchart LR\n  a --> b\n  a[\"Start\"] --> c\n");

        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, Ids(graph), "a said twice is a written once and named again");
        CollectionAssert.AreEqual(new[] { "a-b", "a-c" }, Between(graph), "and both connections leave the one node");
        Assert.AreEqual("Start", Says(graph, "a"));
        Assert.AreEqual("b", Says(graph, "b"), "a node given no words is said by what it is called");
    }

    [TestMethod]
    public void MetadataPutsTheNodeItIsAboutInTheChart_AndSaysWhatItIsCalledBy()
    {
        var graph = Graph("flowchart TD\n  a --> b\n  n@{ shape: hex, label: \"Nowhere\" }\n  a@{ label: \"Ay\" }\n");

        CollectionAssert.AreEqual(new[] { "a", "b", "n" }, Ids(graph), "a node nothing else writes is still a node");
        Assert.AreEqual("Nowhere", Says(graph, "n"));
        Assert.AreEqual("Ay", Says(graph, "a"), "and what metadata calls a node is what it is called");
    }

    [TestMethod]
    public void WhereANodeLeadsIsOnTheNode_WrittenAsProseWritesALink()
    {
        var graph = Graph("flowchart LR\n  a[\"A\"] --> b\n  click a href \"https://example.com\" \"Go there\"\n");
        var link = Node(graph, "a").Children.Single(child => child.Kind == Kinds.Link);

        Assert.AreEqual("https://example.com", MarkdownLinks.Goes(link), "found by whoever follows a link, knowing nothing of charts");
        Assert.AreEqual("A", link.Part(Roles.Body)?.Text, "the words shown are inside it, as a link's are");
        Assert.AreEqual("Go there", link.Part(Roles.Tip)?.Text);
        Assert.IsFalse(Node(graph, "b").Children.Any(child => child.Kind == Kinds.Link), "and a node leading nowhere holds none");
    }

    [TestMethod]
    public void TheGraphStandsForNoCharacters_SoTheChartStillPrintsAsWritten()
    {
        const string source = "flowchart LR\n  a[\"A\"] --> b\n  click a href \"https://example.com\"\n";
        var tree = FlowchartParserTests.Staged(source);

        Assert.AreEqual(source, tree.Print());
        Assert.IsTrue(tree.Children.Single(child => child.Kind == FlowchartKinds.Graph).IsDerived);
        Assert.IsFalse(ContentPart.Of(tree).SelfAndDescendants().Any(part => part.Kind == FlowchartKinds.GraphNode && part.Length > 0),
                       "so no offset finds anything in it, and nothing in it can be selected or typed into");
    }

    [TestMethod]
    public void TheFrontMatterIsHungOnTheBlock_ASwimlanesLanesWithItsChart()
    {
        var chart = (FlowchartParserTests.Staged("---\nconfig:\n  flowchart:\n    nodeSpacing: 70\n    rankSpacing: 90\n    curve: linear\n---\nflowchart LR\n  a --> b")
                     as ConfiguredNode<FlowchartConfig>)!.Config;

        Assert.AreEqual(70, chart.NodeSpacing);
        Assert.AreEqual(90, chart.RankSpacing);
        Assert.AreEqual(ConnectorCurve.Straight, chart.Connector, "a linear curve is a straight line");
        Assert.AreEqual(ConnectorCurve.Straight, chart.ConnectorFor("linear"), "and so is a link of its own that asks for one");

        var lanes = (SwimlaneParserTests.Staged("---\nconfig:\n  swimlane:\n    automaticLaneOrdering: true\n  flowchart:\n    nodeSpacing: 40\n---\nswimlane-beta TB\n  subgraph A\n    one\n  end")
                     as ConfiguredNode<SwimlaneConfig>)!.Config;

        Assert.IsTrue(lanes.Ordered);
        Assert.AreEqual(40, lanes.Chart.NodeSpacing, 0.01);
    }

    [TestMethod]
    public void AStyleLineNamingNoNodeMakesIt_AndAClassLineNamingNoneStylesNothing_AsMermaidReadsThem()
    {
        const string Source = "flowchart LR\n  a\n  style nowhere fill:#969\n  class a undefined\n  b@{ wibble: 3 }";
        var graph = Graph(Source);

        CollectionAssert.AreEqual(new[] { "a", "nowhere", "b" }, Ids(graph), "the style line makes the node it names, after a and before the metadata's b");
        Assert.AreEqual("#969", Style(FlowchartParserTests.Staged(Source), "nowhere").Fill, "and styles it");
        Assert.IsFalse(FlowchartParserTests.Staged(Source).SelfAndDescendants().Any(node => node.Trouble is not null),
                       "a class no classDef writes, and a key metadata does not read, are nothing wrong");
    }

    [TestMethod]
    public void AStyleLineNamingASubgraphMakesNoNode()
    {
        var graph = Graph("flowchart LR\n  subgraph one\n    a\n  end\n  style one fill:#969");

        CollectionAssert.AreEqual(new[] { "a" }, Ids(graph));
    }

    [TestMethod]
    public void ALinkAtTheEndOfARowOrTheStartOfTheNextJoinsAcrossIt_AsMermaidsLexerReadsOne()
    {
        CollectionAssert.AreEqual(new[] { "A-B", "C-D", "E-F" }, Pairs("flowchart LR\n  A -->\n    B\n  C\n    --> D\n  E -->|yes|\n    F"));
        CollectionAssert.AreEqual(Array.Empty<string>(), Pairs("flowchart LR\n  subgraph one\n    a\n  end\n  b"), "a keyword's line takes no link");
    }
}
