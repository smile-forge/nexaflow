using System.Runtime.CompilerServices;

using Nexaflow.Features.Common.FileSystems;
using Nexaflow.FilePane;
using Nexaflow.Session.FileSystems;
using Nexaflow.Tests.Fixtures;

using NSubstitute;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// The runtime's file systems: each path is the business of the first provider, by order, that owns it — the computer's own disks
/// owning whatever nothing else does — and a pane opened for this computer only reads nothing that lives anywhere else.
/// </summary>
[TestClass]
[CoversNode("file-pane-providers")]
public sealed class RuntimeFileSystemsTests
{
    private const string Phone = "phone:";

    /// <summary>A provider owning what <paramref name="owns"/> says, on this computer or not, listing <paramref name="rows"/>.</summary>
    private static IFileSystemProvider Provider(string id, int order, Func<string, bool> owns, bool onThisComputer, params FilePaneItem[] rows)
    {
        var provider = Substitute.For<IFileSystemProvider>();
        provider.Id.Returns(id);
        provider.Order.Returns(order);
        provider.Owns(Arg.Any<string>()).Returns(call => owns(call.Arg<string>()));
        provider.IsOnThisComputer(Arg.Any<string>()).Returns(onThisComputer);
        provider.OpenFolderAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call => ValueTask.FromResult<FilePaneFolder?>(new FilePaneFolder { Path = call.Arg<string>() }));
        provider.ListAsync(Arg.Any<FilePaneFolder>(), Arg.Any<FilePaneRead>(), Arg.Any<CancellationToken>())
                .Returns(_ => Listed(rows));
        provider.HandOverAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call => ValueTask.FromResult<string?>(id + ":" + call.Arg<string>()));
        return provider;
    }

    private static async IAsyncEnumerable<FilePaneItem> Listed(FilePaneItem[] rows, [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (var row in rows)
        {
            await Task.Yield();
            yield return row;
        }
    }

    private static RuntimeFileSystems Router(params IFileSystemProvider[] providers)
        => new(() => providers, Substitute.For<IFilePaneHost>(), Substitute.For<IFilePlaces>());

    private static async Task<List<string>> NamesListed(IFilePaneSource source, string folder)
    {
        var opened = await source.OpenFolderAsync(folder, CancellationToken.None);
        Assert.IsNotNull(opened, $"{folder} opens");
        var names = new List<string>();
        await foreach (var item in source.ListAsync(opened, FilePaneRead.Browse, CancellationToken.None)) names.Add(item.Name);
        return names;
    }

    [TestMethod]
    public void APath_IsTheBusinessOfTheFirstProviderByOrderThatOwnsIt()
    {
        var disks  = Provider("disks", 0, _ => true, onThisComputer: true);
        var phones = Provider("phones", 10, path => path.StartsWith(Phone, StringComparison.Ordinal), onThisComputer: false);
        var router = Router(disks, phones);

        Assert.AreSame(phones, router.ProviderFor(Phone + "/DCIM"));
        Assert.AreSame(disks, router.ProviderFor(@"C:\work"), "the disks own whatever nothing ordered above them does");
    }

    [TestMethod]
    public async Task HandingOver_IsAskedOfTheProviderThatOwnsThePath()
    {
        var router = Router(Provider("disks", 0, _ => true, onThisComputer: true),
                            Provider("phones", 10, path => path.StartsWith(Phone, StringComparison.Ordinal), onThisComputer: false));

        Assert.AreEqual("phones:" + Phone + "/a.jpg", await router.HandOverAsync(Phone + "/a.jpg"));
        Assert.AreEqual(@"disks:C:\a.jpg", await router.HandOverAsync(@"C:\a.jpg"));
    }

    [TestMethod]
    public async Task APaneForAnywhere_ListsEverythingTheProviderDoes()
    {
        var disks = Provider("disks", 0, _ => true, onThisComputer: true,
            new FilePaneItem { Name = "notes.txt", Path = @"C:\work\notes.txt" },
            new FilePaneItem { Name = "inside.txt", Path = @"C:\work\pack.zip\inside.txt", InContainer = true });

        var pane = Router(disks).CreatePane();

        CollectionAssert.AreEqual(new[] { "notes.txt", "inside.txt" }, await NamesListed(pane.Source, @"C:\work"));
    }

    [TestMethod]
    public async Task APaneForThisComputer_LeavesOutWhatLivesElsewhere_AndInsideAContainer()
    {
        var disks = Provider("disks", 0, _ => true, onThisComputer: true,
            new FilePaneItem { Name = "notes.txt", Path = @"C:\work\notes.txt" },
            new FilePaneItem { Name = "phone", Path = Phone + "/", IsFolder = true },
            new FilePaneItem { Name = "inside.txt", Path = @"C:\work\pack.zip\inside.txt", InContainer = true });
        var phones = Provider("phones", 10, path => path.StartsWith(Phone, StringComparison.Ordinal), onThisComputer: false);

        var pane = Router(disks, phones).CreatePane(FileReach.ThisComputer);

        CollectionAssert.AreEqual(new[] { "notes.txt" }, await NamesListed(pane.Source, @"C:\work"));
    }

    [TestMethod]
    public async Task APaneForThisComputer_DoesNotOpenAPlaceElsewhere()
    {
        var phones = Provider("phones", 10, path => path.StartsWith(Phone, StringComparison.Ordinal), onThisComputer: false);
        var pane   = Router(Provider("disks", 0, _ => true, onThisComputer: true), phones).CreatePane(FileReach.ThisComputer);

        Assert.IsNull(await pane.Source.OpenFolderAsync(Phone + "/DCIM", CancellationToken.None));
        Assert.IsNotNull(await pane.Source.OpenFolderAsync(@"C:\work", CancellationToken.None));
    }

    [TestMethod]
    public async Task ARowSet_ListsItsHostsRowsInTheHostsOrder_AndKeepsUpAsTheyChange()
    {
        var router = Router(Provider("disks", 0, _ => true, onThisComputer: true));
        var rows   = router.CreateRowSet("found", []);
        var b      = new FilePaneItem { Name = "b.txt", Path = @"C:\work\b.txt" };
        var folder = new FilePaneItem { Name = "z", Path = @"C:\work\z", IsFolder = true };
        var a      = new FilePaneItem { Name = "a.txt", Path = @"C:\elsewhere\a.txt" };
        rows.Replace([b, folder, a]);

        var pane = router.CreatePane(rows);
        pane.Attach();
        await pane.Navigation.StartAt(rows.Root.Path);
        await pane.Listing.EntriesLoaded;

        CollectionAssert.AreEqual(new[] { "b.txt", "z", "a.txt" }, pane.Listing.Entries.Select(r => r.Name).ToArray(),
                                  "the host's order — the most likely hit first — folders among the files");
        Assert.IsNull(pane.Source.ParentOf(rows.Root.Path), "the set has nothing above it");

        rows.Remove([folder]);
        await pane.Listing.EntriesLoaded;

        CollectionAssert.AreEqual(new[] { "b.txt", "a.txt" }, pane.Listing.Entries.Select(r => r.Name).ToArray());
        Assert.AreSame(b, pane.Listing.Entries[0], "read again in place: the rows on screen stand");

        pane.Listing.SortBy(FilePaneSortKeys.Name);
        CollectionAssert.AreEqual(new[] { "a.txt", "b.txt" }, pane.Listing.Entries.Select(r => r.Name).ToArray(), "a header still sorts it");
    }
}
