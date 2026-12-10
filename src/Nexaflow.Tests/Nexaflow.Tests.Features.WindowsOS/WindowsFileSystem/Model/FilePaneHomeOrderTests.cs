using Nexaflow.FilePane;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.WindowsFileSystem.Model;

/// <summary>
/// Home lists its places in the order their owners give them — the drives, then each provider's rows — whatever they are called; a
/// folder sorts by name. The person can still sort home by a column.
/// </summary>
[TestClass]
[CoversNode("file-pane")]
public sealed class FilePaneHomeOrderTests
{
    private const string HomePath = "";

    private static FilePaneModel PaneOver(params FilePaneItem[] places)
    {
        var source = Substitute.For<IFilePaneSource>();
        source.Home.Returns(new FilePaneHome("This PC", HomePath));
        source.OpenFolderAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
              .Returns(call => ValueTask.FromResult<FilePaneFolder?>(new FilePaneFolder { Path = call.Arg<string>(), IsHome = call.Arg<string>() == HomePath }));
        source.ListAsync(Arg.Any<FilePaneFolder>(), Arg.Any<FilePaneRead>(), Arg.Any<CancellationToken>()).Returns(_ => Listed(places));
        source.ChildFoldersAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<FilePaneItem>>([]));
        return new FilePaneModel(source, Substitute.For<IFilePaneHost>());
    }

    private static async IAsyncEnumerable<FilePaneItem> Listed(FilePaneItem[] rows)
    {
        foreach (var row in rows)
        {
            await Task.Yield();
            yield return row;
        }
    }

    private static string[] Names(FilePaneModel pane) => [.. pane.Listing.Entries.Select(e => e.Name)];

    [TestMethod]
    public async Task HomesPlaces_KeepTheOrderTheyAreListedIn_AFoldersSortByName()
    {
        var pane = PaneOver(new FilePaneItem { Name = "Windows (C:)", Path = @"C:\", IsFolder = true },
                            new FilePaneItem { Name = "Test Cloud", Path = @"::cloud", IsFolder = true });

        await pane.Navigation.StartAtHome();
        await pane.Listing.EntriesLoaded;
        CollectionAssert.AreEqual(new[] { "Windows (C:)", "Test Cloud" }, Names(pane), "a drive named after its label stays ahead of a provider's row");

        await pane.Navigation.BrowseToAsync(@"C:\");
        await pane.Listing.EntriesLoaded;
        Assert.AreEqual(FilePaneSortKeys.Name, pane.Listing.SortColumn, "a folder sorts by name");
        CollectionAssert.AreEqual(new[] { "Test Cloud", "Windows (C:)" }, Names(pane));
    }
}
