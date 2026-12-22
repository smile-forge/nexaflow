using System.IO;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;
using Nexaflow.Localization;
using Nexaflow.Tests.Features.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsFileSystem.Model;

/// <summary>
/// A pane's list arranged by its page: headings over the rows each gathers, shut and opened; files named alike stacked and
/// opened beneath their stack, a stack chosen standing for its files; the place's own rows untouched; and a column chosen
/// putting the arrangement aside until the reader goes somewhere else.
/// </summary>
[TestClass]
[CoversNode("file-pane-engine")]
public class FilePaneArrangementTests
{
    private string _scratch = string.Empty;

    [TestInitialize]
    public void CreateScratch()
    {
        _scratch = ModelHarness.Scratch();
        Directory.CreateDirectory(Path.Combine(_scratch, "zeta"));
        File.WriteAllText(Path.Combine(_scratch, "alpha.txt"), "a");
        File.WriteAllText(Path.Combine(_scratch, "big.txt"), "bb");
        for (var i = 1; i <= 6; i++) File.WriteAllText(Path.Combine(_scratch, $"shot_{i:000}.png"), "p");
    }

    [TestCleanup]
    public void RemoveScratch() { try { Directory.Delete(_scratch, recursive: true); } catch { } }

    /// <summary>Text files first, then the rest — shut until opened, files named alike stacked.</summary>
    private sealed class TextsFirst : IFilePaneArrangement
    {
        public event Action? Changed { add { } remove { } }

        public IReadOnlyList<FilePaneArrangedGroup> Arrange(FilePaneArrangeRequest request)
        {
            var texts = request.Rows.Where(row => row.Name.EndsWith(".txt", StringComparison.Ordinal)).ToList();
            var rest  = request.Rows.Where(row => !row.Name.EndsWith(".txt", StringComparison.Ordinal)).ToList();
            return [new("texts", "Texts", texts), new("rest", "The rest", FilePaneStacks.Gather(rest, "rest"), StartsShut: true)];
        }
    }

    private static async Task<FileSystemModel> ArrangedAsync(string folder)
    {
        var model = await ModelHarness.AtAsync(folder);
        model.Listing.Arrangement = new TextsFirst();
        return model;
    }

    private static string[] Shown(FileSystemModel model) =>
    [
        .. model.Listing.Shown.Select(row => row switch
        {
            FilePaneSection section => "# " + section.Heading,
            FilePaneStack stack     => "[" + stack.Members.Count + "]",
            FilePaneItem item       => item.Name,
            _                       => "?",
        }),
    ];

    [TestMethod]
    public void Headings_GatherTheirRows_AShutOneHidesThem_AndThePlacesOwnRowsAreUntouched() => AsyncPump.Run(async () =>
    {
        var model = await ArrangedAsync(_scratch);

        Assert.IsTrue(model.Listing.IsArranged);
        Assert.AreSame(model.Listing.Shown, model.Listing.Rows, "the list shows the arranged rows");
        CollectionAssert.AreEqual(new[] { "# Texts", "alpha.txt", "big.txt", "# The rest" }, Shown(model));
        Assert.AreEqual("zeta", model.Listing.Entries[0].Name, "the place's own rows stay folders first, by name");

        var rest = model.Listing.Shown.OfType<FilePaneSection>().Last();
        Assert.AreEqual("7", rest.CountLabel, "a heading counts each of a stack's files");
        model.Listing.ToggleSection(rest);
        CollectionAssert.AreEqual(new[] { "# Texts", "alpha.txt", "big.txt", "# The rest", "zeta", "[6]" }, Shown(model));
    });

    [TestMethod]
    [CoversNode("winfs-stacks")]
    public void AStack_OpensItsFilesBeneathIt_AndChosen_StandsForThemAll() => AsyncPump.Run(async () =>
    {
        var model = await ArrangedAsync(_scratch);
        model.Listing.ToggleSection(model.Listing.Shown.OfType<FilePaneSection>().Last());
        var stack = model.Listing.Shown.OfType<FilePaneStack>().Single();

        Assert.AreEqual(Str.Format("FilePane.Stack.Name", "shot_001.png", "shot_006.png"), stack.Name);
        Assert.AreEqual(6, stack.Size, "it is as big as its files together");
        CollectionAssert.AreEqual(Enumerable.Range(1, 6).Select(i => $"shot_{i:000}.png").ToArray(),
                                  FilePaneListing.EntriesOf(new object[] { stack, model.Listing.Shown[0] }).Select(e => e.Name).ToArray(),
                                  "chosen, it is its files — and a heading chosen is nothing");

        model.Listing.ToggleStack(stack);
        Assert.IsTrue(stack.IsExpanded);
        CollectionAssert.AreEqual(new[] { "zeta", "[6]", "shot_001.png", "shot_002.png", "shot_003.png", "shot_004.png", "shot_005.png", "shot_006.png" },
                                  Shown(model).Skip(4).ToArray());
        Assert.IsTrue(stack.Members.All(member => member.InStack), "its files sit a step in beneath it");

        model.Listing.ToggleStack(stack);
        Assert.IsFalse(Shown(model).Contains("shot_001.png"), "shut, they go back into it");
    });

