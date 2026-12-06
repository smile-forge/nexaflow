using Nexaflow.Shell.ViewModels;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.ViewModels;

/// <summary>
/// When the reply card above the AI bar shows: only with something to show; while the pointer is over the reply or the card, with a
/// moment's grace to cross between them; pinned by a click until closed; and unasked for a plan waiting on its answer. Its grace is
/// a timer on the UI dispatcher, so the hover tests run there with the dispatcher turning.
/// </summary>
[TestClass]
[CoversNode("aibar-response-overlay")]
public class ReplyCardTests
{
    private static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(50);

    [TestMethod]
    public void WithNothingToShow_ItNeverShows() => HeadlessShell.Run(() =>
    {
        var card = new ReplyCard(Grace) { IsPinned = true, IsRequired = true };
        card.PointerOver(true);

        Assert.IsFalse(card.IsOpen);
    });

    [TestMethod]
    public void Hovered_ItShows_AndStaysAMomentAfterThePointerLeaves() => HeadlessShell.RunAsync(async () =>
    {
        var card = new ReplyCard(Grace) { HasContent = true };

        card.PointerOver(true);
        Assert.IsTrue(card.IsOpen);

        card.PointerOver(false);
        Assert.IsTrue(card.IsOpen, "the pointer may be crossing to the card");
        card.PointerOver(true);
        await Task.Delay(Grace * 4);
        Assert.IsTrue(card.IsOpen, "it came back in time");

        card.PointerOver(false);
        await Task.Delay(Grace * 4);
        Assert.IsFalse(card.IsOpen);
    });

    [TestMethod]
    public void Pinned_ItStaysUntilClosed() => HeadlessShell.RunAsync(async () =>
    {
        var card = new ReplyCard(Grace) { HasContent = true };
        card.PointerOver(true);
        card.TogglePinCommand.Execute(null);
        card.PointerOver(false);
        await Task.Delay(Grace * 4);

        Assert.IsTrue(card.IsOpen);
        card.CloseCommand.Execute(null);
        Assert.IsFalse(card.IsOpen);
    });

    [TestMethod]
    public void APlanWaitingOnItsAnswer_IsShownUnasked() => HeadlessShell.Run(() =>
        Assert.IsTrue(new ReplyCard(Grace) { HasContent = true, IsRequired = true }.IsOpen));

    [TestMethod]
    public void APlanShownUnasked_IsPutAwayWhenClosed() => HeadlessShell.Run(() =>
    {
        var card = new ReplyCard(Grace) { HasContent = true, IsRequired = true };

        card.CloseCommand.Execute(null);

        Assert.IsFalse(card.IsOpen);
    });
}
