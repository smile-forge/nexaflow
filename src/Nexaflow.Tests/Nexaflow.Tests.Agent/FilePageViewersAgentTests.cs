using System.ComponentModel;
using System.Text.Json.Nodes;

using Avalonia.Threading;

using Nexaflow.Features.Audio.ViewModels;
using Nexaflow.Features.Common;

using Page = Nexaflow.Features.Common.Page;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// Every viewer's page made as the assistant makes a file's own page — by the feature manager, with nothing drawing it — reads its
/// file and says when it has, as it does in a tab; and every page that holds changes to its file until they are saved keeps a
/// change made through its own tool unsaved, then writes it when asked. A folder's files are worked on through these pages, so
/// this holds for every viewer a double-click opens, or the assistant waits on a page that never reads, or loses what it changed.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("win-file-system-ai-act-file-pages")]
public class FilePageViewersAgentTests
{
    /// <summary>Every page a viewer's file action opens, each over a sample it shows.</summary>
    private static IEnumerable<PageSample> Viewers() =>
    [
        PageSamples.Code(), PageSamples.Text(), PageSamples.Hex(), PageSamples.Json(), PageSamples.Tabular(),
        new PageSample("Logs", new Dictionary<string, string> { ["path"] = TestSampleData.Path("text", "long_lf.txt") }),
        PageSamples.Pdf(), PageSamples.Images(1), PageSamples.Artist(), PageSamples.Svg(), PageSamples.Dicom(), PageSamples.Model3D(),
        PageSamples.Video(), PageSamples.Audio(), PageSamples.Email(), PageSamples.Font(), PageSamples.Hdf5(), PageSamples.Notebook(),
        PageSamples.Executable(), PageSamples.Compressed(), PageSamples.VirtualDisk(), PageSamples.Html(), PageSamples.Writing(),
        PageSamples.RichText(),
    ];

    /// <summary>
    /// The page as a run makes it: by the feature manager, its view-model made and, where it reads only once used, its read started —
    /// then waited on as the run waits on it, for it to say it is ready. A page that never says so fails here, as the run would hang.
    /// </summary>
    private static async Task<Page> MadeWithoutAViewAsync(PageSample sample)
    {
        var runtime = TestRuntimes.Unstarted();
        var page    = runtime.FeatureManager.CreateTab(sample.PageKind, runtime, new Dictionary<string, string>(sample.Params))
                      ?? throw new AssertFailedException($"The feature manager has no page '{sample.PageKind}'.");
        var model   = page.GetOrCreateViewModel()
                      ?? throw new AssertFailedException($"The page '{sample.PageKind}' made no view-model: {page.LoadException?.Message}");
        var readyAtFirst = model.IsContextReady;
        var announced    = false;
        if (model is INotifyPropertyChanged observable) observable.PropertyChanged += (_, _) => announced |= model.IsContextReady;
        if (model is ILoadsWhenUsed used) _ = used.EnsureLoadedAsync();

        for (var waited = 0; waited < 600 && !model.IsContextReady; waited++)
        {
            await Task.Delay(50);
            Dispatcher.UIThread.RunJobs();
        }
        if (model.IsContextReady && (readyAtFirst || announced)) return page;

        page.RaiseClosed();
        throw new AssertFailedException(model.IsContextReady
            ? $"The page '{sample.PageKind}' made without a view became ready without saying so: the assistant would wait on it for ever."
            : $"The page '{sample.PageKind}' made without a view did not say it had read its file thirty seconds on.");
    }

    [TestMethod]
    public void EveryViewersPage_MadeWithoutAView_ReadsItsFile_AndSaysWhenItHas() => UiTurns.OnUi(async () =>
    {
        var failures = new List<string>();
        foreach (var sample in Viewers())
        {
            try
            {
                var page = await MadeWithoutAViewAsync(sample);
                if (page.IsDrawn) failures.Add($"The page '{sample.PageKind}' says it is drawn, with no view made.");
                page.RaiseClosed();
            }
            catch (AssertFailedException e) { failures.Add(e.Message); }
        }

        Assert.AreEqual(0, failures.Count, "\n" + string.Join("\n", failures));
    });

