using System.Windows.Media;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Latex;
using Nexaflow.Markdown.Typesetting.Tex.Fonts;
using Nexaflow.Visuals.Text.Markdown.Latex.Tex.Fonts;

namespace Nexaflow.Visuals.Text.Markdown.Latex.Tex.Fonts;

internal record WpfGlyphTypeface(GlyphTypeface Typeface) : IFontTypeface;
