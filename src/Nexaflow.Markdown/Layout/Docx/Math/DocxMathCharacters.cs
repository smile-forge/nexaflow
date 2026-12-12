namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// What the characters of a formula are drawn as and what each is to the room round it: a letter as the Mathematical Alphanumeric Symbols
/// (U+1D400–U+1D7FF) write it in the style and alphabet its run asks for — italic, as Word sets a letter that asks for nothing — and each
/// character's class, as Word's spacing reads it.
/// </summary>
internal static class DocxMathCharacters
{
    /// <summary>The alphabets the Mathematical Alphanumeric Symbols write letters in.</summary>
    private enum Alphabet
    {
        Upright,
        Bold,
        Italic,
        BoldItalic,
        Script,
        BoldScript,
        Fraktur,
        BoldFraktur,
        DoubleStruck,
        SansSerif,
        SansSerifBold,
        SansSerifItalic,
        SansSerifBoldItalic,
        Monospace,
    }

    /// <summary>
    /// <paramref name="codepoint"/> as a run whose maths style is <paramref name="style"/> (<c>p</c>, <c>b</c>, <c>i</c>, <c>bi</c> or null for
    /// the usual) and alphabet <paramref name="script"/> (<c>roman</c>, <c>script</c>, <c>fraktur</c>, <c>double-struck</c>, <c>sans-serif</c>,
    /// <c>monospace</c> or null for roman) draws it: where the style says nothing, Latin letters, small Greek letters and the partial
    /// differential slanted and everything else upright.
    /// </summary>
    public static int Styled(int codepoint, string? style, string? script)
    {
        var letter = Letter(codepoint);
        var smallGreek = codepoint is >= 0x03B1 and <= 0x03C9 or 0x03F5 or 0x03D1 or 0x03F0 or 0x03D5 or 0x03F1 or 0x03D6 or 0x2202 or 0x0131 or 0x0237;

        var slanted = style switch
        {
            "i" or "bi" => true,
            "p" or "b" => false,
            _ => letter || smallGreek,
        };

        var bold = style is "b" or "bi";
        var alphabet = (script ?? "roman") switch
        {
            "script" => bold ? Alphabet.BoldScript : Alphabet.Script,
            "fraktur" => bold ? Alphabet.BoldFraktur : Alphabet.Fraktur,
            "double-struck" => Alphabet.DoubleStruck,
            "monospace" => Alphabet.Monospace,
            "sans-serif" => (bold, slanted) switch
            {
                (true, true) => Alphabet.SansSerifBoldItalic,
                (true, false) => Alphabet.SansSerifBold,
                (false, true) => Alphabet.SansSerifItalic,
                _ => Alphabet.SansSerif,
            },
            _ => (bold, slanted) switch
            {
                (true, true) => Alphabet.BoldItalic,
                (true, false) => Alphabet.Bold,
                (false, true) => Alphabet.Italic,
                _ => Alphabet.Upright,
            },
        };

        if (alphabet == Alphabet.Upright) return codepoint;
        if (letter) return Latin(codepoint, alphabet);
        if (codepoint is >= '0' and <= '9') return Digit(codepoint, alphabet);
        if (codepoint == 0x0131 && alphabet == Alphabet.Italic) return 0x1D6A4;
        if (codepoint == 0x0237 && alphabet == Alphabet.Italic) return 0x1D6A5;
        return Greek(codepoint, alphabet);
    }

    private static bool Letter(int codepoint) => codepoint is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