    [TestMethod]
    [DataRow("Code", "cat.cs", "class Cat { }\n", "replace_all", """{"find":"Cat","replace":"Dog"}""")]
    [DataRow("Text", "cat.txt", "The cat sat.\n", "replace_all", """{"find":"cat","replace":"dog"}""")]
    [DataRow("Hex", "cat.bin", "CAT!", "overwrite_bytes", """{"offset":"0","bytes":"44 4F 47"}""")]
    [DataRow("Json", "cat.json", """{"cat":{"sat":true}}""", "format_json", "{}")]
    [CoversNode("win-file-system-ai-act-save-edits")]
    public void AnEditorsChange_MadeWithoutAView_IsHeldUnsaved_UntilItIsSaved(string kind, string name, string content, string tool, string arguments)
        => UiTurns.OnUi(async () =>
        {
            var path = Path.Combine(TestTemp.CreateSubdirectory("agent-edited-").FullName, name);
            File.WriteAllText(path, content);
            await ChangedThenSavedAsync(new PageSample(kind, new Dictionary<string, string> { ["path"] = path }), path, tool, arguments);
        });

    [TestMethod]
    [CoversNode("win-file-system-ai-act-save-edits")]
    public void APdfsChange_MadeWithoutAView_IsHeldUnsaved_UntilItIsSaved() => UiTurns.OnUi(async () =>
    {
        var sample = PageSamples.Pdf().OnACopy();
        await ChangedThenSavedAsync(sample, sample.Params["path"], "pdf_set_margins", """{"top":35}""");
    });

    [TestMethod]
    [CoversNode("win-file-system-ai-act-save-edits")]
    public void ATracksTags_ChangedWithoutAView_AreHeldUnsaved_UntilTheyAreSaved() => UiTurns.OnUi(async () =>
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("agent-tags-").FullName, "tone.wav");
        File.Copy(TestSampleData.Path("audio", "tone_mono.wav"), path);
        var before = File.ReadAllBytes(path);
        var page   = await MadeWithoutAViewAsync(new PageSample("Audio", new Dictionary<string, string> { ["paths"] = path }));
        try
        {
            var player = (AudioViewModel)page.ViewModel!;
            player.TagEditor!.Title = "A tone";

            Assert.IsTrue(player.HoldsUnsavedEdits, "the tag is held, unsaved");
            CollectionAssert.AreEqual(before, File.ReadAllBytes(path), "unsaved, the file is as it was");
            Assert.IsTrue(await player.SaveEditsAsync(CancellationToken.None));
            Assert.IsFalse(player.HoldsUnsavedEdits);
            CollectionAssert.AreNotEqual(before, File.ReadAllBytes(path), "the tag is in the file");
        }
        finally { page.RaiseClosed(); }
    });

    /// <summary>The page's own tool changes it; the change is held, the file untouched, until the page is asked to save.</summary>
    private static async Task ChangedThenSavedAsync(PageSample sample, string path, string tool, string arguments)
    {
        var before = File.ReadAllBytes(path);
        var page   = await MadeWithoutAViewAsync(sample);
        try
        {
            var model  = page.ViewModel!;
            var result = await model.GetClientTools().Single(t => t.Name == tool).InvokeAsync(JsonNode.Parse(arguments)!.AsObject(), CancellationToken.None);
            if (result.HandedOff is { } work) result = await work.Finish(CancellationToken.None);
            Assert.IsFalse(result.IsError, $"{sample.PageKind}'s {tool}: {result.ModelText}");

            var edited = (IEditedPage)model;
            Assert.IsTrue(edited.HoldsUnsavedEdits, $"{sample.PageKind}: the change is held, unsaved");
            CollectionAssert.AreEqual(before, File.ReadAllBytes(path), $"{sample.PageKind}: unsaved, the file is as it was");

            Assert.IsTrue(await edited.SaveEditsAsync(CancellationToken.None), $"{sample.PageKind}: saved");
            Assert.IsFalse(edited.HoldsUnsavedEdits);
            CollectionAssert.AreNotEqual(before, File.ReadAllBytes(path), $"{sample.PageKind}: the change is in the file");
        }
        finally { page.RaiseClosed(); }
    }
}
