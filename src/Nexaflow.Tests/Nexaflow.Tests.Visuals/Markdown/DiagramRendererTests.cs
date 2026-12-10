using Nexaflow.Visuals.Avalonia.Text.Surface;
using Avalonia;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Markdown.Engine.Mermaid;
using System.Linq;
using Nexaflow.Markdown.Engine.Mermaid.Pie;
using Nexaflow.Markdown.Engine.Mermaid.Sequence;
using Nexaflow.Markdown.Mermaid.Pie;
using Nexaflow.Markdown.Mermaid.Sequence;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// What <see cref="DiagramRenderer"/> hands a block to, and that what comes back is a drawing rather than the
/// source-text fallback. Asserted here directly because the renderer swallows a failure into an error border, so a
/// diagram that stopped routing would otherwise look like one that simply drew nothing.
/// </summary>
[TestClass]
[TestCategory("UI")]
public class DiagramRendererTests
{
    private const string SequenceSrc =
        """
        sequenceDiagram
            Alice->>John: Hello John, how are you?
            John-->>Alice: Great!
            Alice-)John: See you later!
            Alice->>Alice: thinking
        """;

    [TestMethod]
    [CoversNode("sequence-diagram")]
    public void Sequence_DrawsOnTheSharedLayoutTree() => VisualsSession.OnUi(() =>
    {
        var laid = Laying.Lay("mermaid", SequenceSrc, style: AvaloniaStyles.Dark);

        Assert.IsNotNull(laid);
        Assert.IsTrue(laid!.Root.SelfAndDescendants().Any(piece => piece.Kind == SequencePiece.Lifeline));
    });

    [TestMethod]
    [CoversNode("sequence-diagram")]
    public void Sequence_DispatchesThroughDiagramRenderer() => VisualsSession.OnUi(() =>
    {
        Assert.IsNotNull(Alone.Drawn("mermaid", SequenceSrc, AvaloniaStyles.Dark));
    });

    [TestMethod]
    [CoversNode("c4-sequence")]
    public void C4Sequence_DrawsOnTheSharedLayoutTreeToo() => VisualsSession.OnUi(() =>
    {
        const string source = "C4Sequence\nPerson(a, \"A\")\nSystem(b, \"B\")\nRel(a, b, \"Uses\", \"HTTPS\")";
        var laid = Laying.Lay("mermaid", source, style: AvaloniaStyles.Dark);

        Assert.IsNotNull(laid);
        Assert.AreEqual(2, laid!.Root.SelfAndDescendants().Count(piece => piece.Kind == SequencePiece.Lifeline));
        Assert.IsNotNull(Alone.Drawn("mermaid", source, AvaloniaStyles.Dark));
    });

    [TestMethod]
    public void Frontmatter_PieRoutesToChartNotSourceText() => VisualsSession.OnUi(() =>
    {
        // A config front-matter block used to defeat routing → the diagram rendered as raw text.
        const string src = "---\nconfig:\n  pie:\n    textPosition: 0.5\n---\npie title T\n  \"A\" : 1\n  \"B\" : 2\n";
        var content = Alone.Drawn("mermaid", src, AvaloniaStyles.Dark) as NexaTextSurface;

        Assert.IsNotNull(content, "a pie is drawn on the shared layout tree");
        content!.Measure(new Size(700, double.PositiveInfinity));

        Assert.AreEqual(2, content.LaidOut.Root.SelfAndDescendants().Count(piece => piece.Kind == PiePiece.Wedge),
                        "a wedge each, not the source-text fallback");
    });



    // ── Class diagram ──────────────────────────────────────────────────────

    private const string ClassSrc =
        """
        classDiagram
            class Animal {
                +int age
                +isMammal() bool
            }
            class Duck {
                +String beakColor
                +quack()
            }
            Animal <|-- Duck
            Customer "1" --> "*" Ticket : owns
            class Shape {
                <<interface>>
                +draw()
            }
            namespace Geometry {
                class Circle
                class Square
            }
        """;