    private static int Latin(int codepoint, Alphabet alphabet)
    {
        var start = alphabet switch
        {
            Alphabet.Bold => 0x1D400,
            Alphabet.Italic => 0x1D434,
            Alphabet.BoldItalic => 0x1D468,
            Alphabet.Script => 0x1D49C,
            Alphabet.BoldScript => 0x1D4D0,
            Alphabet.Fraktur => 0x1D504,
            Alphabet.DoubleStruck => 0x1D538,
            Alphabet.BoldFraktur => 0x1D56C,
            Alphabet.SansSerif => 0x1D5A0,
            Alphabet.SansSerifBold => 0x1D5D4,
            Alphabet.SansSerifItalic => 0x1D608,
            Alphabet.SansSerifBoldItalic => 0x1D63C,
            Alphabet.Monospace => 0x1D670,
            _ => 0,
        };

        // The letters Unicode wrote in Letterlike Symbols before it had the alphabets leave holes in them, written there instead.
        var hole = (alphabet, (char)codepoint) switch
        {
            (Alphabet.Italic, 'h') => 0x210E,
            (Alphabet.Script, 'B') => 0x212C,
            (Alphabet.Script, 'E') => 0x2130,
            (Alphabet.Script, 'F') => 0x2131,
            (Alphabet.Script, 'H') => 0x210B,
            (Alphabet.Script, 'I') => 0x2110,
            (Alphabet.Script, 'L') => 0x2112,
            (Alphabet.Script, 'M') => 0x2133,
            (Alphabet.Script, 'R') => 0x211B,
            (Alphabet.Script, 'e') => 0x212F,
            (Alphabet.Script, 'g') => 0x210A,
            (Alphabet.Script, 'o') => 0x2134,
            (Alphabet.Fraktur, 'C') => 0x212D,
            (Alphabet.Fraktur, 'H') => 0x210C,
            (Alphabet.Fraktur, 'I') => 0x2111,
            (Alphabet.Fraktur, 'R') => 0x211C,
            (Alphabet.Fraktur, 'Z') => 0x2128,
            (Alphabet.DoubleStruck, 'C') => 0x2102,
            (Alphabet.DoubleStruck, 'H') => 0x210D,
            (Alphabet.DoubleStruck, 'N') => 0x2115,
            (Alphabet.DoubleStruck, 'P') => 0x2119,
            (Alphabet.DoubleStruck, 'Q') => 0x211A,
            (Alphabet.DoubleStruck, 'R') => 0x211D,
            (Alphabet.DoubleStruck, 'Z') => 0x2124,
            _ => 0,
        };

        if (hole != 0) return hole;

        return start + (codepoint >= 'a' ? 26 + (codepoint - 'a') : codepoint - 'A');
    }

    private static int Digit(int codepoint, Alphabet alphabet)
    {
        var start = alphabet switch
        {
            Alphabet.Bold => 0x1D7CE,
            Alphabet.DoubleStruck => 0x1D7D8,
            Alphabet.SansSerif => 0x1D7E2,
            Alphabet.SansSerifBold => 0x1D7EC,
            Alphabet.Monospace => 0x1D7F6,
            _ => 0,
        };

        return start == 0 ? codepoint : start + (codepoint - '0');
    }

    /// <summary>
    /// A Greek letter in the alphabets that write Greek — bold, italic, bold italic and their sans-serif bold forms — each fifty-eight
    /// characters: the capitals with theta's symbol where the capitals leave a hole, nabla, the small letters, then the partial
    /// differential and the letters' variant forms.
    /// </summary>
    private static int Greek(int codepoint, Alphabet alphabet)
    {
        var start = alphabet switch
        {
            Alphabet.Bold => 0x1D6A8,
            Alphabet.Italic => 0x1D6E2,
            Alphabet.BoldItalic => 0x1D71C,
            Alphabet.SansSerifBold => 0x1D756,
            Alphabet.SansSerifBoldItalic => 0x1D790,
            _ => 0,
        };

        if (start == 0) return codepoint;

        var slot = codepoint switch
        {
            >= 0x0391 and <= 0x03A9 and not 0x03A2 => codepoint - 0x0391,
            0x03F4 => 17,
            0x2207 => 25,
            >= 0x03B1 and <= 0x03C9 => 26 + (codepoint - 0x03B1),
            0x2202 => 51,
            0x03F5 => 52,
            0x03D1 => 53,
            0x03F0 => 54,
            0x03D5 => 55,
            0x03F1 => 56,
            0x03D6 => 57,
            _ => -1,
        };

        return slot < 0 ? codepoint : start + slot;
    }

    /// <summary>What <paramref name="codepoint"/> is to the room round it in a formula.</summary>
    public static MathClass ClassOf(int codepoint)
    {
        if (Operators.Contains(codepoint) || Integral(codepoint)) return MathClass.Operator;
        if (Binaries.Contains(codepoint)) return MathClass.Binary;
        if (Relations.Contains(codepoint) || codepoint is >= 0x2190 and <= 0x21FF or >= 0x27F0 and <= 0x27FF or >= 0x2900 and <= 0x297F)
            return MathClass.Relation;
        if (Openings.Contains(codepoint)) return MathClass.Opening;
        if (Closings.Contains(codepoint)) return MathClass.Closing;
        if (codepoint is ',' or ';') return MathClass.Punctuation;

        return MathClass.Ordinary;
    }

