using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Icons;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Icons;

namespace Nexaflow.Tests.Visuals.Avalonia.Icons;

/// <summary>
/// An icon drawn as a glyph: a Fluent icon in the bundled face, an emoji in the surrounding text's family and then the emoji
/// faces, tinted with the foreground unless its own colours are asked for; and beside it, on a button, a label only when there is
/// one to show.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Icons has no node in the product tree")]
public class IconGlyphTests
{
    private static IconEntry Fluent => IconCatalog.All(IconSet.FluentRegular)[0];

    /// <summary>An emoji in the basic plane, which the monochrome emoji face draws.</summary>
    private const char Cup = '\u2615';

    [TestMethod]
    public void AFluentIcon_IsItsGlyph_InTheBundledFace() => AvaloniaSession.Run(() =>
    {
        var glyph = new IconGlyph { Icon = Fluent.Icon };

        Assert.AreEqual(IconFonts.FluentFont, glyph.Family);
        Assert.AreEqual(Fluent.Glyph, glyph.Glyph);
    });

    [TestMethod]
    public void AnEmoji_IsItself_InTheFirstFaceHoldingIt() => AvaloniaSession.Run(() =>
    {
        var glyph = new IconGlyph { Icon = Fluent.Icon, FontFamily = new FontFamily("Segoe UI") };
        glyph.Icon = IconRef.Emoji("🚀");

        Assert.AreEqual("🚀", glyph.Glyph);
        Assert.AreEqual("Segoe UI Emoji", glyph.Family.Name, "the surrounding face has no rocket, so the emoji face draws it");

        glyph.Icon = IconRef.Emoji("A");
        Assert.AreEqual("Segoe UI", glyph.Family.Name, "a character the surrounding face holds is drawn in that face");
    });

    [TestMethod]
    public void TheSystemsOwnChoice_NeverComesBeforeTheEmojiFaces() => AvaloniaSession.Run(() =>
    {
        // The symbol face holds this one too, in an older design; the emoji face, ahead of it, is the one WPF draws.
        var glyph = new IconGlyph { Icon = IconRef.Emoji("🗂"), FontFamily = new FontFamily("Segoe UI, Inter, $Default") };

        Assert.AreEqual("Segoe UI Emoji", glyph.Family.Name);
    });

    [TestMethod]
    public void AShape_IsTheSymbolFacesPlainDesign_AsWpfDrawsIt() => AvaloniaSession.Run(() =>
    {
        // ◀ is in the emoji face too, boxed; WPF's composite font looks for geometric shapes in the symbol face instead.
        var glyph = new IconGlyph { Icon = IconRef.Emoji("◀"), FontFamily = new FontFamily("Segoe UI") };

        Assert.AreEqual("Segoe UI Symbol", glyph.Family.Name);
    });

    [TestMethod]
    public void AnEmoji_IsOneTint_UnlessItsOwnColoursAreAskedFor() => AvaloniaSession.Run(() =>
    {
        var abacus = IconRef.Emoji("🧮");

        var tinted = Drawn(abacus, IconInk.Tinted);
        Assert.IsTrue(HasInk(tinted), "a tinted emoji drew nothing");
        Assert.IsFalse(HasColour(tinted), "a tinted emoji showed colours other than its foreground");
        Assert.IsTrue(HasColour(Drawn(abacus, IconInk.Colour)), "an emoji in its own colours showed only one");
    });

