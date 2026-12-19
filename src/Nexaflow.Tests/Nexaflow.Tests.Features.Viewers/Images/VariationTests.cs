using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Features.Compressed.Handlers;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.CuttingOut;
using Nexaflow.Features.Images.Editing.Erasing;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Restoring;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;

using NSubstitute;
using SkiaSharp;
using static Nexaflow.Tests.Features.Images.EditingFixtures;
using Nexaflow.Features.Images;
using Nexaflow.Interaction;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// Variations: one ask drawing several pictures to choose from. On a canvas, the one selected shown where it would lie without
/// being laid, Keep laying only it, Keep all laying every one as a group with only the chosen showing, in one step, Discard laying
/// none, More drawing another batch from new seeds into the same strip, and saving or closing the canvas keeping the one chosen;
/// for a folder, the one selected shown as the page's picture and Keep saving it there under the name given.
/// <para>
/// The image model here is a stand-in drawing up to four pictures at once, each landing when the test says, with the file it names.
/// </para>
/// </summary>
[TestClass]
public class VariationTests
{
    private static readonly SKColor Ground = new(100, 150, 200);

    private string _dir = "";
    private ViewerUiThread _ui = null!;
    private ImageEditingServices _services = null!;
    private readonly List<(PictureAsked Asked, TaskCompletionSource<string?>[] Pictures)> _jobs = [];
    private int _stops;

    [TestInitialize]
    public void Make()
    {
        _dir = TestTemp.CreateSubdirectory("nexaflow-variations-").FullName;
        _ui = new ViewerUiThread();
        var vfs = new VirtualFileSystem();
        vfs.RegisterHandler(new ZipArchiveHandler());
        _services = new ImageEditingServices(vfs, new ImageRecipeStore(TimeSpan.FromHours(1)),
                                             new RestoredPictures(Path.Combine(_dir, "restored"), RestoredPictures.DefaultBudget),
                                             new CutOutMasks(Path.Combine(_dir, "cutouts"), CutOutMasks.DefaultBudget),
                                             new ErasedPictures(Path.Combine(_dir, "erased"), ErasedPictures.DefaultBudget));
    }

