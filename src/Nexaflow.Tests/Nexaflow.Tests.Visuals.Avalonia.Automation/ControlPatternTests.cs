using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>
/// The control patterns Avalonia's peers provide, used through the bridge as UI Automation uses them: offered only where the
/// peer provides them, every member reaching the control, and a disabled control's refusal arriving as UI Automation's own.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Automation has no node in the product tree")]
public class ControlPatternTests
{
    [TestMethod]
    public void APattern_IsOfferedOnlyWhereThePeerProvidesIt() => AvaloniaSession.Run(() =>
    {
        var button = new Button();
        using var bridged = Bridged.Showing(button);
        var element = Com.Through<IRawElementProviderSimple>(bridged.NodeOf(button));

        Assert.IsNotNull(element.GetPatternProvider((int)UiaPattern.Invoke));
        Assert.IsNotNull(element.GetPatternProvider((int)UiaPattern.ScrollItem), "anything can be scrolled to");
        Assert.IsNull(element.GetPatternProvider((int)UiaPattern.Toggle));
        Assert.IsNull(element.GetPatternProvider((int)UiaPattern.Value));
        Assert.IsNull(element.GetPatternProvider(10009), "the Window pattern is the hosting window's");
    });

    [TestMethod]
    public void Invoke_PressesTheButtonLater_AndADisabledButtonRefuses() => AvaloniaSession.Run(() =>
    {
        var presses = 0;
        var button = new Button();
        button.Click += (_, _) => presses++;
        var disabled = new Button { IsEnabled = false };
        using var bridged = Bridged.Showing(new StackPanel { Children = { button, disabled } });

        Com.Through<IInvokeProvider>(bridged.NodeOf(button)).Invoke();
        Assert.AreEqual(0, presses, "a press is queued, not made inside the call");
        AvaloniaSession.Settle();
        Assert.AreEqual(1, presses);

        Assert.AreEqual(UiaErrors.ElementNotEnabled, Com.FailureOf(Com.Through<IInvokeProvider>(bridged.NodeOf(disabled)).Invoke));
    });

    [TestMethod]
    public void Toggle_TurnsACheckBoxOnAndOff() => AvaloniaSession.Run(() =>
    {
        var box = new CheckBox();
        using var bridged = Bridged.Showing(box);
        var toggle = Com.Through<IToggleProvider>(bridged.NodeOf(box));

        Assert.AreEqual(0, toggle.GetToggleState());
        toggle.Toggle();
        Assert.AreEqual(1, toggle.GetToggleState());
        Assert.IsTrue(box.IsChecked);
    });

    [TestMethod]
    public void RangeValue_ReadsAndSetsASlider_WithItsOwnSteps() => AvaloniaSession.Run(() =>
    {
        var slider = new Slider { Minimum = 0, Maximum = 50, Value = 10, SmallChange = 2, LargeChange = 7 };
        using var bridged = Bridged.Showing(slider);
        var range = Com.Through<IRangeValueProvider>(bridged.NodeOf(slider));

        Assert.AreEqual((0.0, 50.0, 10.0, 2.0, 7.0, false), (range.GetMinimum(), range.GetMaximum(), range.GetValue(), range.GetSmallChange(), range.GetLargeChange(), range.GetIsReadOnly()));
        range.SetValue(25);
        Assert.AreEqual(25, slider.Value);
    });

    [TestMethod]
    public void Value_ReadsAndSetsATextBox() => AvaloniaSession.Run(() =>
    {
        var box = new TextBox { Text = "before" };
        using var bridged = Bridged.Showing(box);
        var value = Com.Through<IValueProvider>(bridged.NodeOf(box));

        Assert.AreEqual("before", value.GetValue());
        Assert.IsFalse(value.GetIsReadOnly());
        value.SetValue("after");
        Assert.AreEqual("after", box.Text);
    });

    [TestMethod]
    public void SelectionAndItsItems_PickOutOfAList() => AvaloniaSession.Run(() =>
    {
        var list = new ListBox { ItemsSource = new[] { "one", "two", "three" }, Height = 200 };
        using var bridged = Bridged.Themed(list);
        var two = list.ContainerFromIndex(1)!;
        var item = Com.Through<ISelectionItemProvider>(bridged.NodeOf(two));
        var selection = Com.Through<ISelectionProvider>(bridged.NodeOf(list));

        Assert.IsFalse(item.GetIsSelected());
        item.Select();

        Assert.AreEqual(1, list.SelectedIndex);
        Assert.IsTrue(item.GetIsSelected());
        Assert.AreSame(bridged.NodeOf(list), item.GetSelectionContainer());
        CollectionAssert.AreEqual(new object[] { bridged.NodeOf(two) }, selection.GetSelection());
        Assert.IsFalse(selection.GetCanSelectMultiple());
    });

    [TestMethod]
    public void ExpandCollapse_OpensAndClosesAComboBox_InUiAutomationsOrder() => AvaloniaSession.Run(() =>
    {
        var combo = new ComboBox { ItemsSource = new[] { "one", "two" } };
        using var bridged = Bridged.Themed(combo);
        var expander = Com.Through<IExpandCollapseProvider>(bridged.NodeOf(combo));

        Assert.AreEqual(0, expander.GetExpandCollapseState(), "collapsed");
        expander.Expand();
        Assert.IsTrue(combo.IsDropDownOpen);
        Assert.AreEqual(1, expander.GetExpandCollapseState(), "expanded");
        expander.Collapse();
        Assert.IsFalse(combo.IsDropDownOpen);
    });

    [TestMethod]
    public void Scroll_MovesAScrollViewer_AndScrollItemBringsAnElementIntoView() => AvaloniaSession.Run(() =>
    {
        var last = new Border { Height = 100 };
        var stack = new StackPanel();
        for (var i = 0; i < 9; i++) stack.Children.Add(new Border { Height = 100 });
        stack.Children.Add(last);
        var viewer = new ScrollViewer { Content = stack, Height = 200 };
        using var bridged = Bridged.Themed(viewer);
        var scroll = Com.Through<IScrollProvider>(bridged.NodeOf(viewer));

        Assert.IsTrue(scroll.GetVerticallyScrollable());
        Assert.AreEqual(0, scroll.GetVerticalScrollPercent());
        scroll.SetScrollPercent(-1, 50);
        bridged.Settle();
        Assert.AreEqual(400, viewer.Offset.Y, 0.5);

        scroll.SetScrollPercent(-1, 0);
        bridged.Settle();
        Com.Through<IScrollItemProvider>(bridged.NodeOf(last)).ScrollIntoView();
        bridged.Settle();
        Assert.AreEqual(800, viewer.Offset.Y, 0.5);
    });

    [TestMethod]
    public void APatternThePeerDoesNotProvide_IsRefused() => AvaloniaSession.Run(() =>
    {
        var border = new Border();
        using var bridged = Bridged.Showing(border);

        Assert.AreEqual(new NotSupportedException().HResult, Com.FailureOf(() => Com.Through<IToggleProvider>(bridged.NodeOf(border)).Toggle()));
    });
}
