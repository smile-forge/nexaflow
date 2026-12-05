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

/// <summary>A run of words WPF set, and a run of words a renderer-free layout holds — one object, not two.</summary>
public sealed class WpfText(string text, CultureInfo culture, Typeface face, double size, Brush ink)
    : FormattedText(text, culture, FlowDirection.LeftToRight, face, size, ink, WpfMedium.Density), IShapedText
{
    public double WidthWithSpace => WidthIncludingTrailingWhitespace;

    public double Overhang => OverhangAfter;

    public double Room => MaxTextWidth;

    /// <inheritdoc/>
    /// <remarks>WPF breaks lines only between words, and sets a word wider than the room it is given with an ellipsis.</remarks>
    public bool CutShort => MaxTextWidth > 0 && MinWidth > MaxTextWidth + 0.01;

    public LayoutAlign Align => TextAlignment switch
    {
        TextAlignment.Right => LayoutAlign.Right,
        TextAlignment.Center => LayoutAlign.Centre,
        TextAlignment.Justify => LayoutAlign.Justify,
        _ => LayoutAlign.Left,
    };

    public void Bound(double room, LayoutAlign align)
    {
        if (double.IsFinite(room))
        {
            var most = Math.Max(1, room);
            if (MaxTextWidth != most) MaxTextWidth = most;
        }

        var wpf = align switch
        {
            LayoutAlign.Right => TextAlignment.Right,
            LayoutAlign.Centre => TextAlignment.Center,
            LayoutAlign.Justify => TextAlignment.Justify,
            _ => TextAlignment.Left,
        };

        if (TextAlignment != wpf) TextAlignment = wpf;
    }

    public LayoutRect Covers(LayoutPoint at, int from, int count) =>
        BuildHighlightGeometry(at.ToWpf(), from, count) is { } shape ? shape.Bounds.ToLayout() : LayoutRect.Empty;

    /// <summary>Where each letter is set, worked out once for the room and alignment it is set in.</summary>
    private LayoutRect[]? _letters;

    private (double Room, TextAlignment Align) _lettersSetIn;

    /// <inheritdoc/>
    /// <remarks>
    /// WPF answers where a letter is only by building a geometry round it, so every letter is worked out the first time one is asked
    /// for, and again only once the text is given other room or another alignment.
    /// </remarks>
    public LayoutRect LetterAt(int index)
    {
        if ((uint)index >= (uint)Text.Length) return LayoutRect.Empty;

        var setIn = (MaxTextWidth, TextAlignment);
        if (_letters is null || _lettersSetIn != setIn)
        {
            var letters = new LayoutRect[Text.Length];
            for (var letter = 0; letter < letters.Length; letter++) letters[letter] = Covers(default, letter, 1);
            (_letters, _lettersSetIn) = (letters, setIn);
        }

        return _letters[index];
    }
}
