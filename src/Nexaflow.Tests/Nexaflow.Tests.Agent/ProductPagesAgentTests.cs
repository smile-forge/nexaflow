using System.Text.Json;
using System.Text.Json.Nodes;

using Nexaflow.Features.Common;
using Nexaflow.Features.ProductManager.ViewModels;
using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the integrity page and on the file pane over a product folder, where the Product viewlet is. The product tools
/// both carry are tested with the Graph page's (<see cref="GraphViewerAgentTests"/>); here is what each surface says of itself,
/// and its buttons beside the tools that do the same.
/// </summary>
[TestClass]
[DoNotParallelize]
public class ProductPagesAgentTests
{
    /// <summary>A product whose one code snaplink names a class that is not there.</summary>
    private static string Broken()
    {
        var root  = ProductFixture.Create();
        var store = new ProductStore(root);
        var nodes = store.Load().Nodes;
        nodes["shapes-area"].Snaplinks![0].Class = "Circl";
        store.SaveTree(nodes);
        return root;
    }

    /// <summary>A product whose one code snaplink still finds its class, by a structure path that no longer leads there.</summary>
    /// <param name="ast">The stale path: unless given, one that still names the class, which the scan can suggest the new path for.</param>
    private static string Stale(string ast = "N:Old/T:Circle")
    {
        var root  = ProductFixture.Create();
        var store = new ProductStore(root);
        var nodes = store.Load().Nodes;
        nodes["shapes-area"].Snaplinks![0].Ast = ast;
        store.SaveTree(nodes);
        return root;
    }

    /// <summary>A product where a test declares it covers a node that has no link to it yet.</summary>
    private static string Suggested()
    {
        var root = ProductFixture.Create();
        Directory.CreateDirectory(Path.Combine(root, "tests"));
        File.WriteAllText(Path.Combine(root, "tests", "CircleTests.cs"), "public class CircleTests;\n");
        new ProductStore(root).SaveTestCoverage(new TestCoverageManifest
        {
            Coverage = { ["shapes-area"] = [new TestRef { Assembly = "Demo.Tests", Class = "CircleTests", File = "tests/CircleTests.cs" }] },
        });
        return root;
    }

    private static string Area(string root) => JsonSerializer.Serialize(ProductFixture.Node(root, "shapes-area"));

    private static int Links(string root) => ProductFixture.Node(root, "shapes-area").Snaplinks?.Count ?? 0;

    private static ProductIntegrityViewModel Integrity(OpenedPage page) => (ProductIntegrityViewModel)page.ViewModel;

    private static void OnIntegrity(string root, Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.ProductIntegrity(root), body);

    [TestMethod]
    [AgentCovers("context:ProductIntegrity")]
    [CoversNode("product-ai-context-integrity")]
    public void TheModelIsToldWhichLinksAreBroken()
    {
        var root = Broken();
        OnIntegrity(root, async page =>
        {
            var asked = await page.AskAsync("What is broken?", ModelPlays.Answering("One link."));

            StringAssert.Contains(asked.Instructions(), page.Context.Trim(), "the request holds what the page says of itself, whole");
            StringAssert.Contains(page.Context, root);
            StringAssert.Contains(page.Context, "Broken snaplinks:\n  shapes-area");
            StringAssert.Contains(page.Context, "Circl");
        });

        var clean = ProductFixture.Create();
        OnIntegrity(clean, async page =>
        {
            var asked = await page.AskAsync("What is broken?", ModelPlays.Answering("Nothing."));

            StringAssert.Contains(asked.Instructions(), "every snaplink points at a real target");
            Assert.IsFalse(page.Context.Contains("Broken snaplinks"));
        });
    }

