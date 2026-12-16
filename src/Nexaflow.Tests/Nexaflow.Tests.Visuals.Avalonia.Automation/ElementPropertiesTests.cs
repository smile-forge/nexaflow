using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>
/// An element's properties as UI Automation reads them through the bridge — each the peer's own answer, in UI Automation's form,
/// and crossing COM as a VARIANT: the properties Avalonia's own bridge answers, one for one.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Automation has no node in the product tree")]
public class ElementPropertiesTests
{
    [TestMethod]
    public void AButtonsProperties_AreItsPeers_InUiAutomationsForms() => AvaloniaSession.Run(() =>
    {
        var button = new Button { Content = "Save", Width = 80, Height = 30 };
        AutomationProperties.SetAutomationId(button, "SaveButton");
        AutomationProperties.SetHelpText(button, "Writes the file");
        AutomationProperties.SetAcceleratorKey(button, "Ctrl+S");
        AutomationProperties.SetAccessKey(button, "S");
        AutomationProperties.SetItemStatus(button, "dirty");
        AutomationProperties.SetItemType(button, "command");
        using var bridged = Bridged.Showing(button);
        var element = Com.Through<IRawElementProviderSimple>(bridged.NodeOf(button));

        Assert.AreEqual("Save", Property(element, UiaProperty.Name));
        Assert.AreEqual("SaveButton", Property(element, UiaProperty.AutomationId));
        Assert.AreEqual("Writes the file", Property(element, UiaProperty.HelpText));
        Assert.AreEqual("Ctrl+S", Property(element, UiaProperty.AcceleratorKey));
        Assert.AreEqual("S", Property(element, UiaProperty.AccessKey));
        Assert.AreEqual("dirty", Property(element, UiaProperty.ItemStatus));
        Assert.AreEqual("command", Property(element, UiaProperty.ItemType));
        Assert.AreEqual("Button", Property(element, UiaProperty.ClassName));
        Assert.AreEqual((int)UiaControlType.Button, Property(element, UiaProperty.ControlType));
        Assert.AreEqual("button", Property(element, UiaProperty.LocalizedControlType));
        Assert.AreEqual("Avalonia", Property(element, UiaProperty.FrameworkId));
        Assert.AreEqual(Environment.ProcessId, Property(element, UiaProperty.ProcessId));
        Assert.AreEqual(CultureInfo.CurrentCulture.LCID, Property(element, UiaProperty.Culture));
        Assert.AreEqual(true, Property(element, UiaProperty.IsEnabled));
        Assert.AreEqual(true, Property(element, UiaProperty.IsControlElement));
        Assert.AreEqual(true, Property(element, UiaProperty.IsContentElement));
        Assert.AreEqual(false, Property(element, UiaProperty.IsOffscreen));
        Assert.AreEqual((int)AutomationLiveSetting.Off, Property(element, UiaProperty.LiveSetting));
        Assert.IsNull(Property(element, UiaProperty.LandmarkType));
        Assert.AreEqual(80050, Property(element, UiaProperty.HeadingLevel), "no heading");
    });

    [TestMethod]
    public void ADisabledUnfocusableElement_SaysSo() => AvaloniaSession.Run(() =>
    {
        var button = new Button { Content = "Off", IsEnabled = false, Focusable = false };
        using var bridged = Bridged.Showing(button);
        var element = Com.Through<IRawElementProviderSimple>(bridged.NodeOf(button));

        Assert.AreEqual(false, Property(element, UiaProperty.IsEnabled));
        Assert.AreEqual(false, Property(element, UiaProperty.IsKeyboardFocusable));
        Assert.AreEqual(false, Property(element, UiaProperty.HasKeyboardFocus));
    });

    [TestMethod]
    public void LandmarksHeadingsAndLiveRegions_ReadInUiAutomationsNumbers() => AvaloniaSession.Run(() =>
    {
        var main = new Border { Width = 10, Height = 10 };
        var banner = new Border { Width = 10, Height = 10 };
        var heading = new TextBlock { Text = "Title" };
        AutomationProperties.SetLandmarkType(main, AutomationLandmarkType.Main);
        AutomationProperties.SetLandmarkType(banner, AutomationLandmarkType.Banner);
        AutomationProperties.SetHeadingLevel(heading, 2);
        AutomationProperties.SetLiveSetting(heading, AutomationLiveSetting.Assertive);
        using var bridged = Bridged.Showing(new StackPanel { Children = { main, banner, heading } });

        Assert.AreEqual((int)UiaLandmark.Main, Property(Com.Through<IRawElementProviderSimple>(bridged.NodeOf(main)), UiaProperty.LandmarkType));
        Assert.AreEqual((int)UiaLandmark.Custom, Property(Com.Through<IRawElementProviderSimple>(bridged.NodeOf(banner)), UiaProperty.LandmarkType));
        Assert.AreEqual("banner", Property(Com.Through<IRawElementProviderSimple>(bridged.NodeOf(banner)), UiaProperty.LocalizedLandmarkType));
        Assert.AreEqual(80052, Property(Com.Through<IRawElementProviderSimple>(bridged.NodeOf(heading)), UiaProperty.HeadingLevel), "level two");
        Assert.AreEqual((int)AutomationLiveSetting.Assertive, Property(Com.Through<IRawElementProviderSimple>(bridged.NodeOf(heading)), UiaProperty.LiveSetting));
        Assert.AreEqual((int)UiaControlType.Text, Property(Com.Through<IRawElementProviderSimple>(bridged.NodeOf(heading)), UiaProperty.ControlType));
    });