    /// <summary>Whether <paramref name="codepoint"/> is an integral — whose limits go where the document's settings put an integral's.</summary>
    public static bool Integral(int codepoint) => codepoint is >= 0x222B and <= 0x2233 or >= 0x2A0B and <= 0x2A1C;

    /// <summary>Whether <paramref name="codepoint"/> is an invisible operator — function application, invisible times, separator or plus — which takes no room.</summary>
    public static bool Invisible(int codepoint) => codepoint is >= 0x2061 and <= 0x2064 or 0x200B;

    private static readonly HashSet<int> Operators =
    [
        0x2211, 0x220F, 0x2210, 0x22C0, 0x22C1, 0x22C2, 0x22C3, 0x2A00, 0x2A01, 0x2A02, 0x2A04, 0x2A06, 0x2A09,
    ];

    private static readonly HashSet<int> Binaries =
    [
        '+', '-', '*', 0x00B1, 0x00D7, 0x00F7, 0x00B7, 0x2212, 0x2213, 0x2214, 0x2216, 0x2217, 0x2218, 0x2219, 0x2227, 0x2228, 0x2229,
        0x222A, 0x2238, 0x2240, 0x228C, 0x228D, 0x228E, 0x2293, 0x2294, 0x2295, 0x2296, 0x2297, 0x2298, 0x2299, 0x229A, 0x229B, 0x229D,
        0x229E, 0x229F, 0x22A0, 0x22A1, 0x22BB, 0x22BC, 0x22C4, 0x22C5, 0x22C6, 0x22C7, 0x22C9, 0x22CA, 0x22CB, 0x22CC, 0x22CE, 0x22CF,
        0x2A2F,
    ];

    private static readonly HashSet<int> Relations =
    [
        '=', '<', '>', ':', 0x2208, 0x2209, 0x220B, 0x220C, 0x221D, 0x2223, 0x2224, 0x2225, 0x2226, 0x2236, 0x2237, 0x223A, 0x223B, 0x223C,
        0x223D, 0x2241, 0x2242, 0x2243, 0x2244, 0x2245, 0x2246, 0x2247, 0x2248, 0x2249, 0x224A, 0x224B, 0x224C, 0x224D, 0x224E, 0x224F,
        0x2250, 0x2251, 0x2252, 0x2253, 0x2254, 0x2255, 0x2256, 0x2257, 0x2258, 0x2259, 0x225A, 0x225B, 0x225C, 0x225D, 0x225E, 0x225F,
        0x2260, 0x2261, 0x2262, 0x2263, 0x2264, 0x2265, 0x2266, 0x2267, 0x2268, 0x2269, 0x226A, 0x226B, 0x226C, 0x226D, 0x226E, 0x226F,
        0x2270, 0x2271, 0x2272, 0x2273, 0x2274, 0x2275, 0x2276, 0x2277, 0x2278, 0x2279, 0x227A, 0x227B, 0x227C, 0x227D, 0x227E, 0x227F,
        0x2280, 0x2281, 0x2282, 0x2283, 0x2284, 0x2285, 0x2286, 0x2287, 0x2288, 0x2289, 0x228A, 0x228B, 0x228F, 0x2290, 0x2291, 0x2292,
        0x22A2, 0x22A3, 0x22A5, 0x22A8, 0x22A9, 0x22AA, 0x22AB, 0x22B2, 0x22B3, 0x22B4, 0x22B5, 0x22C8, 0x22D0, 0x22D1, 0x22D4, 0x22D6,
        0x22D7, 0x22D8, 0x22D9, 0x22DA, 0x22DB, 0x22DC, 0x22DD, 0x22DE, 0x22DF, 0x22E0, 0x22E1, 0x22E2, 0x22E3, 0x22E4, 0x22E5, 0x22E6,
        0x22E7, 0x22E8, 0x22E9, 0x22EA, 0x22EB, 0x22EC, 0x22ED, 0x2A7D, 0x2A7E, 0x2A85, 0x2A86, 0x2A87, 0x2A88, 0x2A89, 0x2A8A, 0x2A95,
        0x2A96, 0x2AAF, 0x2AB0,
    ];

    private static readonly HashSet<int> Openings = ['(', '[', '{', 0x2308, 0x230A, 0x2329, 0x27E6, 0x27E8, 0x27EA, 0x2983, 0x2987];

    private static readonly HashSet<int> Closings = [')', ']', '}', '!', 0x2309, 0x230B, 0x232A, 0x27E7, 0x27E9, 0x27EB, 0x2984, 0x2988];
}
