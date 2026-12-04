using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.TextFormatting;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Text.Surface;
using Nexaflow.Visuals.Text.Fonts;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Visuals.Icons;

namespace Nexaflow.Visuals.Text.Painting;

/// <summary>A face, as the typeface WPF sets words in and the glyph typeface it places glyphs from.</summary>
public sealed class WpfFace : LayoutFace
{
    public WpfFace(Typeface typeface)
    {
        Typeface = typeface;
        Glyphs = typeface.TryGetGlyphTypeface(out var glyphs) ? glyphs : null;
    }

    /// <summary>A face for the font a typesetter's glyphs were already taken from.</summary>
    public WpfFace(GlyphTypeface glyphs)
    {
        Typeface = new Typeface(new FontFamily(glyphs.FontUri.ToString()), glyphs.Style, glyphs.Weight, glyphs.Stretch);
        Glyphs = glyphs;
    }

    public Typeface Typeface { get; }

    public GlyphTypeface? Glyphs { get; }

    public override string Family => Typeface.FontFamily.Source;

    public override int Weight => Typeface.Weight.ToOpenTypeWeight();

    public override bool Italic => Typeface.Style != FontStyles.Normal;
}
