using Nexaflow.IO.Common;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Json.Models;
using Nexaflow.Features.Json.Services;
using Nexaflow.Features.Json.ViewModels;
using NSubstitute;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Json;

/// <summary>
/// Headless command/state logic behind the JSON toolbar: view-mode toggles (tree/text/table) and their
/// active-state properties, table-mode availability gating, expand/collapse mutation of the flat display
/// list, breadcrumb rebuilding on selection, JSONPath navigation, and format-marks-modified. The seek-by-item
/// windowed loader itself is covered by <see cref="JsonFileLoaderTests"/>; everything here uses a small
/// (fast-path) document so no streaming / UI-dispatcher machinery is exercised.
/// </summary>
[TestClass]
[CoversNode("json-ui")]
public class JsonViewModelTests
{
    private static string WriteTempJson(string content)
    {
        var path = Path.Combine(TestTemp.Root, $"jsonvm_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <summary>Builds a VM over <paramref name="content"/>, loads it synchronously (small-file fast path).</summary>
    private static async Task<(JsonViewModel vm, string path)> LoadVmAsync(string content)
    {
        var path = WriteTempJson(content);
        var vm   = new JsonViewModel(path, VirtualFileSystem.Instance, new JsonPathEvaluator(),
                                     Substitute.For<IShellServices>());
        await vm.LoadAsync(CancellationToken.None);
        return (vm, path);
    }

    // ── Load populates the flat display list ─────────────────────────────────

    [TestMethod]
    public async Task LoadAsync_SmallObject_ExpandsRootIntoDisplayList()
    {
        var (vm, path) = await LoadVmAsync("""{ "a": 1, "b": 2, "c": 3 }""");
        try
        {
            Assert.IsNull(vm.ErrorMessage);
            Assert.IsInstanceOfType(vm.Root, typeof(JsonObjectNodeModel));
            // Root + its 3 depth-1 children are all in the display list after the auto-expand.
            var treeItems = vm.DisplayItems.OfType<JsonTreeDisplayItem>().ToList();
            Assert.AreEqual(4, treeItems.Count);
            Assert.AreEqual(3, treeItems.Count(i => i.Depth == 1));
        }
        finally { File.Delete(path); }
    }

    // ── Expand / collapse ────────────────────────────────────────────────────

    [TestMethod]
    public async Task ToggleExpand_ExpandsThenCollapsesChildNode()
    {
        var (vm, path) = await LoadVmAsync("""{ "outer": { "x": 1, "y": 2 } }""");
        try
        {
            var outer = ((JsonObjectNodeModel)vm.Root!).Children[0];
            Assert.IsTrue(vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node == outer).HasChildren);

            var before = vm.DisplayItems.Count;
            vm.ToggleExpandCommand.Execute(outer);        // expand: x, y appear
            Assert.IsTrue(vm.DisplayItems.Count > before);
            Assert.IsTrue(vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node == outer).IsExpanded);

            vm.ToggleExpandCommand.Execute(outer);        // collapse: back to the original count
            Assert.AreEqual(before, vm.DisplayItems.Count);
            Assert.IsFalse(vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node == outer).IsExpanded);
        }
        finally { File.Delete(path); }
    }

    // ── View-mode toggle state ───────────────────────────────────────────────

    [TestMethod]
    public async Task ViewMode_DefaultsToTree_ForSelectedNode()
    {
        var (vm, path) = await LoadVmAsync("""{ "obj": { "n": 1 } }""");
        try
        {
            var obj = ((JsonObjectNodeModel)vm.Root!).Children[0];
            vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node == obj);

            Assert.IsTrue(vm.IsTreeModeActive);
            Assert.IsFalse(vm.IsTextModeActive);
            Assert.IsFalse(vm.IsTableModeActive);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task SetTextMode_ActivatesTextState_AndInsertsInlineContent()
    {
        var (vm, path) = await LoadVmAsync("""{ "obj": { "n": 1 } }""");
        try
        {
            var obj = ((JsonObjectNodeModel)vm.Root!).Children[0];
            vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node == obj);

            vm.SetTextModeCommand.Execute(null);

            Assert.IsTrue(vm.IsTextModeActive);
            Assert.IsFalse(vm.IsTreeModeActive);
            var inline = vm.DisplayItems.OfType<JsonInlineTextDisplayItem>().SingleOrDefault();
            Assert.IsNotNull(inline);
            Assert.AreEqual(NodeViewMode.Text, inline!.ViewMode);
            Assert.IsFalse(string.IsNullOrEmpty(inline.RawJson));
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task TextMode_ShowsTheNodesJsonAsADocument_UnwrittenUntilSomethingIsWritten()
    {
        var (vm, path) = await LoadVmAsync("""{ "obj": { "n": 1 } }""");
        try
        {
            var obj = ((JsonObjectNodeModel)vm.Root!).Children[0];
            vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node == obj);
            vm.SetTextModeCommand.Execute(null);

            var inline = vm.DisplayItems.OfType<JsonInlineTextDisplayItem>().Single();
            var document = inline.Document;

            Assert.AreEqual(inline.RawJson, document.ToString());
            Assert.IsFalse(document.IsDirty);
            Assert.AreSame(document, inline.Document, "the row keeps its one document, which a recycled editor is given again");
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task SetTextThenSetTreeMode_RemovesInlineContent()
    {
        var (vm, path) = await LoadVmAsync("""{ "obj": { "n": 1 } }""");
        try
        {
            var obj = ((JsonObjectNodeModel)vm.Root!).Children[0];
            vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node == obj);

            vm.SetTextModeCommand.Execute(null);
            Assert.AreEqual(1, vm.DisplayItems.OfType<JsonInlineContentDisplayItem>().Count());

            vm.SetTreeModeCommand.Execute(null);
            Assert.IsFalse(vm.DisplayItems.OfType<JsonInlineContentDisplayItem>().Any());
            Assert.IsTrue(vm.IsTreeModeActive);
        }
        finally { File.Delete(path); }
    }

    // ── Table-mode availability gating ───────────────────────────────────────

    [TestMethod]
    public async Task IsTableModeAvailable_TrueForArrayOfObjects_FalseForScalarArray()
    {
        var (vm, path) = await LoadVmAsync("""{ "rows": [ { "id": 1 }, { "id": 2 } ], "flat": [ 1, 2, 3 ] }""");
        try
        {
            var root = (JsonObjectNodeModel)vm.Root!;
            var rows = root.Children.First(c => c.Key == "rows");
            var flat = root.Children.First(c => c.Key == "flat");

            vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node == rows);
            Assert.IsTrue(vm.IsTableModeAvailable, "array of objects supports table mode");

            vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node == flat);
            Assert.IsFalse(vm.IsTableModeAvailable, "array of scalars has no columns → no table mode");
        }
        finally { File.Delete(path); }
    }

    // ── Breadcrumbs ──────────────────────────────────────────────────────────

    [TestMethod]
    public async Task SelectingNestedNode_RebuildsBreadcrumbChain()
    {
        var (vm, path) = await LoadVmAsync("""{ "outer": { "inner": 5 } }""");
        try
        {
            var outer = ((JsonObjectNodeModel)vm.Root!).Children[0];
            vm.ToggleExpandCommand.Execute(outer);      // reveal "inner"
            var inner = ((JsonObjectNodeModel)outer).Children[0];

            vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node == inner);

            // $ / "outer" / "inner"
            var labels = vm.SelectedNodeBreadcrumbs.Select(b => b.Label).ToList();
            Assert.AreEqual(3, labels.Count);
            Assert.AreEqual("$", labels[0]);
            CollectionAssert.Contains(labels, "\"outer\"");
            CollectionAssert.Contains(labels, "\"inner\"");
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task SelectingNull_ClearsBreadcrumbs()
    {
        var (vm, path) = await LoadVmAsync("""{ "a": 1 }""");
        try
        {
            vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Depth == 1);
            Assert.IsTrue(vm.SelectedNodeBreadcrumbs.Count > 0);

            vm.SelectedDisplayItem = null;
            Assert.AreEqual(0, vm.SelectedNodeBreadcrumbs.Count);
        }
        finally { File.Delete(path); }
    }

    // ── JSONPath navigation ──────────────────────────────────────────────────

    [TestMethod]
    public async Task EvaluateJsonPath_SelectsAndExpandsToMatch()
    {
        var (vm, path) = await LoadVmAsync("""{ "outer": { "target": 99 } }""");
        try
        {
            vm.EvaluateJsonPath("$.outer.target");

            Assert.IsNotNull(vm.SelectedNode);
            Assert.AreEqual("target", vm.SelectedNode!.Key);
            // Ancestor was expanded so the match is visible in the flat list.
            Assert.IsTrue(vm.DisplayItems.OfType<JsonTreeDisplayItem>().Any(i => i.Node == vm.SelectedNode));
        }
        finally { File.Delete(path); }
    }

    // ── Format marks modified ────────────────────────────────────────────────

    [TestMethod]
    public async Task FormatJson_MarksDocumentModified()
    {
        var (vm, path) = await LoadVmAsync("""{"a":1,"b":[1,2]}""");
        try
        {
            Assert.IsFalse(vm.IsModified);
            vm.FormatJsonCommand.Execute(null);
            Assert.IsTrue(vm.IsModified);
            Assert.IsNotNull(vm.Root);
        }
        finally { File.Delete(path); }
    }

    // ── Tables ───────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("json-table-mode")]
    public async Task TableMode_OnANestedArray_OpensItsTableBeneathItsRow()
    {
        var (vm, path) = await LoadVmAsync("""{ "rows": [ { "id": 1, "name": "a" }, { "id": 2 } ] }""");
        try
        {
            var rows = ((JsonObjectNodeModel)vm.Root!).Children[0];
            var row  = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node == rows);
            vm.SelectedDisplayItem = row;

            vm.SetTableModeCommand.Execute(null);

            Assert.IsTrue(vm.IsTableModeActive);
            Assert.IsFalse(vm.IsRootTableShown, "a nested array tables beneath its row, not in the list's place");
            var table = vm.DisplayItems.OfType<JsonInlineTableDisplayItem>().Single();
            Assert.AreEqual(vm.DisplayItems.IndexOf(row) + 1, vm.DisplayItems.IndexOf(table));
            CollectionAssert.AreEqual(new[] { "id", "name" }, table.Columns.ToArray());
            Assert.AreEqual(2, table.Rows.Count);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    [CoversNode("json-table-mode")]
    public async Task TableMode_OnTheRootArray_ShowsTheWholeDocumentAsATable_AndTreeModeBringsTheTreeBack()
    {
        var (vm, path) = await LoadVmAsync("""[ { "id": 1 }, { "id": 2, "tag": "x" }, { "id": 3 } ]""");
        try
        {
            vm.SelectedDisplayItem = vm.DisplayItems[0];
            vm.SetTableModeCommand.Execute(null);

            Assert.IsTrue(vm.IsRootTableShown);
            Assert.IsTrue(vm.IsTableModeActive);
            CollectionAssert.AreEqual(new[] { "id", "tag" }, vm.TableColumns.ToArray());
            Assert.AreEqual(3, vm.RootTable!.Count, "a row per item, the root's own row above them");
            var second = (JsonTableRowDisplayItem)vm.RootTable[1]!;
            CollectionAssert.AreEqual(new[] { "2", "\"x\"" }, second.Cells.ToArray());

            vm.SetTreeModeCommand.Execute(null);

            Assert.IsFalse(vm.IsRootTableShown);
            Assert.IsNull(vm.RootTable);
            Assert.AreEqual(3, vm.DisplayItems.OfType<JsonTreeDisplayItem>().Count(i => i.Depth == 1), "the tree's rows are back");
            Assert.IsFalse(vm.DisplayItems.OfType<JsonTableRowDisplayItem>().Any());
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    [CoversNode("json-table-mode")]
    public async Task TheRootTable_FollowsTheList_AndShowsAnUnreadItemAsNoRowYet()
    {
        var (vm, path) = await LoadVmAsync("""[ { "id": 1 }, { "id": 2 } ]""");
        try
        {
            vm.SelectedDisplayItem = vm.DisplayItems[0];
            vm.SetTableModeCommand.Execute(null);
            var table = vm.RootTable!;
            var heard = new System.Collections.Generic.List<System.Collections.Specialized.NotifyCollectionChangedEventArgs>();
            table.CollectionChanged += (_, e) => heard.Add(e);

            // A placeholder taking an item's place, as a window unloading it does.
            vm.DisplayItems[2] = new JsonVirtualDisplayItem { Depth = 1, RootChildIndex = 1 };

            Assert.AreEqual(1, heard.Count);
            Assert.AreEqual(System.Collections.Specialized.NotifyCollectionChangedAction.Replace, heard[0].Action);
            Assert.AreEqual(1, heard[0].NewStartingIndex, "the list's index, shifted past the root's row");
            Assert.IsNull(table[1], "an item not read yet is no row yet — a grid draws it waiting");
            Assert.AreEqual(0, table.IndexOf(table[0]));
        }
        finally { File.Delete(path); }
    }

    // ── The keyboard ─────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("json-expand-collapse")]
    public async Task RightOpensARow_ThenStepsIntoIt_AndLeftStepsOut_ThenClosesIt()
    {
        var (vm, path) = await LoadVmAsync("""{ "outer": { "x": 1 } }""");
        try
        {
            var outer = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node.Key == "outer");
            vm.SelectedDisplayItem = outer;

            vm.ExpandSelectedCommand.Execute(null);
            Assert.IsTrue(outer.IsExpanded, "Right opens it");
            vm.ExpandSelectedCommand.Execute(null);
            Assert.AreEqual("x", vm.SelectedNode!.Key, "then steps into it");

            vm.CollapseSelectedCommand.Execute(null);
            Assert.AreSame(outer, vm.SelectedDisplayItem, "Left on a closed row steps out to its parent");
            vm.CollapseSelectedCommand.Execute(null);
            Assert.IsFalse(outer.IsExpanded, "then closes it");
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    [CoversNode("json-edit-save")]
    public async Task AltUpAndDown_SwapTheSelectedNodeWithItsSibling_AndKeepItSelected()
    {
        var (vm, path) = await LoadVmAsync("""{ "first": 1, "second": 2, "third": 3 }""");
        try
        {
            var root = (JsonObjectNodeModel)vm.Root!;
            vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node.Key == "second");
            Assert.IsTrue(vm.MoveSelectedUpCommand.CanExecute(null));

            vm.MoveSelectedUpCommand.Execute(null);

            CollectionAssert.AreEqual(new[] { "second", "first", "third" }, root.Children.Select(c => c.Key).ToArray());
            Assert.AreEqual("second", vm.SelectedNode!.Key, "the moved row stays selected where it lands");
            Assert.IsFalse(vm.MoveSelectedUpCommand.CanExecute(null), "first among its siblings, it can go no higher");
            Assert.IsTrue(vm.IsModified);

            vm.MoveSelectedDownCommand.Execute(null);
            CollectionAssert.AreEqual(new[] { "first", "second", "third" }, root.Children.Select(c => c.Key).ToArray());
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    [CoversNode("json-breadcrumb")]
    public async Task EachCrumbButTheLast_IsFollowedByASeparator()
    {
        var (vm, path) = await LoadVmAsync("""{ "a": { "b": 1 } }""");
        try
        {
            var a = ((JsonObjectNodeModel)vm.Root!).Children[0];
            vm.ToggleExpandCommand.Execute(a);
            vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node.Key == "b");

            CollectionAssert.AreEqual(new[] { true, true, false }, vm.SelectedNodeBreadcrumbs.Select(c => c.HasNext).ToArray());
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    [CoversNode("json-windowing")]
    public async Task ReadingTowardTheEndOfAStreamedFile_KeepsEveryRowInFileOrder_AndTheWindowBounded()
    {
        var sb = new System.Text.StringBuilder("[\n");
        for (var i = 0; i < 30000; i++)
            sb.Append($"  {{ \"id\": {i}, \"name\": \"item_{i}\", \"tags\": [\"a\", \"b\"] }}").Append(i < 29999 ? ",\n" : "\n");
        sb.Append("]\n");
        var path = WriteTempJson(sb.ToString());

        // The page chains its reads through the UI thread; here that is a queue turned by hand, as the dispatcher would.
        var queue = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(ci => { queue.Enqueue(ci.Arg<Action>()); return Task.CompletedTask; });
        var vm = new JsonViewModel(path, VirtualFileSystem.Instance, new JsonPathEvaluator(), shell);
        try
        {
            await vm.LoadAsync(CancellationToken.None);
            await vm.Prepopulation;

            var furthest = 0;
            for (var step = 0; step < 300; step++)
            {
                // The view at the end of the list, as End leaves it.
                var count = vm.DisplayItems.Count;
                vm.SetVisibleRange(count - 30, count - 1);
                vm.TriggerVirtualLoads();
                for (var wait = 0; wait < 200 && queue.IsEmpty; wait++) await Task.Delay(5);
                while (queue.TryDequeue(out var next)) next();

                var rows  = vm.DisplayItems.Skip(1).ToList();
                var order = rows.Select(r => r is JsonVirtualDisplayItem v ? v.RootChildIndex : r.Node.Index ?? -1).ToList();
                for (var k = 0; k < order.Count; k++)
                    Assert.AreEqual(k, order[k], $"after {step + 1} read(s), row {k} stands for item {order[k]}: every row keeps its place in the file");

                var held = rows.OfType<JsonTreeDisplayItem>().ToList();
                Assert.IsTrue(held.Count <= 350, $"the window holds {held.Count} items: it lets go of those furthest from the view");
                if (held.Count > 0) furthest = Math.Max(furthest, held.Max(r => r.Node.Index ?? 0));
            }

            Assert.IsTrue(furthest >= 9_970, $"reading went on toward the view, as far as item {furthest}");
            Assert.IsTrue(((JsonArrayNodeModel)vm.Root!).Children.OfType<VirtualJsonNodeModel>().Any(),
                "what was let go and what was never read are still marked unread, so a save is refused");
        }
        finally
        {
            // The last read the loop asked for may still be open on the file: closing the page calls it off, and it lets go once done.
            vm.Dispose();
            await vm.VirtualRead;
            File.Delete(path);
        }
    }

    [TestMethod]
    [CoversNode("json-windowing")]
    public async Task ClosingThePage_CallsOffItsRead_AndStartsNoOther_SoItsFileCanGo()
    {
        var sb = new System.Text.StringBuilder("[\n");
        for (var i = 0; i < 30000; i++)
            sb.Append($"  {{ \"id\": {i}, \"name\": \"item_{i}\" }}").Append(i < 29999 ? ",\n" : "\n");
        sb.Append("]\n");
        var path = WriteTempJson(sb.ToString());

        var queue = new System.Collections.Generic.Queue<Action>();
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(ci => { queue.Enqueue(ci.Arg<Action>()); return Task.CompletedTask; });
        var vm = new JsonViewModel(path, VirtualFileSystem.Instance, new JsonPathEvaluator(), shell);
        await vm.LoadAsync(CancellationToken.None);
        await vm.Prepopulation;

        // A read toward the end of the list, still in flight when the page closes.
        var count = vm.DisplayItems.Count;
        vm.SetVisibleRange(count - 30, count - 1);
        vm.TriggerVirtualLoads();
        var read = vm.VirtualRead;
        vm.Dispose();
        await read;

        File.Delete(path);
        Assert.IsFalse(File.Exists(path), "once its read has settled, the closed page holds the file no longer");

        // What the read had already asked of the UI thread runs after the close, as the dispatcher would run it.
        while (queue.Count > 0) queue.Dequeue()();
        vm.TriggerVirtualLoads();
        Assert.AreSame(read, vm.VirtualRead, "a closed page starts no read of its file");
    }

    [TestMethod]
    [CoversNode("json-edit-save")]
    public async Task AStreamedFilesTopLevelItems_CannotBeReordered_OrRewrittenAsText()
    {
        var sb = new System.Text.StringBuilder("[\n");
        for (var i = 0; i < 30000; i++)
            sb.Append($"  {{ \"id\": {i}, \"name\": \"item_{i}\" }}").Append(i < 29999 ? ",\n" : "\n");
        sb.Append("]\n");
        var path = WriteTempJson(sb.ToString());
        var vm = new JsonViewModel(path, VirtualFileSystem.Instance, new JsonPathEvaluator(), Substitute.For<IShellServices>());
        try
        {
            await vm.LoadAsync(CancellationToken.None);
            await vm.Prepopulation;
            var root  = (JsonArrayNodeModel)vm.Root!;
            var first = root.Children[0];

            vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(r => r.Node == root.Children[1]);
            Assert.IsFalse(vm.MoveSelectedUpCommand.CanExecute(null), "an item's place among unread ones would be a guess");
            vm.MoveNode(root.Children[1], first, insertBefore: true);
            Assert.AreSame(first, root.Children[0], "nothing moved");

            vm.CommitRawJson(root, "[1, 2, 3]");
            Assert.IsTrue(root.Children.Count > 3, "the read part's text is not the whole array, so it does not replace it");
            Assert.IsFalse(vm.IsModified);
        }
        finally
        {
            vm.Dispose();
            File.Delete(path);
        }
    }

    [TestMethod]
    [CoversNode("json-windowing")]
    public async Task APickedPlaceholder_StaysPicked_AsTheItemItStoodFor()
    {
        var sb = new System.Text.StringBuilder("[\n");
        for (var i = 0; i < 30000; i++)
            sb.Append($"  {{ \"id\": {i}, \"name\": \"item_{i}\" }}").Append(i < 29999 ? ",\n" : "\n");
        sb.Append("]\n");
        var path = WriteTempJson(sb.ToString());
        // A read is taken in on the UI thread; here that is a queue turned by hand, as the dispatcher would.
        var queue = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(ci => { queue.Enqueue(ci.Arg<Action>()); return Task.CompletedTask; });
        var vm = new JsonViewModel(path, VirtualFileSystem.Instance, new JsonPathEvaluator(), shell);
        try
        {
            await vm.LoadAsync(CancellationToken.None);
            await vm.Prepopulation;

            // The first placeholder past what was read, picked as a click or End picks one; picking it reads it in.
            vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonVirtualDisplayItem>().First();
            for (var wait = 0; wait < 200 && vm.SelectedDisplayItem is JsonVirtualDisplayItem; wait++)
            {
                await Task.Delay(10);
                while (queue.TryDequeue(out var next)) next();
            }

            Assert.IsInstanceOfType<JsonTreeDisplayItem>(vm.SelectedDisplayItem, "the item it stood for is picked once it arrives");
            Assert.AreEqual(50, vm.SelectedNode!.Index);
        }
        finally
        {
            vm.Dispose();
            File.Delete(path);
        }
    }
}
