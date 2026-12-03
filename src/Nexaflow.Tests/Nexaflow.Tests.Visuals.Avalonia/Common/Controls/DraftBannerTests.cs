using Avalonia.Controls;
using Nexaflow.Interaction;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Drafts;
using static Nexaflow.Tests.Visuals.Avalonia.Common.Controls.Carriers;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Controls;

/// <summary>The strip over a draft: shown only for one, with its Save as unless the page's own Save already asks.</summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class DraftBannerTests
{
    private static DraftSaving Draft()
        => new(Path.Combine(Path.GetTempPath(), "fox.png"), null, (_, _, _) => Task.FromResult<string?>(null), _ => { },
               (_, _) => Task.CompletedTask);

    [TestMethod]
    public void AFileOpenedWhereItLives_HasNoBanner() => AvaloniaSession.Run(() =>
    {
        var banner = new DraftBanner();
        Themed.Showing(banner, _ => Assert.IsFalse(banner.IsVisible));
    });

    [TestMethod]
    public void ADraft_HasTheBanner_AndItsSaveAs_WhichIsTheDraftsOwn() => AvaloniaSession.Run(() =>
    {
        var draft = Draft();
        var banner = new DraftBanner { DataContext = draft };

        Themed.Showing(banner, _ =>
        {
            Assert.IsTrue(banner.IsVisible);
            Assert.AreSame(banner, Carrying(banner, "Draft_Banner"));
            var saveAs = (Button)Carrying(banner, "Draft_SaveAs");
            Assert.IsTrue(saveAs.IsVisible);
            Assert.AreSame(draft.SaveAsCommand, saveAs.Command);
        });
    });

    [TestMethod]
    public void APageWhoseSaveAsks_CarriesNoSaveAsOfItsOwn() => AvaloniaSession.Run(() =>
    {
        var banner = new DraftBanner { DataContext = Draft(), OffersSaveAs = false };
        Themed.Showing(banner, _ => Assert.IsFalse(Carrying(banner, "Draft_SaveAs").IsVisible));
    });
}
