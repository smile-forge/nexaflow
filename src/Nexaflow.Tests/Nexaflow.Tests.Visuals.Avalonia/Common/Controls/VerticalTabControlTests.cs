using Avalonia.Controls;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Controls;

/// <summary>
/// A tab control down a rail: its sections are selected by their tag rather than their place, so reordering them never re-points
/// what is keyed off the selection, and the tabs it makes are its own rail rows.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class VerticalTabControlTests
{
    [TestMethod]
    public void ASection_IsSelectedByItsTag() => AvaloniaSession.Run(() =>
    {
        var tabs = new VerticalTabControl
        {
            Items =
            {
                new VerticalTabItem { Header = "General", Tag = "general", Content = new TextBlock { Text = "g" } },
                new VerticalTabItem { Header = "Modules", Tag = "modules", Content = new TextBlock { Text = "m" } },
            },
        };
        Themed.Showing(tabs, window =>
        {
            tabs.SelectedValue = "modules";
            Themed.Settle(window);
            Assert.AreEqual(1, tabs.SelectedIndex);
            Assert.AreEqual("m", ((TextBlock)tabs.SelectedContent!).Text);

            tabs.SelectedIndex = 0;
            Assert.AreEqual("general", tabs.SelectedValue);
        });
    });

    [TestMethod]
    public void TheTabsItMakes_AreRailRows_AndTheRailIsAsWideAsAsked() => AvaloniaSession.Run(() =>
    {
        var tabs = new VerticalTabControl { ItemsSource = new[] { "One", "Two" }, RailWidth = new GridLength(90) };
        Themed.Showing(tabs, _ =>
        {
            Assert.IsInstanceOfType<VerticalTabItem>(tabs.ContainerFromIndex(0));
            var layout = (Grid)global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(tabs).OfType<Grid>().First(g => g.Name == "PART_Layout");
            Assert.AreEqual(90, layout.ColumnDefinitions[0].Width.Value);
        });
    });
}
