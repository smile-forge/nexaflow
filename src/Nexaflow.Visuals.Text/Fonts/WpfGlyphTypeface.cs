using System.Windows.Media;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Latex;
using Nexaflow.Markdown.Typesetting.Tex.Fonts;
using Nexaflow.Visuals.Text.Fonts;

namespace Nexaflow.Visuals.Text.Fonts;

internal record WpfGlyphTypeface(GlyphTypeface Typeface) : IFontTypeface;
