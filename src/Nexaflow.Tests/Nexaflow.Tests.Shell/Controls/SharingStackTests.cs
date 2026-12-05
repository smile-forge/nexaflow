using Avalonia;
using Avalonia.Controls;
using Nexaflow.Shell.Controls;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Controls;

/// <summary>
/// How the About page's open sections share its height: a heading stands at its own height, a short section takes only what it
/// needs, and a long one takes the rest — never more, so what is docked below stays in view.
/// </summary>
[TestClass]
[CoversNode("opt-about")]
public class SharingStackTests
{
    [TestMethod]
    public void AShortSection_TakesWhatItNeeds_AndALongOne_TheRest() => HeadlessShell.Run(() =>
    {
        var heading = new Border { Height = 50 };
        var shortOne = Section(100);
        var longOne = Section(1000);
        SharingStack.SetSharesHeight(shortOne, true);
        SharingStack.SetSharesHeight(longOne, true);
        var stack = new SharingStack { Children = { heading, shortOne, longOne } };

        Lay(stack);

        Assert.AreEqual(50, heading.Bounds.Height);
        Assert.AreEqual(100, shortOne.Bounds.Height, "a section needing less than its share is given only what it needs");
        Assert.AreEqual(450, longOne.Bounds.Height, "the rest goes to the section that wants more");
        Assert.AreEqual(600, longOne.Bounds.Bottom, "nothing runs past the room the stack was given");
    });

    [TestMethod]
    public void TwoLongSections_SplitTheRoomEvenly() => HeadlessShell.Run(() =>
    {
        var first = Section(900);
        var second = Section(1200);
        SharingStack.SetSharesHeight(first, true);
        SharingStack.SetSharesHeight(second, true);
        var stack = new SharingStack { Children = { first, second } };

        Lay(stack);

        Assert.AreEqual(300, first.Bounds.Height);
        Assert.AreEqual(300, second.Bounds.Height);
    });

    [TestMethod]
    public void AClosedSection_TakesNoRoom() => HeadlessShell.Run(() =>
    {
        var closed = Section(100);
        closed.IsVisible = false;
        var open = Section(1000);
        SharingStack.SetSharesHeight(closed, true);
        SharingStack.SetSharesHeight(open, true);
        var stack = new SharingStack { Children = { closed, open } };

        Lay(stack);

        Assert.AreEqual(600, open.Bounds.Height);
    });

    /// <summary>Lays <paramref name="stack"/> out as a page would, in a window 600 high, so its sections' templates apply.</summary>
    private static void Lay(SharingStack stack)
    {
        var window = new Window { Width = 400, Height = 600, Content = stack };
        window.Show();
        window.Close();
    }

    /// <summary>A section as the About page has one: content of <paramref name="height"/> in a frame that scrolls it.</summary>
    private static ScrollViewer Section(double height) => new() { Content = new Border { Height = height } };
}
