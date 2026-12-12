using Nexaflow.Services.Initiatives.Graph;
using Nexaflow.Services.Initiatives.Graph.Model;
using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// A small product folder of the test's own, for the pages that read and edit one: four classes of source, a guide, a product
/// tree over them and the knowledge graph built of both, as the app keeps them under <c>.product</c>. Each call makes a new one.
/// </summary>
internal static class ProductFixture
{
    public const string Source = """
        namespace Demo;

        public class Shape
        {
            public virtual double Area() => 0;
        }

        public class Circle : Shape
        {
            public double Radius;
            public override double Area() => 3.14159 * Radius * Radius;
        }

        public class Painter
        {
            public double Draw()
            {
                var circle = new Circle { Radius = 2 };
                return circle.Area();
            }
        }

        public class Forgotten
        {
        }
        """;

    /// <summary>The folder of a new product: its root, holding <c>src/Shapes.cs</c>, <c>docs/guide.md</c> and <c>.product</c>.</summary>
    public static string Create()
    {
        var root = TestTemp.CreateSubdirectory("product-").FullName;
        Directory.CreateDirectory(Path.Combine(root, "src"));
        Directory.CreateDirectory(Path.Combine(root, "docs"));
        File.WriteAllText(Path.Combine(root, "src", "Shapes.cs"), Source);
        File.WriteAllText(Path.Combine(root, "docs", "guide.md"), "# Guide\n\n## Shapes\n\nHow a shape is measured.\n");

        var store = new ProductStore(root);
        store.Initialize("Demo");
        store.SaveTree(Tree());
        store.SaveSnapshot(GraphBuilder.BuildSnapshot(store.Load(), root, new GraphBuildOptions(), cache: null));
        return root;
    }

    /// <summary>The graph file of the product at <paramref name="root"/>, which is what the graph page opens.</summary>
    public static string GraphFile(string root) => new ProductStore(root).GraphFilePath;

    public static ProductNode Node(string root, string id) => new ProductStore(root).Load().Nodes[id];

    public static bool Has(string root, string id) => new ProductStore(root).Load().Nodes.ContainsKey(id);

    private static Dictionary<string, ProductNode> Tree() => new()
    {
        ["demo"] = new() { Title = "Demo", Children = ["shapes"] },
        ["shapes"] = new() { Title = "Shapes", Parent = "demo", Children = ["shapes-area", "shapes-drawing"], Description = "What can be measured and drawn." },
        ["shapes-area"] = new()
        {
            Title = "Area", Parent = "shapes", Description = "How much a shape covers.",
            Snaplinks = [new() { Type = "code", Doc = "src/Shapes.cs", Class = "Circle" }],
            Concerns = [new() { Tag = "tests" }],
        },
        ["shapes-drawing"] = new() { Title = "Drawing", Parent = "shapes", Status = Status.Faulted, Note = "Draws nothing." },
    };
}
