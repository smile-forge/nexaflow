namespace Nexaflow.Fonts;

/// <summary>
/// How tall a line of a face stands, in ems, as DirectWrite and Word measure it: how far it reaches above and below its baseline, and the gap
/// it asks for besides. A renderer shares the gap out as it stands its lines — WPF half above and half below, Word all of it above.
/// </summary>
/// <param name="Ascent">How far above the baseline it reaches.</param>
/// <param name="Descent">How far below.</param>
/// <param name="Gap">The room it asks for between its lines besides.</param>
public readonly record struct FontLineMetrics(double Ascent, double Descent, double Gap)
{
    /// <summary>
    /// What a face's <c>head</c>, <c>hhea</c> and <c>OS/2</c> tables say: the typographic ascender, descender and line gap where the face asks to
    /// be measured by them (its <c>USE_TYPO_METRICS</c> bit), and otherwise its Windows ascent and descent, with as line gap whatever its
    /// horizontal header's ascender, descender and gap reach past them; the horizontal header alone where it has no OS/2 table. Null where none
    /// of them says.
    /// </summary>
    public static FontLineMetrics? Read(ReadOnlySpan<byte> head, ReadOnlySpan<byte> hhea, ReadOnlySpan<byte> os2)
    {
        if (!HeadFields.HasUnitsPerEm(head)) return null;

        var em = (double)HeadFields.UnitsPerEm(head);
        if (em == 0) return null;

        (int Ascent, int Descent, int Gap)? horizontal = null;
        if (HheaFields.HasLineGap(hhea)) horizontal = (HheaFields.Ascender(hhea), -HheaFields.Descender(hhea), HheaFields.LineGap(hhea));

        if (Os2Fields.HasWindowsMetrics(os2))
        {
            var typoAscent = Os2Fields.TypoAscender(os2);
            var typoDescent = -Os2Fields.TypoDescender(os2);
            if ((Os2Fields.Selection(os2) & Os2Fields.UseTypoMetrics) != 0 && typoAscent + typoDescent > 0)
                return new FontLineMetrics(typoAscent / em, typoDescent / em, Os2Fields.TypoLineGap(os2) / em);

            var winAscent = Os2Fields.WinAscent(os2);
            var winDescent = Os2Fields.WinDescent(os2);
            if (winAscent + winDescent > 0)
            {
                var past = horizontal is { } header ? Math.Max(0, header.Ascent + header.Descent + header.Gap - (winAscent + winDescent)) : 0;
                return new FontLineMetrics(winAscent / em, winDescent / em, past / em);
            }
        }

        return horizontal is { } only && only.Ascent + only.Descent > 0 ? new FontLineMetrics(only.Ascent / em, only.Descent / em, only.Gap / em) : null;
    }
}

