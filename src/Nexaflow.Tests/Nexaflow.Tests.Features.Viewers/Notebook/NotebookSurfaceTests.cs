using Nexaflow.IO.Common;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Notebook.FileActions;
using Nexaflow.Features.Notebook.Models;
using Nexaflow.Features.Notebook.ViewModels;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Notebook;

/// <summary>
/// How a parsed notebook reaches the page: what each kind of cell exposes to the template that draws it,
/// when the outline column appears at all and where its lines go, when the page is honest enough to be
/// pinned as AI context, and the file action that opens one.
/// <para>
/// A notebook is read-only, so there is no command surface here — what can go wrong instead is a cell being
/// drawn as the wrong kind, a code cell highlighted with the wrong grammar, an execution label that lies,
/// or the page reporting an empty stub before it has read the file.
/// </para>
/// </summary>
[TestClass]
public class NotebookSurfaceTests
{
    private static readonly IContentPictures NoPictures = Substitute.For<IContentPictures>();

    private static SourceCellViewModel Source(NotebookCell cell, string grammarId) =>
        (SourceCellViewModel)NotebookCellViewModel.For(cell, grammarId, NoPictures);

    private static string WriteNotebook(string json, out string dir)
    {
        dir = Path.Combine(TestTemp.Root, "nexanb_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "book.ipynb");
        File.WriteAllText(path, json);
        return path;
    }

    private const string TwoCells = """
        {
          "metadata": { "kernelspec": { "language": "python" } },
          "cells": [
            { "cell_type": "markdown", "source": ["# Title\n", "Some prose.\n"] },
            { "cell_type": "code", "execution_count": 3, "source": "def go():\n    return 1\n" }
          ]
        }
        """;

    // ── Cells ─────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("notebook-markdown-cell")]
    [CoversNode("notebook-code-cell")]
    public void EachCellExposesOnlyWhatItsOwnTemplateNeeds()
    {
        var doc = NotebookDocument.Parse(TwoCells);
        var cells = doc.Cells.Select(c => NotebookCellViewModel.For(c, doc.GrammarId, NoPictures)).ToList();

        var markdown = cells[0];
        Assert.IsTrue(markdown.IsMarkdown);
        Assert.IsFalse(markdown.IsCode);
        Assert.IsInstanceOfType<MarkdownCellViewModel>(markdown,
            "the cell's type is what picks its template, so prose gets the rendered one and nothing of the code card");

        var code = (SourceCellViewModel)cells[1];
        Assert.IsTrue(code.IsCode);
        Assert.AreEqual("python", code.GrammarId);
        Assert.AreEqual("python", code.WrittenIn, "the surface lays the source out in the kernel's language, which colours it");
        StringAssert.Contains(code.Source, "def go():");
    }

    [TestMethod]
    [CoversNode("notebook-code-cell")]
    public void ARawCellIsShownAsPlainText_WithNoExecutionLabel()
    {
        var doc = NotebookDocument.Parse("""
            { "cells": [ { "cell_type": "raw", "source": "def not_code(): pass" } ] }
            """);

        var raw = Source(doc.Cells[0], doc.GrammarId);

        Assert.IsNull(raw.GrammarId, "raw text is not the kernel's code, so nothing colours it");
        Assert.AreEqual(ContentLanguages.AsTyped, raw.WrittenIn);
        Assert.AreEqual(string.Empty, raw.Label, "it was never run, and never can be");
    }

    [TestMethod]
    [CoversNode("notebook-code-cell")]
    public void TheExecutionLabelSaysWhetherTheCellHasBeenRun()
    {
        var doc = NotebookDocument.Parse(TwoCells);

        Assert.AreEqual("In [3]", Source(doc.Cells[1], doc.GrammarId).Label);

        var unrun = NotebookDocument.Parse("""
            { "cells": [ { "cell_type": "code", "source": "x = 1" } ] }
            """);
        Assert.AreEqual("In [ ]", Source(unrun.Cells[0], unrun.GrammarId).Label,
                        "a never-executed cell must read as blank, not as In [0]");
    }

    [TestMethod]
    [CoversNode("notebook-code-cell")]
    public void ACodeCellShowsItsOutputs_ButNotTheTextAPictureStandsIn()
    {
        var doc = NotebookDocument.Parse("""
            { "cells": [ { "cell_type": "code", "execution_count": 1, "source": "plot()",
                "outputs": [
                  { "output_type": "stream", "name": "stdout", "text": "drawing\n" },
                  { "output_type": "display_data", "data": { "text/plain": "<Figure size 640x480>", "image/png": "iVBORw0KGgo=" } }
                ] } ] }
            """);

        var code = Source(doc.Cells[0], doc.GrammarId);

        Assert.IsTrue(code.HasOutputs);
        CollectionAssert.AreEqual(new[] { NotebookOutputKind.Stream, NotebookOutputKind.Image }, code.Outputs.Select(o => o.Kind).ToArray(),
                                  "the figure is drawn, so its <Figure …> caption would only be noise beside it");
        Assert.AreEqual(3, doc.Cells[0].Outputs.Count, "the caption stays in the notebook for the assistant, which reads text");
    }

    [TestMethod]
    [CoversNode("notebook-markdown-cell")]
    public async Task AMarkdownCellReadsPicturesBesideTheNotebook_AndThoseItCarries()
    {
        var path = WriteNotebook("""
            { "cells": [ { "cell_type": "markdown", "source": "![chart](chart.png) ![pasted](attachment:pasted.png)",
                           "attachments": { "pasted.png": { "image/png": "iVBORw0KGgo=" } } } ] }
            """, out var dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "chart.png"), [1, 2, 3]);
            var vm = new NotebookViewModel(path, Substitute.For<IShellServices>(), VirtualFileSystem.Instance);
            await vm.EnsureLoadedAsync();

            var pictures = ((MarkdownCellViewModel)vm.Cells.Single()).Pictures;

            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, pictures.Named("chart.png"), "a name is read beside the notebook, as a markdown file's are");
            CollectionAssert.AreEqual(Convert.FromBase64String("iVBORw0KGgo="), pictures.Named("attachment:pasted.png"),
                                      "and a picture pasted into the cell comes out of the notebook itself");
            Assert.IsNull(pictures.Named("attachment:missing.png"));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [TestMethod]
    [CoversNode("notebook-cells")]
    public async Task TheFileIsReadOnce_HoweverOftenThePageAsks()
    {
        var path = WriteNotebook(TwoCells, out var dir);
        try
        {
            var vm = new NotebookViewModel(path, Substitute.For<IShellServices>(), VirtualFileSystem.Instance);

            var first = vm.EnsureLoadedAsync();
            Assert.AreSame(first, vm.EnsureLoadedAsync(), "a view shown again, or in another pane, asks again — and is handed the one read");
            await first;
            var cells = vm.Cells;

            await vm.EnsureLoadedAsync();
            Assert.AreSame(cells, vm.Cells, "and the cells it made are kept, with whatever a search marked on them");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ── Outline ───────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("notebook-outline-entries")]
    public async Task TheOutlineColumnIsHidden_WhenTheNotebookDeclaresNothing()
    {
        var path = WriteNotebook("""
            { "cells": [ { "cell_type": "markdown", "source": "just prose" },
                         { "cell_type": "code", "source": "print(1)" } ] }
            """, out var dir);
        try
        {
            var vm = new NotebookViewModel(path, Substitute.For<IShellServices>(), VirtualFileSystem.Instance);
            await vm.EnsureLoadedAsync();

            Assert.IsFalse(vm.HasOutline, "an empty column is worse than no column");
            Assert.AreEqual(0, vm.Outline.Count);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [TestMethod]
    [CoversNode("notebook-outline-entries")]
    [CoversNode("notebook-structure")]
    public async Task TheOutlineListsWhatTheCodeCellsDeclare()
    {
        var path = WriteNotebook(TwoCells, out var dir);
        try
        {
            var vm = new NotebookViewModel(path, Substitute.For<IShellServices>(), VirtualFileSystem.Instance);
            await vm.EnsureLoadedAsync();

            Assert.IsTrue(vm.HasOutline);
            CollectionAssert.AreEqual(new[] { NotebookOutlineLevel.Cell, NotebookOutlineLevel.Declaration },
                                      vm.Outline.Select(e => e.Level).ToArray(), "the cell that declares, then what it declares");
            StringAssert.Contains(vm.Outline[1].Text, "go", "the function the notebook declares");
            Assert.IsTrue(vm.Outline.All(e => e.CellIndex == 1), "every line goes to the code cell, the notebook's second");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [TestMethod]
    [CoversNode("notebook-outline-entries")]
    public async Task AnOutlineLine_GoesToItsCell()
    {
        var path = WriteNotebook(TwoCells, out var dir);
        try
        {
            var vm = new NotebookViewModel(path, Substitute.For<IShellServices>(), VirtualFileSystem.Instance);
            await vm.EnsureLoadedAsync();
            var shown = new List<int>();
            vm.CellShowRequested += shown.Add;

            vm.ShowOutlineEntryCommand.Execute(vm.Outline.Last());

            CollectionAssert.AreEqual(new[] { 1 }, shown, "the page is asked to bring the cell the line names to the top");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ── Readiness ─────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("notebook-ai-context")]
    public async Task ANotebookIsNotPinnableAsContextUntilItHasParsed()
    {
        var path = WriteNotebook(TwoCells, out var dir);
        try
        {
            var vm = new NotebookViewModel(path, Substitute.For<IShellServices>(), VirtualFileSystem.Instance);
            Assert.IsFalse(vm.IsContextReady,
                           "pinned this early it would report the empty python/0/0 stub as if it were the file");

            await vm.EnsureLoadedAsync();

            Assert.IsTrue(vm.IsContextReady);
            StringAssert.Contains(vm.GetContext(), "1 code cell(s), 1 markdown cell(s)");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ── Open action ───────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("notebook-open")]
    public async Task AsNotebook_OpensTheTabOnTheFileItWasInvokedOn()
    {
        var shell = Substitute.For<IShellServices>();
        var opened = new List<Dictionary<string, string>>();
        shell.When(s => s.OpenTab("Notebook", Arg.Any<Dictionary<string, string>>()))
             .Do(ci => opened.Add(ci.Arg<Dictionary<string, string>>()));
        var action = new ShowNotebookAction(shell);

        Assert.IsTrue(await action.PerformActionAsync(@"C:\work\analysis.ipynb"));

        Assert.AreEqual(@"C:\work\analysis.ipynb", opened.Single()["path"]);
        Assert.IsFalse(action.SupportsMultipleFiles, "one notebook per tab — they are long documents");
    }
}