    [TestMethod]
    public void LabeledBy_IsTheLabelsElement() => AvaloniaSession.Run(() =>
    {
        var label = new TextBlock { Text = "File name" };
        var box = new TextBox();
        AutomationProperties.SetLabeledBy(box, label);
        using var bridged = Bridged.Showing(new StackPanel { Children = { label, box } });

        Assert.AreSame(bridged.NodeOf(label), Property(Com.Through<IRawElementProviderSimple>(bridged.NodeOf(box)), UiaProperty.LabeledBy));
        Assert.AreEqual("File name", Property(Com.Through<IRawElementProviderSimple>(bridged.NodeOf(box)), UiaProperty.Name));
    });

    [TestMethod]
    public void RuntimeIdsAndClickablePoints_CrossAsArrays() => AvaloniaSession.Run(() =>
    {
        var first = new Button { Width = 40, Height = 20 };
        var second = new Button { Width = 40, Height = 20 };
        using var bridged = Bridged.Showing(new StackPanel { Children = { first, second } });
        var one = Com.Through<IRawElementProviderSimple>(bridged.NodeOf(first));
        var other = Com.Through<IRawElementProviderSimple>(bridged.NodeOf(second));

        var id = (int[])Property(one, UiaProperty.RuntimeId)!;
        Assert.AreEqual(UiaCore.AppendRuntimeId, id[0]);
        CollectionAssert.AreEqual(id, (int[])Property(one, UiaProperty.RuntimeId)!, "an element keeps its identity");
        CollectionAssert.AreNotEqual(id, (int[])Property(other, UiaProperty.RuntimeId)!, "no two elements share one");
        CollectionAssert.AreEqual(id, Com.Through<IRawElementProviderFragment>(bridged.NodeOf(first)).GetRuntimeId());

        var bounds = Com.Through<IRawElementProviderFragment>(bridged.NodeOf(first)).GetBoundingRectangle();
        var point = (double[])Property(one, UiaProperty.ClickablePoint)!;
        CollectionAssert.AreEqual(new[] { bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2 }, point);
    });

    [TestMethod]
    public void BoundingRectangles_AreThePeersOnTheScreen() => AvaloniaSession.Run(() =>
    {
        var button = new Button { Width = 50, Height = 25, Margin = new Thickness(10, 20, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        using var bridged = Bridged.Showing(button);
        var peer = ControlAutomationPeer.CreatePeerForElement(button);
        var expected = peer.ToScreen(peer.GetBoundingRectangle())!.Value;

        var bounds = Com.Through<IRawElementProviderFragment>(bridged.NodeOf(button)).GetBoundingRectangle();

        Assert.AreEqual((expected.X, expected.Y, expected.Width, expected.Height), (bounds.Left, bounds.Top, bounds.Width, bounds.Height));
        Assert.AreEqual((50.0, 25.0), (bounds.Width, bounds.Height));
    });

    [TestMethod]
    public void AnUnknownProperty_IsLeftToUiAutomation() => AvaloniaSession.Run(() =>
    {
        var button = new Button();
        using var bridged = Bridged.Showing(button);

        Assert.IsNull(Com.Through<IRawElementProviderSimple>(bridged.NodeOf(button)).GetPropertyValue(30019), "IsPassword");
        Assert.AreEqual(ProviderOptions.ServerSideProvider, Com.Through<IRawElementProviderSimple>(bridged.NodeOf(button)).GetProviderOptions());
        Assert.IsNull(Com.Through<IRawElementProviderSimple>(bridged.NodeOf(button)).GetHostRawElementProvider());
    });

    private static object? Property(IRawElementProviderSimple element, UiaProperty property) => element.GetPropertyValue((int)property);
}
