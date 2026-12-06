using System.Collections.ObjectModel;

using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Localization;
using Nexaflow.Shell.Controls;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Controls;

/// <summary>
/// Right-clicking the breadcrumb offers <b>Copy path</b>. Two halves: a crumb that names a location copies that one, and the bar
/// itself — the separators, the gap after the last crumb, a crumb that names no location — copies where you are, which is the
/// deepest crumb that does. The bar is built on the UI thread, not shown: its crumbs are made whether or not it has been laid out.
/// </summary>
[TestClass]
[CoversNode("chrome-breadcrumb-copy-path")]
public class BreadcrumbCopyPathTests
{
    private static BreadcrumbBar Bar(params BreadcrumbSegment[] segments)
        => new() { Segments = new ObservableCollection<BreadcrumbSegment>(segments) };

    private static List<Button> Crumbs(BreadcrumbBar bar)
        => [.. bar.FindControl<StackPanel>("CrumbPanel")!.Children.OfType<Button>()];

    /// <summary>What this control's own menu would copy, or null when it has no menu of its own.</summary>
    private static string? CopyTarget(Control control)
        => control.ContextMenu?.Items.OfType<MenuItem>()
                  .FirstOrDefault(item => (string?)item.Header == Str.Get("Shell.Breadcrumb.CopyPath"))?.CommandParameter as string;

    [TestMethod]
    public void EachCrumbCopiesItsOwnPath() => HeadlessShell.Run(() =>
    {
        var crumbs = Crumbs(Bar(new BreadcrumbSegment { Label = "C:\\", Path = @"C:\" },
                                new BreadcrumbSegment { Label = "docs", Path = @"C:\docs" }));

        Assert.AreEqual(@"C:\",     CopyTarget(crumbs[0]));
        Assert.AreEqual(@"C:\docs", CopyTarget(crumbs[1]), "the last crumb is where you are, and copies it");
    });

    [TestMethod]
    public void ACrumbThatNamesNoLocationCarriesNoMenuOfItsOwn() => HeadlessShell.Run(() =>
    {
        // "This PC" is a place, not a path. Leaving its menu null is what lets the right-click reach the bar, which answers with the
        // current location instead of with nothing.
        var bar = Bar(new BreadcrumbSegment { Label = "This PC" },
                      new BreadcrumbSegment { Label = "C:\\", Path = @"C:\" });

        Assert.IsNull(Crumbs(bar)[0].ContextMenu);
    });

    [TestMethod]
    public void TheBarItselfCopiesWhereYouAre() => HeadlessShell.Run(() =>
    {
        var bar = Bar(new BreadcrumbSegment { Label = "This PC" },
                      new BreadcrumbSegment { Label = "C:\\", Path = @"C:\" },
                      new BreadcrumbSegment { Label = "docs", Path = @"C:\docs" });

        Assert.AreEqual(@"C:\docs", CopyTarget(bar));
    });

    [TestMethod]
    public void ASummaryLeafFallsBackToTheDeepestCrumbThatNamesOne() => HeadlessShell.Run(() =>
    {
        // A viewer showing "D:\pics › 6 images": the leaf is a count, so the bar answers with the folder.
        var bar = Bar(new BreadcrumbSegment { Label = @"D:\pics", Path = @"D:\pics" },
                      new BreadcrumbSegment { Label = "6 images" });

        Assert.IsNull(Crumbs(bar)[1].ContextMenu);
        Assert.AreEqual(@"D:\pics", CopyTarget(bar));
    });

    [TestMethod]
    public void NothingNamesALocation_SoThereIsNoMenuAtAll() => HeadlessShell.Run(() =>
    {
        var bar = Bar(new BreadcrumbSegment { Label = "Settings" });

        Assert.IsNull(CopyTarget(bar));
        Assert.IsNull(Crumbs(bar)[0].ContextMenu);
    });

    [TestMethod]
    public void ClearingTheSegmentsTakesTheMenuWithThem() => HeadlessShell.Run(() =>
    {
        // The last tab closing nulls Segments. The crumbs go; a menu still offering the closed tab's path would be stale chrome.
        var bar = Bar(new BreadcrumbSegment { Label = "docs", Path = @"C:\docs" });

        bar.Segments = null;

        Assert.IsNull(CopyTarget(bar));
        Assert.AreEqual(0, Crumbs(bar).Count);
    });

    /// <summary>Restates a place crumb as a location's address — what a location feature's filter does.</summary>
    private sealed class Addressing : IBreadcrumbDisplayFilter
    {
        public int Order => 0;

        public void Apply(BreadcrumbSegment crumb, BreadcrumbDisplay display)
        {
            if (crumb.Content is not PlaceContent) return;
            display.Parts     = ["probe://", "etc"];
            display.Separator = string.Empty;
            display.CopyText  = "probe://etc";
        }
    }

    [TestMethod]
    public void AFilterThatKnowsTheCrumb_RestatesWhatItShowsAndCopies() => HeadlessShell.Run(() =>
    {
        var bar = Bar(new BreadcrumbSegment { Label = @"::probe\etc", Path = @"::probe\etc", Content = new PlaceContent(@"::probe\etc", PlaceNaming.WholePath) });
        bar.DisplayFilters = [new Addressing()];

        var crumb = Crumbs(bar).Single();

        Assert.AreEqual("probe://etc", ((TextBlock)((StackPanel)crumb.Content!).Children[0]).Text);
        Assert.AreEqual("probe://etc", CopyTarget(crumb), "the crumb copies what the filter says, not the file system's name");
        Assert.AreEqual("probe://etc", CopyTarget(bar), "and so does the bar itself");
    });
}
