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

/// <summary>How a line's characters are set: one face, one size, in no colour of their own — only where they stand is asked.</summary>
internal sealed class RunSetting : TextRunProperties
{
    private readonly Typeface _face;
    private readonly double _size;
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public RunSetting(Typeface face, double size)
    {
        _face = face;
        _size = size;
        PixelsPerDip = WpfMedium.Density;
    }

    public override Typeface Typeface => _face;
    public override double FontRenderingEmSize => _size;
    public override double FontHintingEmSize => _size;
    public override TextDecorationCollection? TextDecorations => null;
    public override Brush ForegroundBrush => Brushes.Black;
    public override Brush? BackgroundBrush => null;
    public override CultureInfo CultureInfo => _culture;
    public override TextEffectCollection? TextEffects => null;
}
