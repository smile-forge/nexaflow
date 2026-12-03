using Avalonia.Controls;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Behaviors;

/// <summary>Finding what a right-click landed on: the nearest row or node above the element hit, never past the list.</summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class PointerMenusTests
{
    [TestMethod]
    public void TheRowAboveWhatWasHit_IsFound() => AvaloniaSession.Run(() =>
    {
        var text = new TextBlock { Text = "a" };
        var row = new ListBoxItem { Content = text };
        var list = new ListBox { Width = 100, Height = 100 };
        list.Items.Add(row);

        Themed.Showing(list, _ =>
        {
            Assert.AreSame(row, PointerMenus.ItemUnder<ListBoxItem>(text, list));
            Assert.AreSame(row, PointerMenus.ItemUnder<ListBoxItem>(row, list));
        });
    });

    [TestMethod]
    public void NothingPastTheList_IsFound() => AvaloniaSession.Run(() =>
    {
        var list = new ListBox();
        _ = new ListBoxItem { Content = list };
        Assert.IsNull(PointerMenus.ItemUnder<ListBoxItem>(list, list), "the search stops at the list, not the row it sits in");
    });
}
