using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using static Nexaflow.Tests.Visuals.Avalonia.Common.Controls.Carriers;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Controls;

/// <summary>
/// The colour picker: its parts carry the ids its owner's prefix composes; a swatch, the theme default, a typed hex or
/// channel and a drag on the square each set the value; its swatch chips follow the theme's bank as it is retuned, and a
/// swatch list built again is the same list, so a UI Automation client never holds buttons that are gone.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ColorPickerTests
{
    private static void WithPicker(Action<ColorPicker, Window> test, Action<ColorPicker>? before = null) => AvaloniaSession.Run(() =>
    {
        var picker = new ColorPicker { AutomationPrefix = "Picker", Width = 300 };
        before?.Invoke(picker);
        Themed.Showing(picker, window => test(picker, window), height: 500);
    });

    private static Button Swatch(ColorPicker picker, string name)
        => picker.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetAutomationId(b) == $"Picker_Swatch{name}");

    private static void Type(Window window, TextBox box, string text)
    {
        box.Focus();
        box.Text = text;
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
    }

    [TestMethod]
    [DataRow("#123", true)]
    [DataRow("123456", true)]
    [DataRow("#80123456", true)]
    [DataRow("#12345", false)]
    [DataRow("", false)]
    [DataRow("#zzzzzz", false)]
    [DataRow("red", false)]
    public void Hex_IsReadInEveryLength_WithOrWithoutItsHash(string text, bool ok)
        => Assert.AreEqual(ok, ColorPicker.TryParseHex(text, out _));

    [TestMethod]
    public void TheParts_CarryTheIdsThePrefixComposes() => WithPicker((picker, _) =>
    {
        foreach (var id in new[] { "Picker_Default", "Picker_Eyedropper", "Picker_Hex", "Picker_Red", "Picker_Green", "Picker_Blue", "Picker_Alpha" })
            Assert.IsNotNull(ById(picker, id), $"no element carries {id}");

        CollectionAssert.AreEqual(
            SwatchPalette.Keys.Select(key => $"Picker_Swatch{key["Swatch.".Length..]}").ToList(),
            picker.Swatches.Select(chip => chip.AutomationId).ToList());
        Assert.AreEqual(SwatchPalette.Keys.Count, picker.GetVisualDescendants().OfType<Button>().Count(b => AutomationProperties.GetAutomationId(b)!.StartsWith("Picker_Swatch")));
    });

    [TestMethod]
    public void TheSameBank_IsTheSameList_AndItsButtonsAreWhereTheyWere() => WithPicker((picker, window) =>
    {
        var list = picker.Swatches;

        picker.AutomationPrefix = "Other";
        picker.AutomationPrefix = "Picker";
        Themed.Settle(window);

        Assert.AreNotSame(list, picker.Swatches, "another prefix is another list");
        var rebuilt = picker.Swatches;
        picker.AutomationPrefix = "Picker";
        Assert.AreSame(rebuilt, picker.Swatches, "the prefix it already has builds nothing");

        foreach (var button in picker.GetVisualDescendants().OfType<Button>().Where(b => AutomationProperties.GetAutomationId(b)!.StartsWith("Picker_Swatch")))
        {
            var peer = ControlAutomationPeer.CreatePeerForElement(button);
            Assert.IsFalse(peer.GetBoundingRectangle().Width <= 0 || peer.IsOffscreen(), $"{peer.GetAutomationId()} reported empty or offscreen");
        }
    });

    [TestMethod]
    public void TheSwatches_FollowTheThemeWithoutTheListBeingBuiltAgain() => WithPicker((picker, _) =>
    {
        var list = picker.Swatches;
        Assert.AreEqual(Colors.Teal, ((ISolidColorBrush)Swatch(picker, "Teal").Background!).Color);

        // A theme switch replaces the bank's brushes; the chips pick them up as they are.
        picker.Resources["Swatch.Teal"] = new SolidColorBrush(Colors.Purple);
        Assert.AreEqual(Colors.Purple, ((ISolidColorBrush)Swatch(picker, "Teal").Background!).Color, "the chip shows the retuned brush");
        Assert.AreSame(list, picker.Swatches, "and nothing replaced the list to get there");
    }, before: picker => picker.Resources["Swatch.Teal"] = new SolidColorBrush(Colors.Teal));

    [TestMethod]
    public void ASwatch_AndTheThemeDefault_AreValuesOfTheirOwn() => WithPicker((picker, _) =>
    {
        Swatch(picker, "Teal").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(ColorSpec.FromSwatch("Swatch.Teal"), picker.Value);

        ((Button)Carrying(picker, "Picker_Default")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(ColorSpec.Default, picker.Value);
        Assert.AreEqual(Str.Get("Common.ColorPicker.IsThemeDefault"), picker.SelectionLabel.Text);
    });

    [TestMethod]
    public void TypedHex_IsTheColour_AndAMistypedOneIsPutBack() => WithPicker((picker, window) =>
    {
        var hex = (TextBox)Carrying(picker, "Picker_Hex");

        Type(window, hex, "4F8EF7");
        Assert.AreEqual(ColorSpec.Custom(Color.FromRgb(0x4F, 0x8E, 0xF7)), picker.Value);
        Assert.AreEqual("79", ((TextBox)Carrying(picker, "Picker_Red")).Text, "the channels follow");

        Type(window, hex, "#zz");
        Carrying(picker, "Picker_Red").Focus();   // the box let go, so it shows the colour again
        Assert.AreEqual(ColorSpec.Custom(Color.FromRgb(0x4F, 0x8E, 0xF7)), picker.Value, "nothing taken from it");
        Assert.AreEqual("#4F8EF7", hex.Text);
    });

    [TestMethod]
    public void ATypedChannel_ChangesThatChannel() => WithPicker((picker, window) =>
    {
        picker.Value = ColorSpec.Custom(Color.FromRgb(10, 20, 30));

        Type(window, (TextBox)Carrying(picker, "Picker_Alpha"), "128");

        Assert.AreEqual(ColorSpec.Custom(Color.FromArgb(128, 10, 20, 30)), picker.Value);
        Assert.AreEqual("#800A141E", ((TextBox)Carrying(picker, "Picker_Hex")).Text, "a translucent colour is written with its alpha");
    });

    [TestMethod]
    public void DraggingOnTheSquare_PicksSaturationAndValue() => WithPicker((picker, window) =>
    {
        var square = picker.SvArea;
        Point At(double x, double y) => square.TranslatePoint(new Point(x, y), window)!.Value;

        window.MouseDown(At(10, 10), MouseButton.Left);
        window.MouseMove(At(square.Bounds.Width + 50, -50));   // held, the drag goes on past the edge and stays at the corner
        window.MouseUp(At(square.Bounds.Width + 50, -50), MouseButton.Left);

        Assert.AreEqual(ColorSpec.Custom(Colors.Red), picker.Value, "full saturation and value, on the strip's hue");
        Assert.AreEqual(Str.Get("Common.ColorPicker.IsCustom"), picker.SelectionLabel.Text);
    });

    [TestMethod]
    public void WhatIsNotOffered_IsNotShown() => WithPicker((picker, window) =>
    {
        picker.AllowDefault = false;
        picker.AllowScreenSample = false;
        Themed.Settle(window);

        Assert.IsFalse(Carrying(picker, "Picker_Default").IsVisible);
        Assert.IsFalse(Carrying(picker, "Picker_Eyedropper").IsVisible);
    });

    /// <summary>A test host installs no means of sampling the screen, as a system without one has none: asked for or not, no eyedropper is offered.</summary>
    [TestMethod]
    public void WithNoScreenSampling_NoEyedropperIsOffered() => WithPicker((picker, window) =>
    {
        picker.AllowScreenSample = true;
        Themed.Settle(window);

        Assert.IsFalse(ScreenEyedropper.IsAvailable);
        Assert.IsFalse(picker.ShowsScreenSample);
        Assert.IsFalse(Carrying(picker, "Picker_Eyedropper").IsVisible);
    });

    [TestMethod]
    public void EveryChange_IsAnnounced_WhoeverMadeIt() => WithPicker((picker, window) =>
    {
        var told = 0;
        picker.ValueChanged += (_, _) => told++;

        picker.Value = ColorSpec.Custom(Colors.Navy);              // a binding
        Type(window, (TextBox)Carrying(picker, "Picker_Hex"), "#123456");   // the user

        Assert.AreEqual(2, told);
    });
}
