using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Icons;
using Nexaflow.Localization;
using Nexaflow.Session;
using Nexaflow.Session.Models;
using Nexaflow.Shell.Controls.Ribbon;
using Nexaflow.Shell.Models;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Ribbon;

/// <summary>The pickers a ribbon button's menu opens, from the keyboard: each takes it as it opens, and Escape puts it away.</summary>
[TestClass]
[DoNotParallelize]
[CoversNode("ribbon-quickedit-recolour")]
[CoversNode("ribbon-quickedit-icon")]
public class RibbonFlyoutTests
{
    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static MenuItem Entry(ItemsControl menu, string key) =>
        menu.Items.OfType<MenuItem>().Single(item => item.Header as string == Str.Get(key));

    [TestMethod]
    [DataRow("Shell.Ribbon.Menu.Recolour", "Shell.Ribbon.Menu.BackgroundColour")]
    [DataRow("Shell.Ribbon.Menu.ChangeIcon", null)]
    public void APickerTakesTheKeyboard_AndEscapePutsItAway(string entry, string? within) => HeadlessShell.Run(() =>
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var ribbon = new RibbonControl();
        ribbon.ViewModel.Items.Add(new RibbonItem { Label = "Music", Icon = IconRef.Emoji("🎵"), PageKind = "Music" });
        var window = new Window { Width = 1200, Height = 700, Content = ribbon };
        window.Show();
        try
        {
            Settle(window);
            var button = window.GetVisualDescendants().OfType<RibbonItemButton>().Single(item => AutomationProperties.GetAutomationId(item) == "Ribbon_Music");
            button.RaiseEvent(new ContextRequestedEventArgs());   // as a right-click asks: the menu fills itself as it opens
            Settle(window);
            var picked = Entry(button.ContextMenu!, entry);
            if (within is not null) picked = Entry(picked, within);
            button.ContextMenu!.Close();
            picked.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Settle(window);

            var bar    = window.GetVisualDescendants().OfType<RibbonBar>().Single();
            var flyout = bar.FindControl<Popup>("StyleFlyout")!;
            Assert.IsTrue(flyout.IsOpen);
            Assert.IsTrue(((Control)flyout.Child!).IsKeyboardFocusWithin, "the keyboard is in the picker");

            var focused = (Interactive)window.FocusManager!.GetFocusedElement()!;
            focused.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Settle(window);

            Assert.IsFalse(flyout.IsOpen);
            Assert.IsTrue(button.IsKeyboardFocusWithin, "back on the button it was opened from");
        }
        finally { window.Close(); }
    });

    /// <summary>A colour for an outline that is not there would change nothing, so the first one brings a thin outline.</summary>
    [TestMethod]
    public void TheFirstBorderColour_BringsAThinOutline() => HeadlessShell.Run(() =>
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var ribbon = new RibbonControl();
        var item   = new RibbonItem { Label = "Music", Icon = IconRef.Emoji("🎵"), PageKind = "Music" };
        ribbon.ViewModel.Items.Add(item);
        var window = new Window { Width = 1200, Height = 700, Content = ribbon };
        window.Show();
        try
        {
            Settle(window);
            var button = window.GetVisualDescendants().OfType<RibbonItemButton>().Single(found => AutomationProperties.GetAutomationId(found) == "Ribbon_Music");
            button.RaiseEvent(new ContextRequestedEventArgs());
            Settle(window);
            var border = Entry(Entry(button.ContextMenu!, "Shell.Ribbon.Menu.Recolour"), "Shell.Ribbon.Menu.BorderColour");
            button.ContextMenu!.Close();
            border.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Settle(window);

            var flyout = window.GetVisualDescendants().OfType<RibbonBar>().Single().FindControl<Popup>("StyleFlyout")!;
            var teal   = flyout.Child!.GetVisualDescendants().OfType<Button>().Single(found => AutomationProperties.GetAutomationId(found) == "RibbonQuick_Colour_SwatchTeal");
            teal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Settle(window);

            Assert.IsFalse(item.BorderColor.IsDefault, "the colour picked is the button's");
            Assert.AreEqual(RibbonBorderWeight.Thin, item.BorderWeight);
        }
        finally { window.Close(); }
    });
}
