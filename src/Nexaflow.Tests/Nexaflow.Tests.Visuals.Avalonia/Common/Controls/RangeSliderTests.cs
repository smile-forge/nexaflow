using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.VisualTree;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Controls;

/// <summary>
/// A slider over a span: its ends stay in order where they are moved and in bounds however they are set — a span set from
/// outside arriving whole — and each end is a slider of its own to UI Automation under an id composed from the control's,
/// which nothing at compile time proves and which journeys address.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class RangeSliderTests
{
    private static void WithSlider(Action<RangeSlider, Window> test) => AvaloniaSession.Run(() =>
    {
        var slider = new RangeSlider
        {
            Width = 200, Minimum = 0, Maximum = 100, LowerValue = 20, UpperValue = 60,
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top,
        };
        AutomationProperties.SetAutomationId(slider, "Band");
        Themed.Showing(slider, window => test(slider, window));
    });

    private static Control Part(RangeSlider slider, string name)
        => slider.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);

    [TestMethod]
    public void ItsEnds_StayInOrderAndInBounds_HoweverTheyAreSet() => WithSlider((slider, _) =>
    {
        slider.SetEnd(RangeEnd.Lower, 80);
        Assert.AreEqual(60, slider.LowerValue, "moved here, the lower end is held at the upper");
        slider.SetEnd(RangeEnd.Upper, -10);
        Assert.AreEqual(60, slider.UpperValue, "and the upper at the lower");
        slider.UpperValue = 150;
        Assert.AreEqual(100, slider.UpperValue, "set from outside, an end is held to the bounds");

        // A host moving the whole span sets one end before the other: neither is held to where the other was.
        slider.LowerValue = 10;
        slider.UpperValue = 30;
        slider.LowerValue = 70;
        Assert.AreEqual(70, slider.LowerValue, "the lower end set past the upper is taken as given");
        slider.UpperValue = 90;
        Assert.AreEqual((70.0, 90.0), (slider.LowerValue, slider.UpperValue), "and the span arrives whole");
    });

    [TestMethod]
    public void ANarrowBand_HasItsEndsStepAside_SoEachEndAndTheBandCanBeTakenHoldOf() => WithSlider((slider, window) =>
    {
        var lower = Part(slider, RangeSlider.LowerPart);
        var upper = Part(slider, RangeSlider.UpperPart);
        var band = Part(slider, RangeSlider.SpanPart);
        double end = lower.Width;

        double Left(Control e) => Canvas.GetLeft(e);
        void Settle() => Themed.Settle(window);

        // A wide band: each end on its own value, the band between them.
        Settle();
        Assert.IsTrue(Left(upper) - Left(lower) > end, "a wide band's ends lie apart");
        Assert.AreEqual(slider.Bounds.Height, lower.Height, 1e-6, "an end is as tall as the rail");

        // Narrowed to a single unit: the ends step aside rather than over each other, and the band keeps room to be dragged.
        slider.LowerValue = 50;
        slider.UpperValue = 51;
        Settle();
        Assert.IsTrue(Left(upper) >= Left(lower) + end - 1e-6, "the ends no longer lie over each other");
        Assert.IsTrue(band.Width >= end / 2 - 1e-6, "the band between them is half an end wide at least");
        Assert.IsTrue(Left(band) >= Left(lower) + end - 1e-6 && Left(band) + band.Width <= Left(upper) + 1e-6, "and lies between them, uncovered");

        // At a bound, the pair stays on the rail.
        slider.LowerValue = 0;
        slider.UpperValue = 1;
        Settle();
        Assert.IsTrue(Left(lower) >= -1e-6, "the lower end does not step off the rail's start");
        slider.LowerValue = 99;
        slider.UpperValue = 100;
        Settle();
        Assert.IsTrue(Left(upper) + end <= slider.Bounds.Width + 1e-6, "nor the upper off its end");
    });

    /// <summary>A host holding its band as the lens blur does: in whole steps of a hundredth, and never narrower than one.</summary>
    private sealed class SteppedBand : INotifyPropertyChanged
    {
        private double _near = 0.2, _far = 0.6;

        public event PropertyChangedEventHandler? PropertyChanged;

        public double Near
        {
            get => _near * 100;
            set => Banded(Math.Round(value) / 100, _far);
        }

        public double Far
        {
            get => _far * 100;
            set => Banded(_near, Math.Round(value) / 100);
        }

        private void Banded(double near, double far)
        {
            double from = Math.Min(near, far), to = Math.Max(near, far);
            if (to - from < 0.01)
            {
                double middle = Math.Clamp((from + to) / 2, 0.005, 0.995);
                (from, to) = (middle - 0.005, middle + 0.005);
            }
            (_near, _far) = (from, to);
            PropertyChanged?.Invoke(this, new(nameof(Near)));
            PropertyChanged?.Invoke(this, new(nameof(Far)));
        }
    }

    private static IRangeValueProvider RangeOf(Control end)
        => ControlAutomationPeer.CreatePeerForElement(end).GetProvider<IRangeValueProvider>()
           ?? throw new AssertFailedException($"{end.Name} offers no range value");

    [TestMethod]
    public void EachEnd_SetThroughUiAutomation_ReachesAHostThatHoldsTheBandInSteps() => WithSlider((slider, window) =>
    {
        var band = new SteppedBand();
        slider.DataContext = band;
        slider.Bind(RangeSlider.LowerValueProperty, new ReflectionBinding(nameof(SteppedBand.Near)) { Mode = BindingMode.TwoWay });
        slider.Bind(RangeSlider.UpperValueProperty, new ReflectionBinding(nameof(SteppedBand.Far)) { Mode = BindingMode.TwoWay });
        Themed.Settle(window);

        foreach (var (part, to) in new[] { (RangeSlider.UpperPart, 22.0), (RangeSlider.LowerPart, 21.0), (RangeSlider.UpperPart, 40.0) })
        {
            RangeOf(Part(slider, part)).SetValue(to);
            Assert.AreEqual(to, RangeOf(Part(slider, part)).Value, 0.01, $"{part} set to {to}: the slider stands at {slider.LowerValue}–{slider.UpperValue}, the host at {band.Near}–{band.Far}");
        }
    });

    [TestMethod]
    public void EachEnd_IsASliderToUiAutomation_UnderTheControlsIdWithLowerOrUpper() => WithSlider((slider, _) =>
    {
        var ends = slider.GetVisualDescendants().OfType<RangeThumb>().ToList();
        Assert.AreEqual(2, ends.Count, "two ends");
        foreach (var (id, end, to) in new[] { ("BandLower", RangeEnd.Lower, 35.0), ("BandUpper", RangeEnd.Upper, 75.0) })
        {
            var peer = ends.Select(ControlAutomationPeer.CreatePeerForElement).Single(p => p.GetAutomationId() == id);
            Assert.AreEqual(AutomationControlType.Slider, peer.GetAutomationControlType(), $"{id} reads as a slider");
            var range = peer.GetProvider<IRangeValueProvider>()!;
            Assert.AreEqual(slider.ValueOf(end), range.Value);
            range.SetValue(to);
            Assert.AreEqual(to, slider.ValueOf(end), $"setting {id} moves its end");
            Assert.AreEqual((0.0, 100.0), (range.Minimum, range.Maximum));
        }
    });

    [TestMethod]
    public void AnEnd_MovesByItsKeys_AndStaysInOrder() => WithSlider((slider, window) =>
    {
        var lower = (RangeThumb)Part(slider, RangeSlider.LowerPart);
        lower.Focus();

        void Press(global::Avalonia.Input.Key key)
            => global::Avalonia.Headless.HeadlessWindowExtensions.KeyPress(window, key, global::Avalonia.Input.RawInputModifiers.None,
                   global::Avalonia.Input.PhysicalKey.None, null);

        Press(global::Avalonia.Input.Key.Right);
        Assert.AreEqual(21, slider.LowerValue, "an arrow moves it a small change");
        Press(global::Avalonia.Input.Key.PageUp);
        Assert.AreEqual(31, slider.LowerValue, "Page Up a large one");
        Press(global::Avalonia.Input.Key.End);
        Assert.AreEqual(60, slider.LowerValue, "End takes it as far as the other end, no further");
        Press(global::Avalonia.Input.Key.Home);
        Assert.AreEqual(0, slider.LowerValue);
    });
}
