using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using static Nexaflow.Tests.Visuals.Avalonia.Common.Controls.Carriers;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Controls;

/// <summary>
/// The zoom chrome the viewers share. Its preset rows are built in code rather than declared in the markup, because
/// each row's AutomationId has to compose from the host's prefix — so nothing at compile time proves those ids exist
/// or that clicking a row moves the zoom. These tests are that proof, and they pin the exact ids a journey addresses.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ZoomChipTests
{
    private static void WithChip(string prefix, Action<ZoomChip, TextZoom, Window> test) => AvaloniaSession.Run(() =>
    {
        var zoom = new TextZoom();
        var chip = new ZoomChip { PagePrefix = prefix, Zoom = zoom, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Bottom };
        Themed.Showing(chip, window => test(chip, zoom, window), height: 300);
    });

    /// <summary>The popup's rows are not in the chip's visual tree until it opens, so reach the panel the code-behind
    /// fills rather than walking the tree.</summary>
    private static IEnumerable<Button> PresetRows(ZoomChip chip) => chip.PresetPanel.Children.OfType<Button>();

    [TestMethod]
    public void TheLabelsAutomationId_ComposesFromThePagePrefix() => WithChip("Text", (chip, _, _) =>
    {
        Assert.AreEqual("Text_ZoomLabel", chip.AutomationIdLabel);
        Assert.IsNotNull(ById(chip, "Text_ZoomLabel"), "no element carries Text_ZoomLabel");
    });

    [TestMethod]
    public void ChangingThePrefix_RecomposesTheIds() => WithChip("Text", (chip, _, _) =>
    {
        chip.PagePrefix = "Markdown";
        Assert.AreEqual("Markdown_ZoomLabel", chip.AutomationIdLabel);
        Assert.IsTrue(PresetRows(chip).All(row => AutomationProperties.GetAutomationId(row)!.StartsWith("Markdown_Zoom")));
    });

    [TestMethod]
    public void EveryPreset_GetsAPrefixedId() => WithChip("Hex", (chip, zoom, _) =>
    {
        CollectionAssert.AreEqual(
            zoom.Presets.Select(p => $"Hex_Zoom{p}").ToList(),
            PresetRows(chip).Select(row => AutomationProperties.GetAutomationId(row)).ToList(),
            "one row per preset, each carrying the host's prefix");
    });

    [TestMethod]
    public void ClickingAPreset_SetsTheZoom() => WithChip("Text", (chip, zoom, _) =>
    {
        var row = PresetRows(chip).Single(b => AutomationProperties.GetAutomationId(b) == "Text_Zoom120");
        row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(120, zoom.Percent);
    });

    [TestMethod]
    public void ClickingTheLabel_OpensThePresets() => WithChip("Text", (chip, _, window) =>
    {
        var label = Carrying(chip, "Text_ZoomLabel");
        var at = label.TranslatePoint(new Point(label.Bounds.Width / 2, label.Bounds.Height / 2), window)!.Value;

        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);

        Assert.IsTrue(chip.ZoomLabel.Flyout!.IsOpen);
        chip.ZoomLabel.Flyout.Hide();
    });

    /// <summary>
    /// The label is a button, so the keyboard reaches it and UI Automation presses it — a journey's press opens the presets every time,
    /// where a text answering a tap gesture missed a quick first click — and choosing a preset closes them.
    /// </summary>
    [TestMethod]
    public void PressingTheLabel_OpensThePresets_AndAPresetClosesThem() => WithChip("Text", (chip, zoom, window) =>
    {
        var label = (Button)Carrying(chip, "Text_ZoomLabel");
        Assert.IsTrue(label.Focusable, "the keyboard reaches it");

        ((global::Avalonia.Automation.Provider.IInvokeProvider)global::Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(label)).Invoke();
        Themed.Settle(window);
        Assert.IsTrue(label.Flyout!.IsOpen, "a press opens the presets");

        PresetRows(chip).Single(b => AutomationProperties.GetAutomationId(b) == "Text_Zoom80").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Themed.Settle(window);
        Assert.AreEqual(80, zoom.Percent);
        Assert.IsFalse(label.Flyout.IsOpen, "and a preset closes them");
    });

    [TestMethod]
    public void WithNoZoom_TheLabelOffersNothing() => AvaloniaSession.Run(() =>
    {
        var chip = new ZoomChip { PagePrefix = "Text" };
        Themed.Showing(chip, _ => Assert.IsFalse(chip.ZoomLabel.IsEffectivelyEnabled, "there is no zoom to drive"));
    });

    [TestMethod]
    public void TheLabelShowsThePercentage_AndTracksIt() => WithChip("Text", (chip, zoom, _) =>
    {
        var label = (Button)Carrying(chip, "Text_ZoomLabel");
        Assert.AreEqual("100%", label.Content);

        zoom.Percent = 130;
        // The journey reads this text to confirm a zoom applied, so the format is a contract.
        Assert.AreEqual("130%", label.Content);
    });
}
