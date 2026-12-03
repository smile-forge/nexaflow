using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Nexaflow.Icons;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Icons;

namespace Nexaflow.Tests.Visuals.Avalonia.Icons;

/// <summary>
/// An icon drawn as text: a Fluent icon in the bundled face, an emoji in the surrounding text's, and beside it, on a button, a
/// label only when there is one to show.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Icons has no node in the product tree")]
public class IconGlyphTests
{
    private static IconEntry Fluent => IconCatalog.All(IconSet.FluentRegular)[0];

    [TestMethod]
    public void AFluentIcon_IsItsGlyph_InTheBundledFace() => AvaloniaSession.Run(() =>
    {
        var glyph = new IconGlyph { Icon = Fluent.Icon };

        Assert.AreEqual(IconFonts.FluentFont, glyph.FontFamily);
        Assert.AreEqual(Fluent.Glyph, glyph.Text);
    });

    [TestMethod]
    public void AnEmoji_IsItself_InTheSurroundingFont() => AvaloniaSession.Run(() =>
    {
        var glyph = new IconGlyph { Icon = Fluent.Icon };
        glyph.Icon = IconRef.Emoji("🚀");

        Assert.IsFalse(glyph.IsSet(TextBlock.FontFamilyProperty), "the Fluent face outlived the Fluent icon");
        Assert.AreEqual("🚀", glyph.Text);
    });

    [TestMethod]
    public void ALabel_IsShownOnlyWhenThereIsOne() => AvaloniaSession.Run(() =>
    {
        var label = new IconLabel { Icon = Fluent.Icon };
        var text = (TextBlock)label.Children[1];

        Assert.AreEqual(Fluent.Icon, ((IconGlyph)label.Children[0]).Icon);
        Assert.IsFalse(text.IsVisible, "an icon alone shows a label");

        label.Text = "Save";
        Assert.IsTrue(text.IsVisible);
        Assert.AreEqual("Save", text.Text);

        label.Text = string.Empty;
        Assert.IsFalse(text.IsVisible, "an emptied label is still shown");
    });

    [TestMethod]
    public void ALabel_TakesItsButtonsSize_AndTheIconStaysLarger() => AvaloniaSession.Run(() =>
    {
        var label = new IconLabel { Icon = Fluent.Icon, Text = "Save" };
        var button = new Border { Child = label };
        TextElement.SetFontSize(button, 11);
        var window = new Window { Content = button };
        window.Show();

        Assert.AreEqual(11, label.FontSize);
        Assert.AreEqual(11, ((TextBlock)label.Children[1]).FontSize);
        Assert.AreEqual(14, ((IconGlyph)label.Children[0]).FontSize);
        window.Close();
    });
}
