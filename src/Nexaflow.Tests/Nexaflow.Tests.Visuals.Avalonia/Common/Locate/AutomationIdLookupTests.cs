using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Locate;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Locate;

/// <summary>
/// Finding the control a <c>locate:</c> link names (<see cref="AutomationIdLookup"/>). What matters is that it only ever
/// answers with something a reader could actually see — a lasso round a closed panel would point at nothing — and that
/// the surface doing the pointing (help, which has a search box of its own) does not win over the page beside it.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class AutomationIdLookupTests
{
    [TestMethod]
    public void ItAnswersWithTheControlCarryingTheId() => AvaloniaSession.Run(() => WithScene((page, _) =>
    {
        Assert.AreEqual("pageBox", AutomationIdLookup.Find(page, "Both")?.Name);
        Assert.IsNull(AutomationIdLookup.Find(page, "Nothing_Like_It"), "an id no view declares is simply not there");
    }));

    [TestMethod]
    public void AControlNobodyCanSee_IsNotFound() => AvaloniaSession.Run(() => WithScene((page, _) =>
    {
        Assert.IsNull(AutomationIdLookup.Find(page, "Collapsed"), "a branch that is not visible is skipped whole");
        Assert.IsNull(AutomationIdLookup.Find(page, "Sizeless"), "one with no size is passed over");
    }));

    [TestMethod]
    public void TheSurfaceDoingThePointing_IsSearchedLast() => AvaloniaSession.Run(() => WithScene((page, help) =>
    {
        Assert.AreEqual("pageBox", AutomationIdLookup.Find(page, "Both", help)?.Name, "the page's, not help's own copy");
        Assert.AreEqual("helpOnly", AutomationIdLookup.Find(page, "HelpOnly", help)?.Name, "but help's own beats nothing at all");
        Assert.AreEqual("pageBox", AutomationIdLookup.Find(page, "Both")?.Name, "with nothing to avoid, tree order decides");
    }));

    [TestMethod]
    public void WhetherAControlIsStillOnShow_IsAnAnswerableQuestion() => AvaloniaSession.Run(() => WithScene((page, _) =>
    {
        var shown = AutomationIdLookup.Find(page, "Both")!;

        Assert.IsTrue(AutomationIdLookup.IsShown(shown, page));

        ((Control)shown.GetVisualParent()!).IsVisible = false;
        Assert.IsFalse(AutomationIdLookup.IsShown(shown, page), "the panel holding it closed");

        Assert.IsFalse(AutomationIdLookup.IsShown(new Button { Width = 10, Height = 10 }, page),
                       "and something that was never in this tree is not on show in it");
    }));

    // A page with a control of its own, a closed panel and a sizeless control — and a help pane beside it holding a
    // control with the same id as the page's.
    private static void WithScene(Action<StackPanel, StackPanel> body)
    {
        var page = new StackPanel();
        var help = new StackPanel();

        page.Children.Add(new Border { Child = Control("pageBox", "Both") });
        var closed = new StackPanel { IsVisible = false };
        closed.Children.Add(Control("closedBox", "Collapsed"));
        page.Children.Add(closed);
        page.Children.Add(Control("sizeless", "Sizeless", width: 0, height: 0));
        help.Children.Add(Control("helpCopy", "Both"));
        help.Children.Add(Control("helpOnly", "HelpOnly"));
        page.Children.Add(help);

        Themed.Showing(page, _ => body(page, help));

        static Button Control(string name, string automationId, double width = 80, double height = 24)
        {
            var button = new Button { Name = name, Content = name, Width = width, Height = height };
            AutomationProperties.SetAutomationId(button, automationId);
            return button;
        }
    }
}
