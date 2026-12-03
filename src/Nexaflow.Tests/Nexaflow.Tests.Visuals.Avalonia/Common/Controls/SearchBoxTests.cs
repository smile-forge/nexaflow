using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using static Nexaflow.Tests.Visuals.Avalonia.Common.Controls.Carriers;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Controls;

/// <summary>
/// The filter box: its ids compose from the owner's prefix, its watermark is the words to search with, its clear button
/// shows only while there is something to clear — and clears it, as Esc does.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class SearchBoxTests
{
    private static void WithBox(Action<SearchBox, Window> test) => AvaloniaSession.Run(() =>
    {
        var box = new SearchBox { AutomationPrefix = "Files", Width = 240 };
        Themed.Showing(box, window => test(box, window));
    });

    [TestMethod]
    public void TheIds_ComposeFromThePrefix_AndReachTheParts() => WithBox((box, _) =>
    {
        Assert.AreEqual("Files_Search", box.InputAutomationId);
        Assert.AreEqual("Files_SearchClear", box.ClearAutomationId);
        Assert.IsInstanceOfType<TextBox>(Carrying(box, "Files_Search"));
        Assert.IsInstanceOfType<Button>(Carrying(box, "Files_SearchClear"));
    });

    [TestMethod]
    public void TheWatermark_IsTheWordsToSearchWith() => WithBox((box, _) =>
    {
        Assert.AreEqual(Str.Get("Common.Search.Placeholder"), ((TextBox)Carrying(box, "Files_Search")).PlaceholderText);
    });

    [TestMethod]
    public void TheClearButton_ShowsOnlyWhileThereIsSomethingToClear_AndClearsIt() => WithBox((box, _) =>
    {
        var clear = (Button)Carrying(box, "Files_SearchClear");
        Assert.IsFalse(clear.IsVisible, "nothing typed");

        box.Text = "fox";
        Assert.IsTrue(clear.IsVisible);

        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(string.Empty, box.Text);
        Assert.IsFalse(clear.IsVisible);
    });

    [TestMethod]
    public void WhatIsTyped_IsTheText() => WithBox((box, window) =>
    {
        box.FocusInput();
        window.KeyTextInput("fox");

        Assert.AreEqual("fox", box.Text);
    });

    [TestMethod]
    public void Esc_ClearsWhatWasTyped() => WithBox((box, window) =>
    {
        box.Text = "fox";
        box.FocusInput();

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);

        Assert.AreEqual(string.Empty, box.Text);
    });
}
