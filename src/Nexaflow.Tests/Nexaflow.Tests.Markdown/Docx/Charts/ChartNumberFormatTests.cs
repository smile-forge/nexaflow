using Nexaflow.Markdown.Docx.Charts;
using Nexaflow.Markdown.Layout.Docx.Charts;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Docx.Charts;

/// <summary>
/// The numbers a chart writes on its axes and labels, in the format its cells or its axis name (<see cref="ChartNumberFormat"/>), and the
/// scale an axis takes where it says none, as Excel works it out (<see cref="ChartValueScale"/>).
/// </summary>
[TestClass]
[CoversNode("docx-charts")]
public class ChartNumberFormatTests
{
    [TestMethod]
    [DataRow(4.5, "General", "4.5")]
    [DataRow(1234567.891, "General", "1234567.891")]
    [DataRow(0.1 + 0.2, "General", "0.3")]
    [DataRow(123456789012.0, "General", "1.23457E+11")]
    [DataRow(4.5, "0", "5")]
    [DataRow(-4.5, "0", "-5")]
    [DataRow(4.25, "0.0", "4.3")]
    [DataRow(0.256, "0%", "26%")]
    [DataRow(0.256, "0.0%", "25.6%")]
    [DataRow(1234567.5, "#,##0", "1,234,568")]
    [DataRow(1234.5, "#,##0.00", "1,234.50")]
    [DataRow(1234.5, "\"$\"#,##0", "$1,235")]
    [DataRow(1234.5, "[$\u20AC-407]#,##0.00", "\u20AC1,234.50")]
    [DataRow(-12.5, "#,##0.0;[Red](#,##0.0)", "(12.5)")]
    [DataRow(0, "0.0;-0.0;\"nil\"", "nil")]
    [DataRow(2500000, "#,##0,,\"M\"", "3M")]
    [DataRow(12345, "0.00E+00", "1.23E+04")]
    [DataRow(0.5, "#.##", ".5")]
    [DataRow(1.5, "# ?/?", "1 1/2")]
    [DataRow(150, "[>100]\"big\";\"small\"", "big")]
    public void ANumberIsWrittenAsItsFormatSays(double value, string format, string written) =>
        Assert.AreEqual(written, ChartNumberFormat.Format(value, format));

    [TestMethod]
    [DataRow(37257, "mmm-yy", "Jan-02")]
    [DataRow(37257, "m/d/yyyy", "1/1/2002")]
    [DataRow(37288.75, "d mmmm yyyy h:mm AM/PM", "1 February 2002 6:00 PM")]
    [DataRow(37288.5, "hh:mm:ss", "12:00:00")]
    [DataRow(59, "yyyy-mm-dd", "1900-02-28")]
    [DataRow(61, "yyyy-mm-dd", "1900-03-01")]
    [DataRow(37257, "dddd", "Tuesday")]
    public void ADateIsWrittenAsItsFormatSays(double serial, string format, string written) =>
        Assert.AreEqual(written, ChartNumberFormat.Format(serial, format));

    [TestMethod]
    public void ADateCountedFrom1904CountsFromItsFirstDay() =>
        Assert.AreEqual("1/1/1906", ChartNumberFormat.Format(731, "m/d/yyyy", date1904: true));

    private static ChartAxis Axis(double? min = null, double? max = null, double? major = null, double? logBase = null) => new(
        "valAx", 1, 2, false, "l", false, min, max, logBase, null, null, null, null, true, "out", "none", "nextTo", "autoZero", null, null,
        major, null, null, null, null, 100, null, null, false, null, null, ChartLooks.None, ChartTextLook.None);

    [TestMethod]
    public void AnAxisTakesNoughtInAndAMarginAbove_OnWholeUnits()
    {
        // Word's own column chart: values up to 5 on an axis 200 pixels tall shows nought to six in ones.
        var scale = ChartValueScale.Of(Axis(), 1.8, 5, 200, 16, percent: false);
        Assert.AreEqual(0, scale.Min);
        Assert.AreEqual(6, scale.Max);
        Assert.AreEqual(1, scale.Major);

        // A hundred at most reaches past it to the next whole unit.
        var hundred = ChartValueScale.Of(Axis(), 10, 100, 200, 16, percent: false);
        Assert.AreEqual(0, hundred.Min);
        Assert.AreEqual(120, hundred.Max);
        Assert.AreEqual(20, hundred.Major);
    }

    [TestMethod]
    public void ValuesCloseTogetherFarFromNoughtLeaveItOut()
    {
        var scale = ChartValueScale.Of(Axis(), 95, 100, 200, 16, percent: false);
        Assert.IsTrue(scale.Min > 0, $"the axis starts near the values, at {scale.Min}");
        Assert.IsTrue(scale.Min <= 95 && scale.Max >= 100);
    }

    [TestMethod]
    public void ValuesBelowNoughtReachBelowIt_AndWhatTheAxisSaysIsKept()
    {
        var both = ChartValueScale.Of(Axis(), -1.5, 6, 300, 16, percent: false);
        Assert.AreEqual(-2, both.Min);
        Assert.AreEqual(7, both.Max);

        var said = ChartValueScale.Of(Axis(min: 1, max: 9, major: 4), -50, 50, 200, 16, percent: false);
        Assert.AreEqual(1, said.Min);
        Assert.AreEqual(9, said.Max);
        Assert.AreEqual(4, said.Major);
        CollectionAssert.AreEqual(new double[] { 1, 5, 9 }, said.MajorTicks().ToArray());
    }

    [TestMethod]
    public void AnAxisInPowersRunsFromPowerToPower()
    {
        var scale = ChartValueScale.Of(Axis(logBase: 10), 3, 4000, 200, 16, percent: false);
        Assert.AreEqual(1, scale.Min);
        Assert.AreEqual(10000, scale.Max);
        CollectionAssert.AreEqual(new double[] { 1, 10, 100, 1000, 10000 }, scale.MajorTicks().Select(tick => Math.Round(tick)).ToArray());
        Assert.AreEqual(0.5, scale.Share(100), 1e-9, "a hundred halfway up four powers");
    }

    [TestMethod]
    public void SharesOfAWholeRunFromNoughtToAHundredPercent()
    {
        var scale = ChartValueScale.Of(Axis(), 0, 1, 200, 16, percent: true);
        Assert.AreEqual(0, scale.Min);
        Assert.AreEqual(1, scale.Max);
    }
}
