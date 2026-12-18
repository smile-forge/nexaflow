using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.FilePane;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// Smart: a place told by where it is and what it holds, and its rows arranged as that kind of place is browsed — by when each
/// was touched (changed, arrived, or opened by the reader), with what is unlikely to matter put away and files named alike
/// stacked — and the history it reads, kept with the browser's settings.
/// </summary>
[TestClass]
[CoversNode("winfs-smart")]
public class SmartArrangementTests
{
    private static readonly PlaceRoots Roots = new([@"C:\Windows", @"C:\Users\me\AppData"], [@"C:\Users\me"]);
    private static readonly DateTime Today = DateTime.Today;

    /// <summary>A clock standing at noon today, in a zone with no offset.</summary>
    private sealed class Noon : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(Today.AddHours(12), DateTimeKind.Utc));
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static FilePaneItem Row(string folder, string name, int daysAgo, bool isFolder = false, int? arrivedDaysAgo = null) => new()
    {
        Name     = name,
        Path     = Path.Combine(folder, name),
        IsFolder = isFolder,
        Modified = Today.AddDays(-daysAgo).AddHours(9),
        Created  = arrivedDaysAgo is { } arrived ? Today.AddDays(-arrived).AddHours(10) : null,
    };

    /// <summary>Smart with a viewer for PDFs, text, logs and JPEGs, and repositories where <paramref name="holdsRepository"/> says.</summary>
    private static (SmartArrangement Smart, BrowsingHistory History) Smart(Func<string, CancellationToken, ValueTask<bool>>? holdsRepository = null)
    {
        var history = new BrowsingHistory(Substitute.For<IShellServices>(), new Dictionary<Type, IFeatureConfig>());
        var smart   = new SmartArrangement(history, Roots, extension => extension is ".pdf" or ".txt" or ".log" or ".jpg",
                                           holdsRepository ?? ((_, _) => ValueTask.FromResult(false)),
                                           action => { action(); return Task.CompletedTask; }, new Noon());
        return (smart, history);
    }

    private static IReadOnlyList<FilePaneArrangedGroup> Arrange(SmartArrangement smart, string folder, params FilePaneItem[] rows)
        => smart.Arrange(new FilePaneArrangeRequest(folder, rows, StringComparer.OrdinalIgnoreCase));

    private static Dictionary<string, string[]> Named(IReadOnlyList<FilePaneArrangedGroup> groups)
        => groups.ToDictionary(group => group.Key, group => group.Rows.Select(row => row.Name).ToArray());

    [TestMethod]
    public void APlace_IsTold_ByWhereItIs_ThenByWhatItHolds()
    {
        FilePaneItem[] none = [];
        static bool No(string _) => false;

        Assert.AreEqual(PlaceProfile.System, PlaceProfiler.Profile(@"C:\", none, Roots, No), "a drive's root");
        Assert.AreEqual(PlaceProfile.System, PlaceProfiler.Profile(@"C:\Users\me\AppData\Local\Temp", none, Roots, No), "AppData, inside the reader's profile");
        Assert.AreEqual(PlaceProfile.System, PlaceProfiler.Profile(@"\\wsl.localhost\Ubuntu\usr\lib", none, Roots, No), "a distro's own folders");
        Assert.AreEqual(PlaceProfile.Personal, PlaceProfiler.Profile(@"\\wsl.localhost\Ubuntu\home\me", none, Roots, No), "a distro user's home");
        Assert.AreEqual(PlaceProfile.Personal, PlaceProfiler.Profile(@"C:\Users\me\Documents", none, Roots, No));
        Assert.AreEqual(PlaceProfile.Project,
                        PlaceProfiler.Profile(@"D:\work\tool", [new FilePaneItem { Name = "tool.slnx", Path = @"D:\work\tool\tool.slnx" }], Roots, No),
                        "a solution here");
        Assert.AreEqual(PlaceProfile.Project, PlaceProfiler.Profile(@"D:\work\repo\src\deep", none, Roots, folder => folder == @"D:\work\repo"),
                        "a repository above it");
        Assert.AreEqual(PlaceProfile.Personal, PlaceProfiler.Profile(@"C:\Users\me\Documents", none, Roots, folder => folder == @"C:\Users\me"),
                        "a profile kept as a repository does not make every folder in it a project");
    }

    [TestMethod]
    public void TheReadersOwnPlace_LeadsWithWhatWasTouchedLately_AndPutsAwayWhatIsUnlikelyToMatter()
    {
        const string here = @"C:\Users\me\Downloads";
        var (smart, history) = Smart();
        var seen = Row(here, "seen.xyz", 400);
        history.Opened(seen.Path);

        var groups = Arrange(smart, here,
            Row(here, "photos", 400, isFolder: true), Row(here, "report.pdf", 0), Row(here, "notes.txt", 1), Row(here, "plan.txt", 5),
            Row(here, "summary.pdf", 20), Row(here, "old.iso", 400), Row(here, "Thumbs.db", 0), Row(here, "setup.zip", 400, arrivedDaysAgo: 0), seen);

        CollectionAssert.AreEqual(new[] { "today", "yesterday", "lastweek", "lastmonth", "older", "others" }, groups.Select(g => g.Key).ToArray());
        Assert.AreEqual(Str.Get("WindowsFileSystem.Smart.Today"), groups[0].Heading);
        var named = Named(groups);
        CollectionAssert.AreEquivalent(new[] { "report.pdf", "setup.zip", "seen.xyz" }, named["today"],
                                       "a download counts from its arrival, and a file the reader opened from its opening");
        CollectionAssert.AreEqual(new[] { "notes.txt" }, named["yesterday"]);
        CollectionAssert.AreEqual(new[] { "plan.txt" }, named["lastweek"]);
        CollectionAssert.AreEqual(new[] { "summary.pdf" }, named["lastmonth"]);
        CollectionAssert.AreEqual(new[] { "photos" }, named["older"]);
        CollectionAssert.AreEquivalent(new[] { "old.iso", "Thumbs.db" }, named["others"],
                                       "litter, and an old file nothing opens and whose kind the reader never has");
        Assert.IsTrue(groups.Single(g => g.Key == "others").StartsShut);
        Assert.IsFalse(groups.Single(g => g.Key == "today").StartsShut);
    }

    [TestMethod]
    public void ASystemPlace_ListsAsExplorerDoes_TodaysChangesOnTop_AndFilesNothingOpensPutAway()
    {
        const string here = @"C:\Windows\System32";
        var (smart, _) = Smart();

        var named = Named(Arrange(smart, here,
            Row(here, "kernel.dll", 100), Row(here, "setup.log", 0), Row(here, "config.txt", 100), Row(here, "drivers", 100, isFolder: true),
            Row(here, "desktop.ini", 100)));

        CollectionAssert.AreEqual(new[] { "today", "rest", "others" }, named.Keys.ToArray());
        CollectionAssert.AreEqual(new[] { "setup.log" }, named["today"]);
        CollectionAssert.AreEqual(new[] { "drivers", "config.txt" }, named["rest"], "folders first, by name");
        CollectionAssert.AreEqual(new[] { "desktop.ini", "kernel.dll" }, named["others"], "what nothing opens and the litter, together");
        Assert.AreEqual(Str.Get("WindowsFileSystem.Smart.OtherFiles"), Arrange(smart, here, Row(here, "kernel.dll", 100)).Single().Heading);
    }

    [TestMethod]
    public async Task AProject_FoundWithoutWaiting_LeadsWithThisWeeksChanges_AndSinksWhatBuildsMade()
    {
        const string here = @"D:\code\app\src";
        var found = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (smart, _) = Smart((folder, _) => folder == @"D:\code\app" ? new ValueTask<bool>(found.Task) : ValueTask.FromResult(false));
        var changed = 0;
        smart.Changed += () => changed++;
        FilePaneItem[] rows = [Row(here, "Program.cs", 0), Row(here, "bin", 0, isFolder: true), Row(here, "util", 100, isFolder: true), Row(here, "Old.cs", 100),
                               Row(here, "Thumbs.db", 0)];

        Assert.IsTrue(Named(Arrange(smart, here, rows)).ContainsKey("today"), "not known for a project yet, it is arranged as the reader's own");

        found.SetResult(true);
        for (var i = 0; i < 200 && changed == 0; i++) await Task.Delay(10);
        Assert.AreEqual(1, changed, "the repository found, the place is to be arranged again");

        var groups = Arrange(smart, here, rows);
        var named  = Named(groups);
        CollectionAssert.AreEqual(new[] { "thisweek", "rest", "built", "others" }, named.Keys.ToArray());
        CollectionAssert.AreEqual(new[] { "Program.cs" }, named["thisweek"]);
        CollectionAssert.AreEqual(new[] { "util", "Old.cs" }, named["rest"]);
        CollectionAssert.AreEqual(new[] { "bin" }, named["built"], "a build's folder sinks however lately it changed");
        Assert.IsTrue(groups.Single(g => g.Key == "built").StartsShut);
        CollectionAssert.AreEqual(new[] { "Thumbs.db" }, named["others"], "litter is not something a build made");
    }

    [TestMethod]
    [CoversNode("winfs-stacks")]
    public void FilesNamedAlike_AreStackedWithinTheirHeading()
    {
        const string here = @"C:\Users\me\Pictures";
        var (smart, _) = Smart();
        var rows = Enumerable.Range(1, 6).Select(i => Row(here, $"IMG_{i:0000}.jpg", 0)).Append(Row(here, "IMG_0007.jpg", 400)).ToArray();

        var groups = Arrange(smart, here, rows);

        var stack = (FilePaneStack)groups.Single(g => g.Key == "today").Rows.Single();
        Assert.AreEqual(6, stack.Members.Count);
        Assert.AreEqual("IMG_0007.jpg", groups.Single(g => g.Key == "older").Rows.Single().Name, "one of the run under another heading stays itself");
    }

    [TestMethod]
    public void TheHistory_RemembersOpeningsAndVisits_TheNewestKept_AndReadsPathsAsWindowsDoes()
    {
        var shell  = Substitute.For<IShellServices>();
        var config = new FileBrowsingConfig();
        for (var i = 0; i < BrowsingHistory.MostRemembered; i++) config.Touched[$@"C:\old\{i}"] = new DateTime(2000, 1, 1).AddMinutes(i);
        var history = new BrowsingHistory(shell, new Dictionary<Type, IFeatureConfig> { [typeof(FileBrowsingConfig)] = config });

        history.Opened(@"C:\Docs\Report.PDF");
        history.Entered(@"C:\Docs");

        Assert.AreSame(config, history.Config, "kept with the browser's settings, the one instance every tab shares");
        Assert.AreEqual(BrowsingHistory.MostRemembered, config.Touched.Count);
        Assert.IsFalse(config.Touched.ContainsKey(@"C:\old\0") || config.Touched.ContainsKey(@"C:\old\1"), "the two longest untouched made room");
        var recall = history.Recall();
        Assert.IsNotNull(recall.TouchedAt(@"c:\docs\report.pdf"), "a path is read as Windows reads it");
        Assert.IsNotNull(recall.TouchedAt(@"C:\Docs"));
        Assert.AreEqual(1, recall.TimesOpened(".PDF"));
        shell.Received(1).CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Any<Action>(), Arg.Any<UiTimerPriority>());
    }
}
