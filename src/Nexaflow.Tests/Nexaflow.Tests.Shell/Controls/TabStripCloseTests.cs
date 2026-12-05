using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.Extensions.Logging.Abstractions;
using Nexaflow.Shell.Controls;
using Nexaflow.Shell.Services;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Tests.Shell.Controls;

/// <summary>
/// A tab's close mark is a button of its own inside the tab: a mouse click on it reaches it, though the tab takes every other press
/// to start a drag or bring itself to the front.
/// </summary>
[TestClass]
[CoversNode("chrome-tab-close")]
public class TabStripCloseTests
{
    [TestMethod]
    public void ClickingTheCloseMark_ClicksIt() => HeadlessShell.Run(() =>
    {
        var pane = new Pane(new PageViews(new ViewRegistry(_ => null), (_, _) => new Border(), NullLogger<PageViews>.Instance));
        pane.Add(new Nexaflow.Features.Common.Page { PageKind = "Test", Title = "A tab" });
        var strip  = new TabStrip { Pane = pane };
        var window = new Window { Width = 600, Height = 80, Content = strip };
        window.Show();

        var close   = strip.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("tabClose"));
        var clicked = 0;
        // Counted however the strip itself answers the click, which marks it handled.
        close.AddHandler(Button.ClickEvent, (_, _) => clicked++, RoutingStrategies.Bubble, handledEventsToo: true);
        var centre = close.TranslatePoint(new Point(close.Bounds.Width / 2, close.Bounds.Height / 2), window)!.Value;

        // Over the tab first, as a mouse comes: the mark shows only then.
        window.MouseMove(centre);
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        window.Close();

        Assert.AreEqual(1, clicked, "a press on the close mark must not be taken by the tab's drag");
    });
}
