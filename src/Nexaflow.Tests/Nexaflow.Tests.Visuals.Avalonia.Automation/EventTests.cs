using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>
/// What a bridged window tells UI Automation as it changes: a peer's properties in UI Automation's forms, its children, the
/// focus moving, a live region speaking — and nothing at all while no client listens.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Automation has no node in the product tree")]
public class EventTests
{
    [TestMethod]
    public void APeersPropertyChange_IsToldAsTheUiAutomationProperty() => AvaloniaSession.Run(() =>
    {
        var button = new Button();
        using var bridged = Bridged.Showing(button);
        var node = bridged.NodeOf(button);

        AutomationProperties.SetAutomationId(button, "Renamed");

        var told = bridged.Events.Changes(UiaProperty.AutomationId).Single();
        Assert.AreSame(node, told.Node);
        Assert.AreEqual("Renamed", told.NewValue);
    });

    [TestMethod]
    public void AValuesChange_IsTold_ThoughAvaloniasOwnBridgeDropsIt() => AvaloniaSession.Run(() =>
    {
        var box = new TextBox { Text = "one" };
        using var bridged = Bridged.Showing(box);
        _ = bridged.NodeOf(box);

        box.Text = "two";

        Assert.AreEqual("two", bridged.Events.Changes(UiaProperty.ValueValue).Last().NewValue);
    });

    [TestMethod]
    public void AToggle_IsToldAsUiAutomationsToggleState() => AvaloniaSession.Run(() =>
    {
        var box = new CheckBox();
        using var bridged = Bridged.Showing(box);
        var peer = ControlAutomationPeer.CreatePeerForElement(box);
        _ = bridged.NodeOf(box);

        peer.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, ToggleState.Off, ToggleState.On);

        var told = bridged.Events.Changes(UiaProperty.ToggleToggleState).Single();
        Assert.AreEqual((0, 1), ((int)told.OldValue!, (int)told.NewValue!));
    });

    [TestMethod]
    public void ALiveRegionsNewName_IsAnnounced() => AvaloniaSession.Run(() =>
    {
        var status = new TextBlock { Text = "Ready" };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        using var bridged = Bridged.Showing(status);
        var node = bridged.NodeOf(status);

        ControlAutomationPeer.CreatePeerForElement(status).RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, "Ready", "Saved");

        Assert.AreEqual("Saved", bridged.Events.Changes(UiaProperty.Name).Single().NewValue);
        Assert.AreSame(node, bridged.Events.Events(UiaEvent.LiveRegionChanged).Single().Node);
    });

    [TestMethod]
    public void ChildrenChanging_IsToldAsTheStructureChanging() => AvaloniaSession.Run(() =>
    {
        var panel = new StackPanel { Children = { new Button() } };
        using var bridged = Bridged.Showing(panel);
        var node = bridged.NodeOf(panel);
        ControlAutomationPeer.CreatePeerForElement(panel).GetChildren();

        panel.Children.Add(new Button());

        var told = bridged.Events.Heard.Single(heard => heard.Kind == "structure");
        Assert.AreSame(node, told.Node);
        Assert.AreEqual((int)StructureChangeType.ChildrenInvalidated, told.Id);
    });

    [TestMethod]
    public void AControlOutOfItsWindow_IsToldAsStandingNowhere() => AvaloniaSession.Run(() =>
    {
        var button = new Button { Width = 50, Height = 25 };
        var panel = new StackPanel { Children = { button } };
        using var bridged = Bridged.Showing(panel);
        var node = bridged.NodeOf(button);
        var peer = ControlAutomationPeer.CreatePeerForElement(button);
        var stood = peer.GetBoundingRectangle();

        panel.Children.Remove(button);
        peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.BoundingRectangleProperty, stood, default(global::Avalonia.Rect));

        var told = bridged.Events.Changes(UiaProperty.BoundingRectangle).Last();
        Assert.AreSame(node, told.Node);
        CollectionAssert.AreEqual(new double[4], (double[])told.NewValue!);
    });

    /// <summary>A closing window lets go of itself first, then of the controls in it one after another: one still to be let go of says what changed in it.</summary>
    [TestMethod]
    public void AControlStillToBeLetGoOfByAClosingWindow_IsToldAsStandingNowhere() => AvaloniaSession.Run(() =>
    {
        var button = new Button { Width = 50, Height = 25 };
        var panel = new StackPanel { Children = { button } };
        using var bridged = Bridged.Showing(panel);
        var node = bridged.NodeOf(button);
        var peer = ControlAutomationPeer.CreatePeerForElement(button);
        var stood = peer.GetBoundingRectangle();

        var attached = false;
        panel.DetachedFromVisualTree += (_, _) =>
        {
            attached = button.IsAttachedToVisualTree();
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.BoundingRectangleProperty, stood, default(global::Avalonia.Rect));
        };
        bridged.Window.Close();

        Assert.IsTrue(attached, "its window lets go of what holds it first");
        var told = bridged.Events.Changes(UiaProperty.BoundingRectangle).Last();
        Assert.AreSame(node, told.Node);
        CollectionAssert.AreEqual(new double[4], (double[])told.NewValue!);
    });

    [TestMethod]
    public void FocusMoving_IsToldAsUiAutomationsFocusChange() => AvaloniaSession.Run(() =>
    {
        var first = new Button();
        var second = new Button();
        using var bridged = Bridged.Showing(new StackPanel { Children = { first, second } });

        second.Focus();

        Assert.AreSame(bridged.NodeOf(second), bridged.Events.Events(UiaEvent.AutomationFocusChanged).Last().Node);
    });

    [TestMethod]
    public void WithNoOneListening_NothingIsTold() => AvaloniaSession.Run(() =>
    {
        var button = new Button();
        using var bridged = Bridged.Showing(button);
        _ = bridged.NodeOf(button);
        bridged.Events.IsListening = false;

        AutomationProperties.SetAutomationId(button, "Quiet");
        button.Focus();

        Assert.AreEqual(0, bridged.Events.Heard.Count);
    });
}
