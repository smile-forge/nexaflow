using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Json.Models;
using Nexaflow.Features.Json.Services;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Json;

/// <summary>
/// What the JSON page holds that no view needs: an array read as a table (<see cref="JsonTable"/>), where a windowed file's items start
/// (<see cref="JsonOffsetIndex"/>), and the document read, changed and refused (<see cref="JsonFileModel"/>).
/// </summary>
[TestClass]
[TestCategory("Unit")]
public class JsonModelTests
{
    private string _path = string.Empty;

    [TestCleanup]
    public void RemoveTemp() { try { File.Delete(_path); } catch { } }

    private async Task<JsonFileModel> ReadAsync(string content)
    {
        _path = Path.Combine(TestTemp.Root, $"jsonmodel_{Guid.NewGuid():N}.json");
        File.WriteAllText(_path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var file = new JsonFileModel(_path, VirtualFileSystem.Instance, new JsonPathEvaluator());
        await file.LoadAsync(_path, CancellationToken.None);
        return file;
    }

    private static string[] Column(JsonTable table, int column) => [.. table.Rows.Select(r => r.Cells[column])];

    // ── An array as a table ───────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("json-table-mode")]
    public async Task ATable_HasAColumnPerKey_InTheOrderTheKeysFirstAppear()
    {
        var file = await ReadAsync("""[ { "b": 1, "a": "x" }, { "c": [1, 2], "a": "y" }, 7 ]""");

        var table = JsonTable.Of((JsonArrayNodeModel)file.Root!)!;

        CollectionAssert.AreEqual(new[] { "b", "a", "c" }, table.Columns.ToArray());
        CollectionAssert.AreEqual(new[] { "1", "\"x\"", "" }, table.Rows[0].Cells.ToArray(), "a key the item lacks is a blank");
        CollectionAssert.AreEqual(new[] { "", "\"y\"", "[ 2 ]" }, table.Rows[1].Cells.ToArray(), "a nested value by its size");
        CollectionAssert.AreEqual(new[] { "7", "", "" }, table.Rows[2].Cells.ToArray(), "an item that is not an object stands in the first column");
    }

    [TestMethod]
    [CoversNode("json-table-mode")]
    public async Task OnlyAnArrayHoldingAnObjectTables()
    {
        var file = await ReadAsync("""{ "rows": [ { "id": 1 } ], "flat": [ 1, 2 ], "empty": [] }""");
        var root = (JsonObjectNodeModel)file.Root!;

        Assert.IsTrue(JsonTable.CanTable(root.Children.Single(c => c.Key == "rows")));
        Assert.IsFalse(JsonTable.CanTable(root.Children.Single(c => c.Key == "flat")), "no object, no column");
        Assert.IsFalse(JsonTable.CanTable(root.Children.Single(c => c.Key == "empty")));
        Assert.IsFalse(JsonTable.CanTable(root), "an object is not a table");
        Assert.IsNull(JsonTable.Of((JsonArrayNodeModel)root.Children.Single(c => c.Key == "flat")));
    }

    [TestMethod]
    [CoversNode("json-table-mode")]
    public async Task SortingByAColumn_OrdersNumbersByValue_WordsByLetters_BlanksLast_EitherWay()
    {
        var file = await ReadAsync("""
            [ { "n": 10, "w": "pear" }, { "n": 9, "w": "Apple" }, { "w": "fig" }, { "n": 100, "w": "banana" } ]
            """);
        var table = JsonTable.Of((JsonArrayNodeModel)file.Root!)!;

        table.Rows.SortBy("n", ascending: true);
        CollectionAssert.AreEqual(new[] { "9", "10", "100", "" }, Column(table, 0), "9 before 10, as numbers; the blank last");

        table.Rows.SortBy("n", ascending: false);
        CollectionAssert.AreEqual(new[] { "100", "10", "9", "" }, Column(table, 0), "reversed, the blank still last");

        table.Rows.SortBy("w", ascending: true);
        CollectionAssert.AreEqual(new[] { "\"Apple\"", "\"banana\"", "\"fig\"", "\"pear\"" }, Column(table, 1), "words by their letters, case aside");

        table.Rows.SortBy("nope", ascending: true);
        CollectionAssert.AreEqual(new[] { "\"Apple\"", "\"banana\"", "\"fig\"", "\"pear\"" }, Column(table, 1), "a key it has no column for changes nothing");
    }

    [TestMethod]
    [CoversNode("json-table-mode")]
    public async Task SortingKeepsTheArrayAsItWas()
    {
        var file = await ReadAsync("""[ { "n": 2 }, { "n": 1 } ]""");
        var array = (JsonArrayNodeModel)file.Root!;
        var table = JsonTable.Of(array)!;

        table.Rows.SortBy("n", ascending: true);

        Assert.AreEqual("2", ((JsonValueNodeModel)((JsonObjectNodeModel)array.Children[0]).Children[0]).DisplayValue, "the document's order is untouched");
        Assert.AreSame(array.Children[1], table.Rows[0].Node);
        Assert.IsFalse(file.IsModified, "ordering a table is not an edit");
    }

    [TestMethod]
    [CoversNode("json-table-mode")]
    public async Task RestoringTheOwnOrder_PutsTheRowsBackAsTheArrayHasThem()
    {
        var file = await ReadAsync("""[ { "n": 2 }, { "n": 3 }, { "n": 1 } ]""");
        var table = JsonTable.Of((JsonArrayNodeModel)file.Root!)!;

        table.Rows.SortBy("n", ascending: true);
        table.Rows.RestoreOwnOrder();

        CollectionAssert.AreEqual(new[] { "2", "3", "1" }, Column(table, 0));
    }

    // ── Where a windowed file's items start ───────────────────────────────────

    [TestMethod]
    [CoversNode("json-windowing")]
    public void AReadSeeksToTheNearestKnownItem_AtOrBeforeTheOneAskedFor()
    {
        var index = new JsonOffsetIndex();
        index.Record(0, 3);
        index.Record(50, 2_000);
        index.Record(100, 4_100);

        Assert.AreEqual((50, 2_000L), index.Nearest(99), "the batch is read from item 50, so it lands from there");
        Assert.AreEqual((100, 4_100L), index.Nearest(100));
        Assert.AreEqual((0, 3L), index.Nearest(10));
        Assert.AreEqual(4_100L, index.OffsetOf(100, -1));
        Assert.AreEqual(-1L, index.OffsetOf(75, -1), "an item no batch started at is not known");
    }

    [TestMethod]
    [CoversNode("json-windowing")]
    public void WithNothingKnown_WhereAnItemLiesIsEstimatedFromTheAverageItem()
    {
        var index = new JsonOffsetIndex { AverageItemBytes = 40 };

        Assert.IsTrue(index.IsEmpty);
        Assert.AreEqual((0, 400L), index.Nearest(10));
    }

    [TestMethod]
    [CoversNode("json-windowing")]
    public void AnOffsetThatFailedIsRemembered_UntilTheFileIsReadAgain()
    {
        var index = new JsonOffsetIndex();
        index.Record(0, 3);
        index.MarkFailed(900);

        Assert.IsTrue(index.HasFailed(900));
        Assert.IsFalse(index.HasFailed(3));

        index.Clear();
        Assert.IsFalse(index.HasFailed(900));
        Assert.IsTrue(index.IsEmpty);
    }

    // ── The document ──────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("json-edit-save")]
    public async Task TextThatIsNotJson_OrNotTheSameKindOfContainer_IsNotTakenIn()
    {
        var file = await ReadAsync("""{ "obj": { "a": 1 }, "arr": [1] }""");
        var root = (JsonObjectNodeModel)file.Root!;
        var obj  = (JsonObjectNodeModel)root.Children[0];

        Assert.IsFalse(file.CommitRawJson(obj, "{ not json"));
        Assert.IsFalse(file.CommitRawJson(obj, "[1, 2]"), "an object's text must stay an object");
        Assert.AreEqual(1, obj.Children.Count);
        Assert.IsFalse(file.IsModified, "nothing changed, so nothing is dirty");

        Assert.IsTrue(file.CommitRawJson(obj, """{ "a": 1, "b": true }"""));
        Assert.AreEqual(2, obj.Children.Count);
        Assert.IsTrue(file.IsModified);
    }

    [TestMethod]
    [CoversNode("json-edit-save")]
    public async Task MovingAnArrayItem_RenumbersTheArray()
    {
        var file = await ReadAsync("""[ "a", "b", "c" ]""");
        var array = (JsonArrayNodeModel)file.Root!;
        var c = array.Children[2];

        Assert.IsTrue(file.Move(c, array.Children[0], insertBefore: true));

        CollectionAssert.AreEqual(new int?[] { 0, 1, 2 }, array.Children.Select(n => n.Index).ToArray());
        Assert.AreSame(c, array.Children[0]);
    }

    [TestMethod]
    [CoversNode("json-format")]
    public async Task Reformatting_GivesAFreshTree_AndMarksTheDocumentChanged()
    {
        var file = await ReadAsync("""{"a":[1,2],"b":{"c":null}}""");
        var before = file.Root;
        var nodes  = file.NodeCount;

        Assert.IsTrue(file.Reformat());

        Assert.AreNotSame(before, file.Root);
        Assert.AreEqual(nodes, file.NodeCount, "the same nodes, laid out again");
        Assert.IsTrue(file.IsModified);
    }
}
