using System.Globalization;
using Avalonia;
using Avalonia.Data;
using Avalonia.Media;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Converters;
using Nexaflow.Visuals.Avalonia.Common.Localization;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Converters;

/// <summary>What each shared converter makes of what a view binds, and the words a markup key resolves to.</summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ConverterTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private enum Mode { Plain, Bold }

    [TestMethod]
    public void ACount_ShowsSomething_OrStandsInForNothing()
    {
        Assert.AreEqual(true, CountConverters.IsPositive.Convert(3, typeof(bool), null, Invariant));
        Assert.AreEqual(false, CountConverters.IsPositive.Convert(0, typeof(bool), null, Invariant));
        Assert.AreEqual(true, CountConverters.IsZero.Convert(0, typeof(bool), null, Invariant));
        Assert.AreEqual(false, CountConverters.IsZero.Convert(2, typeof(bool), null, Invariant));
    }

    [TestMethod]
    public void AChosenColour_IsTheBrushItPaints_AndTheThemeDefaultIsLeftUnset()
    {
        var red = (ISolidColorBrush)ColorSpecToBrushConverter.Instance.Convert(ColorSpec.Custom(Colors.Red), typeof(IBrush), null, Invariant)!;
        Assert.AreEqual(Colors.Red, red.Color);
        Assert.AreSame(AvaloniaProperty.UnsetValue, ColorSpecToBrushConverter.Instance.Convert(ColorSpec.Default, typeof(IBrush), null, Invariant));
        Assert.AreSame(BindingOperations.DoNothing, ColorSpecToBrushConverter.Instance.ConvertBack(red, typeof(ColorSpec), null, Invariant));
    }

    [TestMethod]
    public void AColourWrittenAsText_IsABrush_AndBack()
    {
        var brush = (ISolidColorBrush)ColorStringToBrushConverter.Instance.Convert("#FF102030", typeof(IBrush), null, Invariant)!;
        Assert.AreEqual(Color.FromRgb(0x10, 0x20, 0x30), brush.Color);
        Assert.AreEqual("#FF102030", ColorStringToBrushConverter.Instance.ConvertBack(brush, typeof(string), null, Invariant));
        Assert.AreEqual(Colors.Transparent, ((ISolidColorBrush)ColorStringToBrushConverter.Instance.Convert("not a colour", typeof(IBrush), null, Invariant)!).Color);
        Assert.AreEqual("#00000000", ColorStringToBrushConverter.Instance.ConvertBack(null, typeof(string), null, Invariant));
    }

    [TestMethod]
    public void AColour_IsABrushOfIt()
    {
        Assert.AreEqual(Colors.Teal, ((ISolidColorBrush)ColorToBrushConverter.Instance.Convert(Colors.Teal, typeof(IBrush), null, Invariant)!).Color);
        Assert.AreSame(AvaloniaProperty.UnsetValue, ColorToBrushConverter.Instance.Convert("teal", typeof(IBrush), null, Invariant));
    }

    [TestMethod]
    public void ADepth_IsAnIndent()
    {
        Assert.AreEqual(new Thickness(48, 0, 0, 0), DepthToMarginConverter.Instance.Convert(3, typeof(Thickness), null, Invariant));
        Assert.AreEqual(new Thickness(30, 0, 0, 0), DepthToMarginConverter.Instance.Convert(3, typeof(Thickness), "10", CultureInfo.GetCultureInfo("fr-FR")));
        Assert.AreEqual(new Thickness(7.5, 0, 0, 0), DepthToMarginConverter.Instance.Convert(1, typeof(Thickness), "7.5", CultureInfo.GetCultureInfo("fr-FR")),
                        "markup writes its numbers invariantly, whatever the user's culture");
    }

    [TestMethod]
    public void AnEnum_ChecksItsOwnToggle_AndAnUncheckedSiblingClearsNothing()
    {
        Assert.AreEqual(true, EnumToBoolConverter.Instance.Convert(Mode.Bold, typeof(bool), "Bold", Invariant));
        Assert.AreEqual(false, EnumToBoolConverter.Instance.Convert(Mode.Plain, typeof(bool), "Bold", Invariant));
        Assert.AreEqual(Mode.Bold, EnumToBoolConverter.Instance.ConvertBack(true, typeof(Mode), "Bold", Invariant));
        Assert.AreEqual(Mode.Bold, EnumToBoolConverter.Instance.ConvertBack(true, typeof(Mode?), "Bold", Invariant));
        Assert.AreSame(BindingOperations.DoNothing, EnumToBoolConverter.Instance.ConvertBack(false, typeof(Mode), "Bold", Invariant));
    }

    [TestMethod]
    public void ASortedColumn_ShowsItsDirection_AndTheOthersThatTheySort()
    {
        Assert.AreEqual("▲", SortGlyphConverter.Instance.Convert(["Name", true, "Name"], typeof(string), null, Invariant));
        Assert.AreEqual("▼", SortGlyphConverter.Instance.Convert(["Name", false, "Name"], typeof(string), null, Invariant));
        Assert.AreEqual("↕", SortGlyphConverter.Instance.Convert(["Size", true, "Name"], typeof(string), null, Invariant));
        Assert.AreEqual("↕", SortGlyphConverter.Instance.Convert(["Name"], typeof(string), null, Invariant));
    }

    [TestMethod]
    public void ASortedColumnsGlyph_IsTheAccent_AndTheOthersAreMuted() => AvaloniaSession.Run(() =>
    {
        var app = Application.Current!;
        var accent = new SolidColorBrush(Colors.Orange);
        var muted = new SolidColorBrush(Colors.Gray);
        app.Resources["AccentBrush"] = accent;
        app.Resources["TextMutedBrush"] = muted;
        try
        {
            Assert.AreSame(accent, SortBrushConverter.Instance.Convert(["Name", "Name"], typeof(IBrush), null, Invariant));
            Assert.AreSame(muted, SortBrushConverter.Instance.Convert(["Size", "Name"], typeof(IBrush), null, Invariant));
        }
        finally
        {
            app.Resources.Remove("AccentBrush");
            app.Resources.Remove("TextMutedBrush");
        }
    });

    [TestMethod]
    public void AValue_IsFormattedByTheParameter()
    {
        Assert.AreEqual("3 Workspace", StringFormatConverter.Instance.Convert(3, typeof(object), "{0} Workspace", Invariant));
        Assert.AreEqual("3", StringFormatConverter.Instance.Convert(3, typeof(object), null, Invariant));
    }

    [TestMethod]
    public void AMarkupKey_IsItsWordsInTheActiveLanguage()
        => Assert.AreEqual(Str.Get("Common.Search.Placeholder"), new StrExtension("Common.Search.Placeholder").ProvideValue(null!));
}
