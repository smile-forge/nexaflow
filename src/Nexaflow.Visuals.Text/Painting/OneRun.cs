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

/// <summary>One line's characters, in one face at one size, as WPF's type engine reads them to set a line.</summary>
internal sealed class OneRun(string text, TextRunProperties run) : TextSource
{
    public override TextRun GetTextRun(int textSourceCharacterIndex) =>
        textSourceCharacterIndex < text.Length
            ? new TextCharacters(text, textSourceCharacterIndex, text.Length - textSourceCharacterIndex, run)
            : new TextEndOfParagraph(1);

    public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int textSourceCharacterIndexLimit) =>
        new(textSourceCharacterIndexLimit,
            new CultureSpecificCharacterBufferRange(run.CultureInfo, new CharacterBufferRange(text, 0, textSourceCharacterIndexLimit)));

    public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int textSourceCharacterIndex) => textSourceCharacterIndex;
}