    [TestMethod]
    public void ARowShutAway_IsUnfolded_ToBeChosen() => AsyncPump.Run(async () =>
    {
        var model = await ArrangedAsync(_scratch);
        var shot  = model.Listing.Entries.Single(entry => entry.Name == "shot_003.png");
        Assert.IsFalse(model.Listing.Shown.Contains(shot));

        Assert.IsTrue(model.Listing.Unfold(shot));
        Assert.IsTrue(model.Listing.Shown.Contains(shot), "its heading and its stack are opened");
    });

    [TestMethod]
    public void AColumnChosen_PutsTheArrangementAside_UntilTheReaderGoesSomewhereElse() => AsyncPump.Run(async () =>
    {
        var model = await ArrangedAsync(_scratch);

        model.Listing.SortBy(FilePaneSortKeys.Size);
        Assert.IsFalse(model.Listing.IsArranged);
        Assert.AreSame(model.Listing.Entries, model.Listing.Rows, "the list shows the place's rows, in the column's order");
        Assert.AreEqual(0, model.Listing.Shown.Count);
        Assert.IsFalse(model.Listing.Entries.Any(entry => entry.InStack), "nothing is left a step in");

        await model.Navigation.OpenAsync(model.Listing.Entries.Single(entry => entry.Name == "zeta"));
        await model.Navigation.Browsing;
        await model.Listing.EntriesLoaded;
        Assert.IsTrue(model.Listing.IsArranged, "somewhere else, the arrangement is back");
    });

    [TestMethod]
    public void AnArrangementAskedForAfterAColumn_TakesThePlaceBack() => AsyncPump.Run(async () =>
    {
        var model = await ArrangedAsync(_scratch);
        model.Listing.SortBy(FilePaneSortKeys.Size);
        model.Listing.Arrangement = null;

        model.Listing.Arrangement = new TextsFirst();

        Assert.IsTrue(model.Listing.IsArranged, "switched on again, it is the reader's latest choice");
        CollectionAssert.AreEqual(new[] { "# Texts", "alpha.txt", "big.txt", "# The rest" }, Shown(model));
    });

    [TestMethod]
    [CoversNode("winfs-stacks")]
    public void FilesNamedAlike_GatherFromFive_InTheOrderTheirNumbersRun_FoldersAndNamesWithNoDigitNever()
    {
        static FilePaneItem File(string name) => new() { Name = name, Path = @"C:\p\" + name, Size = 1 };

        Assert.AreEqual("img_#.jpg", FilePaneStacks.ShapeOf("IMG_0001.jpg"));
        Assert.IsNull(FilePaneStacks.ShapeOf("readme.md"));
        Assert.IsTrue(FilePaneStacks.CompareNatural("page2", "page10") < 0);

        var four = Enumerable.Range(1, 4).Select(i => File($"log.{i}")).ToList();
        Assert.AreSame(four, FilePaneStacks.Gather(four, "g"), "four read as easily one by one");

        var rows = new List<FilePaneItem> { File("a.txt"), File("page10.png"), new() { Name = "2024", Path = @"C:\p\2024", IsFolder = true } };
        rows.AddRange(Enumerable.Range(1, 9).Select(i => File($"page{i}.png")));
        var gathered = FilePaneStacks.Gather(rows, "g");

        CollectionAssert.AreEqual(new[] { "a.txt", "stack", "2024" }, gathered.Select(row => row.IsStack ? "stack" : row.Name).ToArray(),
                                  "the stack stands where its first file stood, and a folder never gathers");
        CollectionAssert.AreEqual(Enumerable.Range(1, 10).Select(i => $"page{i}.png").ToArray(),
                                  ((FilePaneStack)gathered[1]).Members.Select(member => member.Name).ToArray(), "its files in the order their numbers run");
    }
}