    [TestMethod]
    [CoversNode("product-ai-context-integrity")]
    public void ASuggestion_IsNotToldToTheModelAsABrokenLink()
    {
        var root = ProductFixture.Create();
        new ProductStore(root).SaveTestCoverage(new TestCoverageManifest
        {
            Coverage = { ["shapes-drawing"] = [new TestRef { Assembly = "Demo.Tests", Class = "DrawingTests", File = "tests/DrawingTests.cs" }] },
        });

        OnIntegrity(root, page =>
        {
            StringAssert.Contains(page.Context, "every snaplink points at a real target");
            StringAssert.Contains(page.Context, "Suggestions (nothing is broken by these):\n  shapes-drawing");
            Assert.IsFalse(page.Context.Contains("Broken snaplinks"));
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    [AgentCovers("action:ProductManager/Integrity_Revalidate")]
    [CoversNode("integrity-validate")]
    public void Revalidating_FindsWhatValidateFinds()
    {
        var root = ProductFixture.Create();
        OnIntegrity(root, async page =>
        {
            Assert.AreEqual(0, Integrity(page).IssueCount);
            File.Move(Path.Combine(root, "src", "Shapes.cs"), Path.Combine(root, "src", "Figures.cs"));

            page.Press("Integrity_Revalidate");
            await page.SettleUntilAsync(() => Integrity(page) is { IsScanning: false, IssueCount: 1 }, "the page rescans");
            var answer = await page.AnsweredAsync("product_validate");

            var row = Integrity(page).Issues.Single();
            StringAssert.Contains(answer, row.NodeId);
            StringAssert.Contains(answer, "src/Shapes.cs");
            StringAssert.Contains(page.Context, "shapes-area");
        });
    }

    [TestMethod]
    [AgentCovers("action:ProductManager/Integrity_ApplyFix")]
    [CoversNode("integrity-relink")]
    public void ApplyingAFix_LeavesTheTreeAsSetSnaplinkDoes()
    {
        var byHand = Broken();
        OnIntegrity(byHand, page =>
        {
            var row = (IntegrityIssueItem)Integrity(page).SelectedIssue!;
            row.Class = "Circle";   // as typed into the row's Class box
            page.Press("Integrity_ApplyFix");
            Assert.AreEqual(0, Integrity(page).IssueCount);
            return Task.CompletedTask;
        });

        var byTool = Broken();
        OnIntegrity(byTool, async page =>
        {
            await page.AnsweredAsync("product_set_snaplink", new JsonObject { ["node_id"] = "shapes-area", ["index"] = "0", ["class"] = "Circle" });
            await page.SettleUntilAsync(() => ProductFixture.Node(byTool, "shapes-area").Snaplinks![0].Class == "Circle", "the tree is written");
        });

        Assert.AreEqual(Area(byHand), Area(byTool));
        Assert.AreEqual("Circle", ProductFixture.Node(byTool, "shapes-area").Snaplinks![0].Class);
    }

    [TestMethod]
    [AgentCovers("action:ProductManager/Integrity_RemoveLink")]
    [CoversNode("integrity-relink")]
    public void RemovingALink_LeavesTheTreeAsRemoveNodeSnaplinkDoes()
    {
        var byHand = Broken();
        OnIntegrity(byHand, page =>
        {
            page.Press("Integrity_RemoveLink");
            return Task.CompletedTask;
        });

        var byTool = Broken();
        OnIntegrity(byTool, async page =>
        {
            var run = await page.CalledAsync("product_remove_node_snaplink", new JsonObject { ["node_id"] = "shapes-area", ["match"] = "Circl" });
            run.AssertCalledOnce("product_remove_node_snaplink");
        });

        Assert.AreEqual(0, Links(byHand));
        Assert.AreEqual(0, Links(byTool));
    }

    [TestMethod]
    [AgentCovers("open:viewlet:ProductViewletViewModel")]
    [CoversNode("product-viewlet")]
    public void TheModelIsToldOfTheProductInTheFolder() => AgentTest.OnUi(PageSamples.ProductFolder(), async page =>
    {
        var viewlet = page.Viewlet("ProductViewletViewModel");
        var asked   = await page.AskAsync("What is this folder?", ModelPlays.Answering("A product."));

        StringAssert.Contains(viewlet.GetContext(), "Demo");
        StringAssert.Contains(asked.Instructions(), viewlet.GetContext()!.Trim(), "what the viewlet says of the folder, whole");
    });

    /// <summary>The first tab a gesture on <paramref name="sample"/> opens, in a window of its own: the shell brings forward a tab
    /// it already has rather than opening another.</summary>
    private static Page Opened(PageSample sample, Func<OpenedPage, Task> gesture)
    {
        Page? opened = null;
        UiTurns.OnUi(async () =>
        {
            var (runtime, window) = AgentTest.Windowed();
            using var page = await OpenedPage.OpenAsync(sample, runtime);
            await gesture(page);
            await page.SettleUntilAsync(() => window.Tabs.Count == 1, "a tab is opened");
            opened = window.Tabs[0];
        });
        return opened!;
    }

    /// <summary>A button and the open_page call that does the same: the same kind of page, with the same parameters.</summary>
    private static void OpensAlike(Func<PageSample> sample, string button, string kind, Func<OpenedPage, JsonObject> parameters)
    {
        var byHand = Opened(sample(), page =>
        {
            page.Press(button);
            return Task.CompletedTask;
        });
        var byTool = Opened(sample(), async page =>
        {
            var run = await page.CalledAsync("open_page", new JsonObject { ["page_kind"] = kind, ["params"] = parameters(page) });
            run.AssertCalledOnce("open_page");
        });

        Assert.AreEqual(kind, byHand.PageKind);
        Assert.AreEqual(byHand.PageKind, byTool.PageKind);
        CollectionAssert.AreEquivalent(byHand.PageParams!.ToList(), byTool.PageParams!.ToList());
    }

    [TestMethod]
    [AgentCovers("action:ProductManager/Product_ViewletOpen")]
    [CoversNode("product-viewlet")]
    public void TheViewletsOpen_OpensThePageOpenPageDoes()
    {
        var root = ProductFixture.Create();
        OpensAlike(() => PageSamples.ProductFolder(root), "Product_ViewletOpen", "ProductManager", _ => new JsonObject { ["path"] = root });
    }

    [TestMethod]
    [AgentCovers("action:ProductManager/Integrity_OpenNode")]
    [AgentCovers("action:ProductManager/Integrity_AdvisoryOpenNode")]
    [AgentCovers("action:ProductManager/Integrity_AstOpenNode")]
    [CoversNode("product-ai-context-integrity")]
    [DataRow("Integrity_OpenNode", "broken")]
    [DataRow("Integrity_AdvisoryOpenNode", "suggested")]
    [DataRow("Integrity_AstOpenNode", "stale")]
    public void OpeningTheNode_OpensThePageOpenPageDoes(string button, string problem)
    {
        var root = problem switch { "broken" => Broken(), "suggested" => Suggested(), _ => Stale() };
        OpensAlike(() => PageSamples.ProductIntegrity(root), button, "ProductManager",
                   page => new JsonObject { ["path"] = root, ["node"] = Integrity(page).SelectedIssue!.NodeId });
    }

    [TestMethod]
    [AgentCovers("action:ProductManager/Integrity_OpenTarget")]
    [CoversNode("integrity-relink")]
    public void OpeningTheTarget_OpensTheFileOpenPageDoes()
    {
        var root = Broken();
        OpensAlike(() => PageSamples.ProductIntegrity(root), "Integrity_OpenTarget", "Code",
                   _ => new JsonObject { ["path"] = Path.Combine(root, "src", "Shapes.cs") });
    }

    [TestMethod]
    [AgentCovers("action:ProductManager/Integrity_AddDeclaredLink")]
    [CoversNode("integrity-relink")]
    public void AddingADeclaredLink_LeavesTheTreeAsAddConcernSnaplinkDoes()
    {
        var byHand = Suggested();
        OnIntegrity(byHand, page =>
        {
            page.Press("Integrity_AddDeclaredLink");
            Assert.AreEqual(0, Integrity(page).IssueCount);
            return Task.CompletedTask;
        });

        var byTool = Suggested();
        OnIntegrity(byTool, async page =>
        {
            var run = await page.CalledAsync("product_add_concern_snaplink", new JsonObject
            {
                ["node_id"] = "shapes-area", ["concern"] = "tests", ["type"] = "code", ["target"] = "tests/CircleTests.cs", ["detail"] = "CircleTests",
            });
            run.AssertCalledOnce("product_add_concern_snaplink");
        });

        string[] TestLinks(string root) => [.. ProductFixture.Node(root, "shapes-area").Concerns!.Single(concern => concern.Tag == "tests")
                                                            .Snaplinks!.Select(link => $"{link.Type} {link.Doc} {link.Class}.{link.Method}")];
        CollectionAssert.AreEqual(TestLinks(byHand), TestLinks(byTool));
    }

    [TestMethod]
    [AgentCovers("action:ProductManager/Integrity_RepointAst")]
    [CoversNode("integrity-relink")]
    public void RepointingAStaleAst_LeavesTheTreeAsSetSnaplinkDoes()
    {
        static string? Ast(string root) => ProductFixture.Node(root, "shapes-area").Snaplinks![0].Ast;

        var byHand = Stale();
        OnIntegrity(byHand, page =>
        {
            page.Press("Integrity_RepointAst");
            return Task.CompletedTask;
        });

        var byTool = Stale();
        OnIntegrity(byTool, async page =>
        {
            StringAssert.Contains(page.Context, Ast(byHand)!, "the model is told where the link's structure path now is");
            await page.AnsweredAsync("product_set_snaplink", new JsonObject { ["node_id"] = "shapes-area", ["index"] = "0", ["ast"] = Ast(byHand) });
        });

        Assert.AreNotEqual("N:Old/T:Circle", Ast(byHand));
        Assert.IsNotNull(Ast(byHand));
        Assert.AreEqual(Ast(byHand), Ast(byTool));
    }

    [TestMethod]
    [AgentCovers("action:ProductManager/Integrity_ClearAst")]
    [CoversNode("integrity-relink")]
    public void ClearingAStaleAst_LeavesTheTreeAsSetSnaplinkDoes()
    {
        var byHand = Stale("T:Gone");
        OnIntegrity(byHand, page =>
        {
            page.Press("Integrity_ClearAst");
            return Task.CompletedTask;
        });

        var byTool = Stale("T:Gone");
        OnIntegrity(byTool, async page =>
        {
            StringAssert.Contains(page.Context, "T:Gone", "the model is told which path leads nowhere");
            await page.AnsweredAsync("product_set_snaplink", new JsonObject { ["node_id"] = "shapes-area", ["index"] = "0", ["clear"] = "ast" });
        });

        Assert.IsNull(ProductFixture.Node(byHand, "shapes-area").Snaplinks![0].Ast);
        Assert.IsNull(ProductFixture.Node(byTool, "shapes-area").Snaplinks![0].Ast);
    }
}