    [TestMethod]
    public void AnEmojiWhoseFaceHoldsNoOutline_IsTintedFromTheMonochromeFace() => AvaloniaSession.Run(() =>
    {
    // A face holding the character with no outline to draw it from, as a colour face drawn from bitmaps holds its emoji.
    var key = new Uri("fonts:nexaflow-outlineless", UriKind.Absolute);
    var faces = new HeldFaces(key);
    Assert.IsTrue(faces.TryAddGlyphTypeface(new MemoryStream(MinimalFont.BuildTtfHolding(Cup), writable: false), out var held) && held is not null,
    "the face does not open");
    FontManager.Current.AddFontCollection(faces);
    try
    {
    var family = new FontFamily($"{key}#{held.FamilyName}");
    Assert.IsTrue(held.CharacterToGlyphMap.ContainsGlyph(Cup), "the face does not hold the character");
    Assert.IsFalse(HasInk(Painted(family, IconInk.Colour)), "the face drew the character itself");

    var tinted = Painted(family, IconInk.Tinted);
    Assert.IsTrue(HasInk(tinted), "a tinted emoji drew nothing where its face holds no outline");
    Assert.IsFalse(HasColour(tinted), "a tinted emoji showed colours other than its foreground");
    }
    finally
    {
    FontManager.Current.RemoveFontCollection(key);
    }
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

    /// <summary><paramref name="icon"/> drawn large in pure red on white, as the window shows it.</summary>
    private static WriteableBitmap Drawn(IconRef icon, IconInk ink)
    {
        var glyph = new IconGlyph { Icon = icon, FontSize = 64, Foreground = Brushes.Red, Ink = ink };
        var window = new Window { Width = 120, Height = 120, Content = new Border { Background = Brushes.White, Child = glyph } };
        window.Show();
        var frame = window.CaptureRenderedFrame() ?? throw new AssertFailedException("no frame was drawn");
        window.Close();
        return frame;
    }

    /// <summary>The cup painted as the icon controls paint a glyph (<see cref="IconGlyphPainter"/>), set in <paramref name="family"/>.</summary>
    private static WriteableBitmap Painted(FontFamily family, IconInk ink)
    {
    var window = new Window { Width = 120, Height = 120, Content = new Border { Background = Brushes.White, Child = new PaintedGlyph(Cup.ToString(), family, ink) } };
    window.Show();
    var frame = window.CaptureRenderedFrame() ?? throw new AssertFailedException("no frame was drawn");
    window.Close();
    return frame;
    }

    /// <summary>A glyph laid out and painted red by the icon controls' painter.</summary>
    private sealed class PaintedGlyph(string glyph, FontFamily family, IconInk ink) : Control
    {
    private readonly IconGlyphPainter _painter = new();

    protected override Size MeasureOverride(Size availableSize)
    {
    var layout = _painter.Layout(glyph, family, 64, FlowDirection.LeftToRight);
    return new Size(layout.Width, layout.Height);
    }

    public override void Render(DrawingContext context)
    {
    _painter.Layout(glyph, family, 64, FlowDirection.LeftToRight);
    _painter.Paint(context, default, Brushes.Red, ink);
    }
    }

    /// <summary>A font collection of the faces a test opens itself.</summary>
    private sealed class HeldFaces(Uri key) : FontCollectionBase
    {
    public override Uri Key => key;
    }

    /// <summary>
    /// Whether any pixel is off the line from white to red — every shade a red glyph's edge can blend to over white has equal green
    /// and blue, so a pixel where they differ is a colour the glyph brought itself.
    /// </summary>
    private static bool HasColour(WriteableBitmap frame)
    {
        using var pixels = frame.Lock();
        var blue = pixels.Format == PixelFormat.Rgba8888 ? 2 : 0;
        var row = new byte[pixels.RowBytes];
        for (var y = 0; y < pixels.Size.Height; y++)
        {
            Marshal.Copy(pixels.Address + y * pixels.RowBytes, row, 0, row.Length);
            for (var x = 0; x < pixels.Size.Width; x++)
                if (Math.Abs(row[x * 4 + 1] - row[x * 4 + blue]) > 24) return true;
        }
        return false;
    }

    /// <summary>Whether the glyph drew at all: a pixel whose green has gone well below the white around it.</summary>
    private static bool HasInk(WriteableBitmap frame)
    {
        using var pixels = frame.Lock();
        var row = new byte[pixels.RowBytes];
        for (var y = 0; y < pixels.Size.Height; y++)
        {
            Marshal.Copy(pixels.Address + y * pixels.RowBytes, row, 0, row.Length);
            for (var x = 0; x < pixels.Size.Width; x++)
                if (row[x * 4 + 1] < 128) return true;
        }
        return false;
    }
}
