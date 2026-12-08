namespace Nexaflow.Terminal;

/// <summary>
/// Select Graphic Rendition (<c>ESC [ … m</c>): how the parameters of one sequence change the pen the next characters are written with.
/// The parameters are positional — an empty one is 0 — and an extended colour is read in both spellings programs send: the xterm one
/// with semicolons (<c>38;5;n</c>, <c>38;2;r;g;b</c>) and the ITU one with colons (<c>38:5:n</c>, <c>38:2::r:g:b</c>). A parameter this
/// does not know is passed over, so an unfamiliar one never garbles the rest.
/// </summary>
public static class SelectGraphicRendition
{
    /// <summary>The pen <paramref name="pen"/> becomes under the parameters <paramref name="parameters"/> — what stands between
    /// <c>ESC [</c> and <c>m</c>.</summary>
    public static TerminalStyle Apply(TerminalStyle pen, ReadOnlySpan<char> parameters)
    {
        if (parameters.IsEmpty) return TerminalStyle.Default;

        Span<Range> fields = stackalloc Range[Math.Min(64, parameters.Count(';') + 1)];
        int count = parameters.Split(fields, ';');

        for (int at = 0; at < count; at++)
        {
            var field = parameters[fields[at]];
            if (field.Contains(':'))
            {
                pen = ApplyColonField(pen, field);
                continue;
            }

            int code = Number(field);
            switch (code)
            {
                case 0:  pen = TerminalStyle.Default; break;
                case 1:  pen = pen.With(TerminalAttributes.Bold, true); break;
                case 2:  pen = pen.With(TerminalAttributes.Faint, true); break;
                case 3:  pen = pen.With(TerminalAttributes.Italic, true); break;
                case 4:  pen = pen.With(TerminalAttributes.Underline, true); break;
                case 5:  case 6: pen = pen.With(TerminalAttributes.Blink, true); break;
                case 7:  pen = pen.With(TerminalAttributes.Inverse, true); break;
                case 8:  pen = pen.With(TerminalAttributes.Hidden, true); break;
                case 9:  pen = pen.With(TerminalAttributes.Strikethrough, true); break;
                case 21: pen = pen.With(TerminalAttributes.Underline, true); break;   // doubly underlined, drawn as underlined
                case 22: pen = pen.With(TerminalAttributes.Bold | TerminalAttributes.Faint, false); break;
                case 23: pen = pen.With(TerminalAttributes.Italic, false); break;
                case 24: pen = pen.With(TerminalAttributes.Underline, false); break;
                case 25: pen = pen.With(TerminalAttributes.Blink, false); break;
                case 27: pen = pen.With(TerminalAttributes.Inverse, false); break;
                case 28: pen = pen.With(TerminalAttributes.Hidden, false); break;
                case 29: pen = pen.With(TerminalAttributes.Strikethrough, false); break;
                case 53: pen = pen.With(TerminalAttributes.Overline, true); break;
                case 55: pen = pen.With(TerminalAttributes.Overline, false); break;
                case >= 30 and <= 37:   pen = pen with { Foreground = TerminalColor.Palette((byte)(code - 30)) }; break;
                case 39:                pen = pen with { Foreground = TerminalColor.Default }; break;
                case >= 40 and <= 47:   pen = pen with { Background = TerminalColor.Palette((byte)(code - 40)) }; break;
                case 49:                pen = pen with { Background = TerminalColor.Default }; break;
                case >= 90 and <= 97:   pen = pen with { Foreground = TerminalColor.Palette((byte)(code - 90 + 8)) }; break;
                case >= 100 and <= 107: pen = pen with { Background = TerminalColor.Palette((byte)(code - 100 + 8)) }; break;
                case 38 or 48:
                {
                    var color = ExtendedColor(parameters, fields, count, ref at);
                    if (color is { } chosen) pen = code == 38 ? pen with { Foreground = chosen } : pen with { Background = chosen };
                    break;
                }
            }
        }
        return pen;
    }

    /// <summary>
    /// The colour a semicolon-spelled <c>38</c> or <c>48</c> names from the fields after it — <c>5;n</c> or <c>2;r;g;b</c> — moving
    /// <paramref name="at"/> past what it read; null when what follows names none.
    /// </summary>
    private static TerminalColor? ExtendedColor(ReadOnlySpan<char> parameters, Span<Range> fields, int count, ref int at)
    {
        if (at + 1 >= count) return null;
        switch (Number(parameters[fields[at + 1]]))
        {
            case 5 when at + 2 < count:
            {
                int index = Number(parameters[fields[at + 2]]);
                at += 2;
                return index is >= 0 and <= 255 ? TerminalColor.Palette((byte)index) : null;
            }
            case 2 when at + 4 < count:
            {
                int r = Number(parameters[fields[at + 2]]), g = Number(parameters[fields[at + 3]]), b = Number(parameters[fields[at + 4]]);
                at += 4;
                return Rgb(r, g, b);
            }
            default:
                at = count;   // a colour this cannot read: the rest of the sequence is its, not other parameters
                return null;
        }
    }

    /// <summary>One colon-spelled parameter: an extended colour (<c>38:5:n</c>, <c>38:2:[space]:r:g:b</c>) or an underline style
    /// (<c>4:n</c>, nought turning it off).</summary>
    private static TerminalStyle ApplyColonField(TerminalStyle pen, ReadOnlySpan<char> field)
    {
        Span<Range> parts = stackalloc Range[8];
        int count = field.Split(parts, ':');
        int code = Number(field[parts[0]]);

        if (code == 4) return pen.With(TerminalAttributes.Underline, count < 2 || Number(field[parts[1]]) != 0);
        if (code is not (38 or 48 or 58) || count < 2) return pen;

        TerminalColor? color = Number(field[parts[1]]) switch
        {
            5 when count >= 3 => Number(field[parts[2]]) is >= 0 and <= 255 and var index ? TerminalColor.Palette((byte)index) : null,
            // 38:2:space:r:g:b, or 38:2:r:g:b where the colour space is left out.
            2 when count >= 6 => Rgb(Number(field[parts[3]]), Number(field[parts[4]]), Number(field[parts[5]])),
            2 when count == 5 => Rgb(Number(field[parts[2]]), Number(field[parts[3]]), Number(field[parts[4]])),
            _ => null,
        };
        if (color is not { } chosen) return pen;
        return code switch
        {
            38 => pen with { Foreground = chosen },
            48 => pen with { Background = chosen },
            _  => pen,   // 58, the underline's own colour: underlines are drawn in the text's colour
        };
    }

    private static TerminalColor? Rgb(int r, int g, int b)
        => r is >= 0 and <= 255 && g is >= 0 and <= 255 && b is >= 0 and <= 255 ? TerminalColor.Rgb((byte)r, (byte)g, (byte)b) : null;

    /// <summary>A parameter's number: 0 when it is empty, -1 when it is not a number.</summary>
    private static int Number(ReadOnlySpan<char> field)
    {
        if (field.IsEmpty) return 0;
        int value = 0;
        foreach (var ch in field)
        {
            if (!char.IsAsciiDigit(ch)) return -1;
            value = Math.Min(65535, value * 10 + (ch - '0'));
        }
        return value;
    }
}
