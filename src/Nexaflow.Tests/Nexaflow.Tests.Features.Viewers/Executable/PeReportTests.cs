using System;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexaflow.Features.Executable.Models;
using Nexaflow.Features.Executable.Services;
using Nexaflow.IO.Pe;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Executable;

/// <summary>
/// What the inspector says about a parsed binary, read off the parse with no view in sight: the cards and their verdicts, the
/// tables' rows and the numbers they sort by, a hex jump for every row that names bytes, the string table, a resource as a file of
/// its own, and the import graph in words.
/// </summary>
[TestClass]
[CoversNode("executable-inspector")]
public sealed class PeReportTests
{
    private static PeImage Read(string path)
    {
        if (!PeFixtures.Exists(path)) Assert.Inconclusive($"{path} is not on this machine.");
        return PeReader.Read(path);
    }

    [TestMethod, TestCategory("Unit")]
    [CoversNode("executable-report")]
    public void The_overview_leads_with_the_version_and_every_located_row_opens_its_own_bytes()
    {
        using var image = Read(PeFixtures.Notepad);
        var report = new PeReport(image, PeFixtures.Notepad);

        var cards = report.OverviewCards();
        Assert.IsTrue(cards.Count >= 5, "version, DOS, COFF, optional header, directories, file");
        Assert.IsTrue(cards[0].Rows.Any(r => r.Value == image.Version.FileVersion), "the version card leads");

        var located = cards.SelectMany(c => c.Rows).Where(r => r.CanJump).ToList();
        Assert.IsTrue(located.Count > 0, "header rows name places in the file");
        Assert.IsTrue(located.All(r => r.Target!.Path == PeFixtures.Notepad && r.Target.Offset >= 0 && r.Target.Offset < image.Length),
            "each opens a range of this file");
        Assert.IsTrue(report.Summary().StartsWith("PE32", StringComparison.Ordinal));
        Assert.IsNotNull(report.Icon(), "notepad's icon reassembles into an .ico for the banner");
    }

    [TestMethod, TestCategory("Unit")]
    [CoversNode("executable-report")]
    public void A_verdict_carries_its_tone_and_an_ordinary_fact_none()
    {
        using var image = Read(PeFixtures.Notepad);
        var hardening = new PeReport(image, PeFixtures.Notepad).AnalysisCards()
                        .Single(c => c.Rows.Any(r => r.Label == "ASLR"));

        var aslr = hardening.Rows.Single(r => r.Label == "ASLR");
        Assert.AreEqual(InspectorTone.None, aslr.Tone, "notepad opts into ASLR, which is nothing to colour");

        var diagnostics = new PeReport(image, PeFixtures.Notepad).Diagnostics();
        Assert.IsTrue(diagnostics.All(d => d.Tone is InspectorTone.None or InspectorTone.Warning or InspectorTone.Danger));
    }

    [TestMethod, TestCategory("Unit")]
    [CoversNode("executable-report")]
    public void An_export_row_sorts_by_its_ordinal_as_a_number()
    {
        using var image = Read(PeFixtures.Kernel32);
        var rows = new PeReport(image, PeFixtures.Kernel32).ExportRows();

        Assert.IsTrue(rows.Count > 1000, "kernel32 exports well over a thousand functions");
        foreach (var (row, entry) in rows.Zip(image.Exports.Entries))
            Assert.AreEqual(entry.Ordinal, row.Position, $"{row.Label} sorts by its ordinal");
        Assert.IsTrue(rows.Where(r => r.Value.StartsWith('→')).All(r => !r.CanJump), "a forwarder names no bytes of this file");
    }

    [TestMethod, TestCategory("Unit")]
    [CoversNode("executable-report")]
    public void The_string_table_keeps_the_whole_of_a_long_run_and_sorts_by_offset()
    {
        using var image = Read(PeFixtures.Notepad);
        var table = PeStringTable.Extract(image, PeFixtures.Notepad, minimum: 5, CancellationToken.None);

        Assert.IsTrue(table.Rows.Count > 0);
        Assert.AreEqual(table.Rows.Count, table.Ascii + table.Utf16, "every run is one encoding or the other");
        Assert.IsTrue(table.Rows.All(r => r.Position is { } offset && r.Value == $"0x{offset:X8}"), "a run sorts by the offset it shows");
        Assert.IsTrue(table.Rows.All(r => r.Label.Length <= PeStringTable.MaxDisplayedCharacters + 1), "a shown run is never longer than the cap");
        Assert.IsTrue(table.Rows.Where(r => r.FullText is not null).All(r => r.FullText!.Length > PeStringTable.MaxDisplayedCharacters),
            "only a shortened run keeps its whole text aside, for Copy");
        Assert.IsTrue(table.Summary.Contains('5'), "the summary says the minimum it swept at");
    }

    [TestMethod, TestCategory("Unit")]
    [CoversNode("executable-report")]
    public void An_icon_group_is_written_out_as_an_ico_named_after_the_binary()
    {
        using var image = Read(PeFixtures.Notepad);
        var types = new PeReport(image, PeFixtures.Notepad).ResourceNodes();

        var group = types.Single(t => t.Label.Contains("GROUP_ICON", StringComparison.OrdinalIgnoreCase));
        var leaf  = group.Descend().First(n => n.CanExtract);
        string type = PeResourceFiles.TypeOf(types, leaf);

        Assert.AreEqual(group.Label, type, "a leaf's type is the root that holds it");
        Assert.AreEqual(".ico", PeResourceFiles.ExtensionFor(type));
        Assert.IsTrue(PeResourceFiles.SuggestedName("notepad.exe", leaf, type).StartsWith("notepad_", StringComparison.Ordinal));

        var bytes = PeResourceFiles.BytesOf(image, (PeResourceNode)leaf.Payload!, type);
        Assert.IsTrue(bytes.Length > 6 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0,
            "the group's images reassembled behind an ICONDIR, not the directory bytes no viewer opens");
    }

    [TestMethod, TestCategory("Unit")]
    [CoversNode("executable-report")]
    public void The_import_graph_in_words_says_the_root_is_the_file_open()
    {
        var root  = new DependencyNode("app.exe", DependencyKind.Resolved, @"C:\app\app.exe") { Walked = true };
        var child = new DependencyNode("lib.dll", DependencyKind.Resolved, @"C:\app\lib.dll") { ImportedFunctions = ["One", "Two"] };
        root.Children.Add(child);
        var graph = new DependencyGraph(root, 2, false, 1);

        Assert.AreSame(child, DependencyRows.Find(graph, "LIB.DLL"), "a module is found by name, as the diagram names it");
        Assert.AreNotEqual(DependencyRows.FunctionsCaption(root, isRoot: true), DependencyRows.FunctionsCaption(root, isRoot: false),
            "the root's empty list is about the graph, not a fact about the file");
        Assert.IsTrue(DependencyRows.FunctionsCaption(child, isRoot: false).Contains('2'), "an edge's list says how many it uses");

        var tree = DependencyRows.Tree(root);
        Assert.AreEqual("+ lib.dll", tree.Children.Single().Label, "an unopened module is marked where the diagram draws a chip");
        Assert.AreSame(child, tree.Children.Single().Payload);
    }
}