    [TestCleanup]
    public void Clean()
    {
        _ui.Dispose();
        _services.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => _ui.Run(call.Arg<Action>()));
        return shell;
    }

    /// <summary>A workspace drawing up to four pictures at once from a seed, each held until the test lands it.</summary>
    private IAIService Ai()
    {
        var ai = Substitute.For<IAIService>();
        ai.MakesPictures.Returns(new PictureMaking(new PictureChoices(["1:1"]) { Seeds = true, MaxPictures = 4 }, null));
        ai.StatusOf(Arg.Any<AiAbility>()).Returns(new AiAbilityStatus(AiAbilityState.Ready));
        ai.MakePicture(Arg.Any<PictureAsked>()).Returns(call => Job(call.Arg<PictureAsked>()));
        return ai;
    }

    private PictureJob Job(PictureAsked asked)
    {
        var pictures = Enumerable.Range(0, asked.Count).Select(_ => new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        _jobs.Add((asked, pictures));
        return new PictureJob([.. pictures.Select(p => p.Task)], () =>
        {
            _stops++;
            foreach (var picture in pictures) picture.TrySetResult(null);
        });
    }

    private ArtistViewModel Artist(string? path) => _ui.Invoke(() => new ArtistViewModel(path, Shell(), _services, ai: Ai(), config: new ImagesConfig())
    {
        MakeDraft = (path, folder) => new DraftSaving(path, folder, (_, _, _) => Task.FromResult<string?>(null), _ => { }, (_, _) => Task.CompletedTask),
    });

    /// <summary>A 40 × 36 canvas of one layer, asked for <paramref name="count"/> layers of clouds from seed 7.</summary>
    private (ArtistViewModel Vm, VariationStrip Strip) Batch(int count)
    {
        var path = Path.Combine(_dir, "canvas.ora");
        _services.WriteLayeredAsync(LayeredPicture.Blank(40, 36, LayerBackground.Transparent, "Layer 1"), path).GetAwaiter().GetResult();
        var vm = Artist(path);
        Until(() => vm.CurrentDocument is not null);
        OnUi(() =>
        {
            vm.Pictures.AskForLayerCommand.Execute(null);
            vm.Pictures.Options!.Prompt = "clouds";
            vm.Pictures.Options.Seed = "7";
            vm.Pictures.Options.HowMany.Chosen = count;
            vm.Pictures.GenerateLayerCommand.Execute(null);
        });
        return (vm, _ui.Invoke(() => vm.Pictures.Pending.Single()));
    }

    private string Png(string name, SKColor colour)
    {
        var path = Path.Combine(_dir, name);
        using var bitmap = Flat(40, 36, colour);
        File.WriteAllBytes(path, EncodePng(bitmap));
        return path;
    }

    private void Land(int job, int index, string? path) => _jobs[job].Pictures[index].SetResult(path);

    private LayeredPicture Picture(ArtistViewModel vm) => _ui.Invoke(() => vm.CurrentDocument!.Picture);

    private string? Previewed(ArtistViewModel vm) => _ui.Invoke(() => vm.CurrentDocument!.Preview?.Layer.Source.Path);

    private void OnUi(Action action) => _ui.Run(action).GetAwaiter().GetResult();

    private void Until(Func<bool> done)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(10) && !_ui.Invoke(done)) Thread.Sleep(10);
    }

    [TestMethod]
    [CoversNode("images-variations")]
    public void ABatchOnACanvas_ShowsTheOneSelectedWhereItWouldLie_AndKeepLaysOnlyIt()
    {
        var (vm, strip) = Batch(3);
        Assert.AreEqual(3, _jobs.Single().Asked.Count, "one ask for every picture");
        Assert.IsTrue(_ui.Invoke(() => strip.IsBatch));
        Assert.AreEqual(3, _ui.Invoke(() => strip.Variations.Count), "a placeholder for each while it is drawn");

        var first = Png("first.png", SKColors.Red);
        Land(0, 0, first);
        Until(() => Previewed(vm) == first);
        Assert.AreEqual(first, Previewed(vm), "the first to land is selected and shown");
        Assert.AreEqual(1, Picture(vm).Layers.Length, "shown, not laid");
        Assert.IsTrue(_ui.Invoke(() => vm.HoldsUnsavedEdits), "a choice waiting is a change not kept");

        var second = Png("second.png", SKColors.Green);
        Land(0, 1, second);
        Land(0, 2, null);
        Until(() => strip.Variations[1].HasArrived && strip.Variations[2].IsWithheld);
        OnUi(() => strip.NextCommand.Execute(null));
        Until(() => Previewed(vm) == second);
        Assert.AreEqual(second, Previewed(vm), "→ shows the next to have arrived");
        OnUi(() => strip.NextCommand.Execute(null));
        Until(() => Previewed(vm) == first);
        Assert.AreEqual(first, Previewed(vm), "past the last, round to the first: the withheld one is never selected");
        OnUi(() => strip.PreviousCommand.Execute(null));
        Until(() => Previewed(vm) == second);

        OnUi(() => strip.KeepCommand.Execute(null));
        Until(() => vm.Pictures.Pending.Count == 0 && vm.CurrentDocument!.Picture.Layers.Length == 2);
        var picture = Picture(vm);
        Assert.AreEqual(second, ((PictureLayer)picture.Layers[1]).Source.Path, "only the one selected is laid");
        Assert.IsNull(Previewed(vm), "nothing is shown that is not laid");
        Assert.IsFalse(_ui.Invoke(() => vm.HoldsUnsavedEdits));
    }

    [TestMethod]
    [CoversNode("images-variations")]
    public void KeepAll_LaysEveryPictureAsOneGroup_OnlyTheChosenShowing_InOneStep()
    {
        var (vm, strip) = Batch(3);
        string[] drawn = [Png("a.png", SKColors.Red), Png("b.png", SKColors.Green), Png("c.png", SKColors.Blue)];
        for (int index = 0; index < drawn.Length; index++) Land(0, index, drawn[index]);
        Until(() => strip.Variations.All(v => v.HasArrived));
        OnUi(() => strip.ChooseCommand.Execute(strip.Variations[2]));
        Until(() => Previewed(vm) == drawn[2]);

        OnUi(() => strip.KeepAllCommand.Execute(null));
        Until(() => vm.CurrentDocument!.Picture.Layers.Length == 2);
        var group = (GroupLayer)Picture(vm).Layers[1];
        Assert.AreEqual("clouds", group.Name);
        CollectionAssert.AreEqual(drawn, group.Children.Select(c => ((PictureLayer)c).Source.Path).ToArray(), "in the order they were drawn");
        CollectionAssert.AreEqual(new[] { false, false, true }, group.Children.Select(c => c.Visible).ToArray(), "only the chosen one shows");

        OnUi(() => vm.UndoEditCommand.Execute(null));
        Assert.AreEqual(1, Picture(vm).Layers.Length, "one step takes the whole batch back");
    }

    [TestMethod]
    [CoversNode("images-variations")]
    public void More_DrawsAnotherBatchFromNewSeeds_IntoTheSameStrip_AndDiscardLaysNone()
    {
        var (vm, strip) = Batch(2);
        Land(0, 0, Png("a.png", SKColors.Red));
        Land(0, 1, Png("b.png", SKColors.Green));
        Until(() => strip.MoreCommand.CanExecute(null));
        Assert.AreEqual(7, _jobs[0].Asked.Seed);

        OnUi(() => strip.MoreCommand.Execute(null));
        Assert.AreEqual(2, _jobs.Count);
        Assert.AreEqual(("clouds", 2, (int?)null), (_jobs[1].Asked.Prompt, _jobs[1].Asked.Count, _jobs[1].Asked.Seed),
                        "asked again as it was, from seeds of the model's choosing");
        Assert.AreEqual(4, _ui.Invoke(() => strip.Variations.Count), "added to the same strip");
        Assert.IsTrue(_ui.Invoke(() => strip.IsDrawing));
        Assert.IsFalse(_ui.Invoke(() => strip.MoreCommand.CanExecute(null)), "not while it draws");

        OnUi(() => strip.DiscardCommand.Execute(null));
        Until(() => vm.Pictures.Pending.Count == 0);
        Assert.AreEqual(1, _stops, "Discard stops what is still drawn");
        Assert.AreEqual(1, Picture(vm).Layers.Length, "none is laid");
        Assert.IsNull(Previewed(vm));
    }

    [TestMethod]
    [CoversNode("images-variations")]
    public async Task SavingOrClosingACanvas_KeepsTheOneChosen_OfABatchThatWaits()
    {
        var (vm, strip) = Batch(2);
        var first = Png("a.png", SKColors.Red);
        Land(0, 0, first);
        Until(() => Previewed(vm) == first);

        Assert.IsTrue(await _ui.Invoke(() => vm.SaveEditsAsync(CancellationToken.None)));
        Until(() => vm.CurrentDocument!.Picture.Layers.Length == 2);
        Assert.AreEqual(first, ((PictureLayer)Picture(vm).Layers[1]).Source.Path, "saving keeps the one chosen");
        Assert.AreEqual(0, _ui.Invoke(() => vm.Pictures.Pending.Count));
        Assert.AreEqual(1, _stops, "and stops the rest");

        // Closing lays the one shown at once: its layer is already read, so nothing waits on its file.
        OnUi(() =>
        {
            vm.Pictures.AskForLayerCommand.Execute(null);
            vm.Pictures.Options!.HowMany.Chosen = 2;
            vm.Pictures.GenerateLayerCommand.Execute(null);
        });
        var second = Png("b.png", SKColors.Green);
        Land(1, 1, second);
        Until(() => Previewed(vm) == second);
        OnUi(() => vm.Pictures.KeepPreviewed());
        var picture = Picture(vm);
        Assert.AreEqual(3, picture.Layers.Length);
        Assert.AreEqual(second, ((PictureLayer)picture.Layers[2]).Source.Path);
        Assert.AreEqual(0, _ui.Invoke(() => vm.Pictures.Pending.Count));
    }

    [TestMethod]
    [CoversNode("images-variations")]
    public void ABatchForAFolder_ShowsEachAsThePagesPicture_AndKeepSavesTheOneSelectedThere_UnderTheNameGiven()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "out")).FullName;
        var vm = Artist(null);
        var asked = new PictureAsked("a lighthouse", Path.Combine(_dir, "drafts") + Path.DirectorySeparatorChar, HighQuality: false) { Count = 2, OpensWhenMade = false };
        OnUi(() => vm.FollowBatch(new PictureBatch(Job(asked), asked, folder, "lighthouse.png")));

        var first = Png("a.png", SKColors.Red);
        var second = Png("b.png", SKColors.Green);
        Land(0, 0, first);
        Until(() => vm.CurrentPath == first);
        Assert.AreEqual(first, _ui.Invoke(() => vm.CurrentPath), "the first to land is shown as the page's picture");
        Assert.IsTrue(_ui.Invoke(() => vm.HoldsUnsavedEdits));
        Land(0, 1, second);
        Until(() => vm.Batch!.Variations[1].HasArrived);
        OnUi(() => vm.Batch!.NextCommand.Execute(null));
        Until(() => vm.CurrentPath == second);

        OnUi(() => vm.Batch!.KeepCommand.Execute(null));
        var kept = Path.Combine(folder, "lighthouse.png");
        Until(() => vm.Batch is null && vm.CurrentPath == kept);
        CollectionAssert.AreEqual(File.ReadAllBytes(second), File.ReadAllBytes(kept), "the one selected, saved under the name given");
        Assert.AreEqual(1, Directory.GetFiles(folder).Length, "and only it");
    }
}