    [TestMethod]
    public void Class_RendersOnTheSharedTreeNotSourceText() => VisualsSession.OnUi(() =>
    {
        var content = Alone.Drawn("mermaid", ClassSrc, AvaloniaStyles.Dark) as NexaTextSurface;

        Assert.IsNotNull(content, "a class diagram is drawn on the shared layout tree");
        content!.Measure(new Size(900, double.PositiveInfinity));

        Assert.IsTrue(content.LaidOut.Tree.Count > 0, "and it drew something");
        Assert.AreEqual(0, content.LaidOut.Trouble.Count, "with nothing wrong in it");
    });

    // ── Requirement diagram ────────────────────────────────────────────────

    private const string RequirementSrc =
        """
        requirementDiagram
            requirement test_req {
                id: 1
                text: the test text.
                risk: high
                verifymethod: test
            }
            element test_entity {
                type: simulation
            }
            test_entity - satisfies -> test_req
        """;

    [TestMethod]
    public void Requirement_RendersOnTheSharedTreeNotSourceText() => VisualsSession.OnUi(() =>
    {
        var content = Alone.Drawn("mermaid", RequirementSrc, AvaloniaStyles.Dark) as NexaTextSurface;

        Assert.IsNotNull(content, "a requirement diagram is drawn on the shared layout tree");
        content!.Measure(new Size(900, double.PositiveInfinity));

        Assert.IsTrue(content.LaidOut.Tree.Count > 0, "and it drew something");
        Assert.AreEqual(0, content.LaidOut.Trouble.Count, "with nothing wrong in it");
    });

    // ── Sankey ────────────────────────────────────────────────────────────

    private const string SankeySrc =
        """
        sankey

        Coal,Electricity,75
        Gas,Electricity,40
        Electricity,Industry,60
        Electricity,Homes,55
        """;

    // ── ER diagram ────────────────────────────────────────────────────────

    private const string ErSrc =
        """
        erDiagram
            CUSTOMER ||--o{ ORDER : places
            CUSTOMER {
                string name
                string custNumber
            }
            ORDER ||--|{ LINE-ITEM : contains
            CUSTOMER }|..|{ DELIVERY-ADDRESS : uses
        """;

    [TestMethod]
    public void Er_RendersOnTheSharedTreeNotSourceText() => VisualsSession.OnUi(() =>
    {
        var content = Alone.Drawn("mermaid", ErSrc, AvaloniaStyles.Dark) as NexaTextSurface;

        Assert.IsNotNull(content, "an ER diagram is drawn on the shared layout tree");
        content!.Measure(new Size(900, double.PositiveInfinity));

        Assert.IsTrue(content.LaidOut.Tree.Count > 0, "and it drew something");
        Assert.AreEqual(0, content.LaidOut.Trouble.Count, "with nothing wrong in it");
    });

    [TestMethod]
    public void Er_WordCardinalityAndConfig_Render() => VisualsSession.OnUi(() =>
    {
        const string src =
            """
            ---
            config:
              er:
                layoutDirection: LR
                fill: honeydew
            ---
            erDiagram
                CAR 1 to zero or more NAMED-DRIVER : allows
                PERSON many(0) optionally to 0+ NAMED-DRIVER : is
            """;
        Assert.IsNotNull(Alone.Drawn("mermaid", src, AvaloniaStyles.Dark));
    });

    [TestMethod]
    public void Er_EmptyDiagram_RendersWithoutThrowing() => VisualsSession.OnUi(() =>
    {
        Assert.IsNotNull(Alone.Drawn("mermaid", "erDiagram\n", AvaloniaStyles.Dark));
    });

    // ── Architecture diagram ──────────────────────────────────────────────

    private const string ArchitectureSrc =
        """
        architecture-beta
            group api(cloud)[API]
            service db(database)[Database] in api
            service server(server)[Server] in api
            db:R -- L:server
        """;



    // ── Block diagram ─────────────────────────────────────────────────────

    private const string BlockSrc =
        """
        block-beta
          columns 3
          Frontend blockArrowId6<[" "]>(right) Backend
          space:2 down<[" "]>(down)
          Disk left<[" "]>(left) Database[("Database")]

          classDef front fill:#696,stroke:#333;
          classDef back fill:#969,stroke:#333;
          class Frontend front
          class Backend,Database back
        """;
}
