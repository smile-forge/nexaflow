using System.Globalization;
using System.Text;

namespace Nexaflow.Markdown.Docx;

/// <summary>One level of a list (<c>w:lvl</c>): where it counts from, how a number is written, what its label says, and how its paragraphs are set.</summary>
internal sealed record DocxListLevel(int Level, int Start, string Format, string Text, string Justification, string Suffix, bool Legal,
                                     int? Restart, DocxParagraphLook? Paragraph, DocxRunLook? Run, string? PictureBullet, string? Style)
{
    public static DocxListLevel Of(DocxElement level) => new(
        DocxValues.Integer(level.Attribute(DocxSpaces.W, "ilvl")) ?? 0,
        DocxValues.Integer(DocxValues.Val(level.Child(DocxSpaces.W, "start"))) ?? 0,
        DocxValues.Val(level.Child(DocxSpaces.W, "numFmt")) ?? "decimal",
        DocxValues.Val(level.Child(DocxSpaces.W, "lvlText")) ?? string.Empty,
        DocxValues.Val(level.Child(DocxSpaces.W, "lvlJc")) ?? "left",
        DocxValues.Val(level.Child(DocxSpaces.W, "suff")) ?? "tab",
        DocxValues.Switch(level.Child(DocxSpaces.W, "isLgl")) == true,
        DocxValues.Integer(DocxValues.Val(level.Child(DocxSpaces.W, "lvlRestart"))),
        DocxParagraphLook.Of(level.Child(DocxSpaces.W, "pPr")),
        DocxRunLook.Of(level.Child(DocxSpaces.W, "rPr")),
        DocxValues.Val(level.Child(DocxSpaces.W, "lvlPicBulletId")),
        DocxValues.Val(level.Child(DocxSpaces.W, "pStyle")));
}

/// <summary>
/// A document's lists (<c>w:numbering</c>): each list a paragraph names (<c>w:num</c>) and the definition it is an instance of
/// (<c>w:abstractNum</c>), with the levels it overrides — and how a level's label comes out for the counts it stands at.
/// </summary>
internal sealed class DocxNumbering
{
    private readonly Dictionary<int, (int Abstract, Dictionary<int, (int? Start, DocxListLevel? Level)> Overrides)> _lists = [];
    private readonly Dictionary<int, Dictionary<int, DocxListLevel>> _definitions = [];
    private readonly Dictionary<int, string?> _styleLinks = [];
    private readonly Dictionary<string, int> _linkedStyles = new(StringComparer.Ordinal);

    public static DocxNumbering None { get; } = Of(null, DocxStyles.None);

    /// <summary>The pictures bulleted levels name, by id.</summary>
    public IReadOnlyDictionary<string, DocxElement> PictureBullets { get; private init; } = new Dictionary<string, DocxElement>();

    public static DocxNumbering Of(DocxElement? numbering, DocxStyles styles)
    {
        var bullets = new Dictionary<string, DocxElement>(StringComparer.Ordinal);
        foreach (var bullet in numbering?.Elements(DocxSpaces.W, "numPicBullet") ?? [])
            if (bullet.Attribute(DocxSpaces.W, "numPicBulletId") is { } id) bullets[id] = bullet;

        var read = new DocxNumbering { PictureBullets = bullets };

        foreach (var definition in numbering?.Elements(DocxSpaces.W, "abstractNum") ?? [])
        {
            if (DocxValues.Integer(definition.Attribute(DocxSpaces.W, "abstractNumId")) is not { } id) continue;

            var levels = new Dictionary<int, DocxListLevel>();
            foreach (var level in definition.Elements(DocxSpaces.W, "lvl").Select(DocxListLevel.Of)) levels[level.Level] = level;

            read._definitions[id] = levels;
            read._styleLinks[id] = DocxValues.Val(definition.Child(DocxSpaces.W, "numStyleLink"));
            if (DocxValues.Val(definition.Child(DocxSpaces.W, "styleLink")) is { } link) read._linkedStyles[link] = id;
        }

        foreach (var list in numbering?.Elements(DocxSpaces.W, "num") ?? [])
        {
            if (DocxValues.Integer(list.Attribute(DocxSpaces.W, "numId")) is not { } id) continue;

            var overrides = new Dictionary<int, (int?, DocxListLevel?)>();
            foreach (var over in list.Elements(DocxSpaces.W, "lvlOverride"))
                if (DocxValues.Integer(over.Attribute(DocxSpaces.W, "ilvl")) is { } level)
                    overrides[level] = (DocxValues.Integer(DocxValues.Val(over.Child(DocxSpaces.W, "startOverride"))),
                                        over.Child(DocxSpaces.W, "lvl") is { } written ? DocxListLevel.Of(written) : null);

            read._lists[id] = (DocxValues.Integer(DocxValues.Val(list.Child(DocxSpaces.W, "abstractNumId"))) ?? -1, overrides);
        }

        read._styles = styles;
        return read;
    }

    private DocxStyles _styles = DocxStyles.None;

    /// <summary>The definition list <paramref name="list"/> is an instance of — followed through a numbering style to the one it links to.</summary>
    public int? DefinitionOf(int list)
    {
        if (!_lists.TryGetValue(list, out var instance)) return null;

        var definition = instance.Abstract;
        for (var hops = 0; hops < 4 && _styleLinks.GetValueOrDefault(definition) is { } style; hops++)
        {
            if (_linkedStyles.TryGetValue(style, out var linked)) { definition = linked; continue; }

            // A numbering style names its list in its own paragraph properties.
            if (_styles.ParagraphStyle(style).Paragraph?.NumberingId is { } styled && _lists.TryGetValue(styled, out var through))
                definition = through.Abstract;
            else break;
        }

        return definition;
    }

    /// <summary>Level <paramref name="level"/> of list <paramref name="list"/>, with whatever the list overrides of it — or null.</summary>
    public DocxListLevel? Level(int list, int level)
    {
        if (!_lists.TryGetValue(list, out var instance)) return null;

        DocxListLevel? read = null;
        if (DefinitionOf(list) is { } definition && _definitions.TryGetValue(definition, out var levels)) levels.TryGetValue(level, out read);

        if (instance.Overrides.TryGetValue(level, out var over))
        {
            if (over.Level is { } replaced) read = replaced;
            if (over.Start is { } start && read is not null) read = read with { Start = start };
        }

        return read;
    }

    /// <summary>Whether list <paramref name="list"/> starts its level <paramref name="level"/> again where it is first used — an override of its start.</summary>
    public bool Restarts(int list, int level) => _lists.TryGetValue(list, out var instance) && instance.Overrides.TryGetValue(level, out var over) && over.Start is not null;

    /// <summary>
    /// The label of <paramref name="level"/> standing at <paramref name="counts"/> — the count of every level down to it: its text with each
    /// <c>%n</c> written as level n's count in level n's format (or in Arabic numerals, for a legal list).
    /// </summary>
    public string Label(int list, DocxListLevel level, IReadOnlyList<int> counts)
    {
        var text = level.Text;
        var label = new StringBuilder(text.Length + 8);

        for (var at = 0; at < text.Length; at++)
        {
            if (text[at] == '%' && at + 1 < text.Length && text[at + 1] is >= '1' and <= '9')
            {
                var named = text[at + 1] - '1';
                at++;
                if (named >= counts.Count) continue;

                var format = named == level.Level ? level.Format : Level(list, named)?.Format ?? "decimal";
                label.Append(Written(counts[named], level.Legal && format != "none" ? "decimal" : format));
                continue;
            }

            label.Append(text[at]);
        }

        return label.ToString();
    }

    /// <summary><paramref name="count"/> written in the numbering format <paramref name="format"/>.</summary>
    public static string Written(int count, string format) => format switch
    {
        "none" => string.Empty,
        "bullet" => string.Empty,
        "decimal" => count.ToString(CultureInfo.InvariantCulture),
        "decimalZero" => count.ToString("00", CultureInfo.InvariantCulture),
        "upperRoman" => Roman(count),
        "lowerRoman" => Roman(count).ToLowerInvariant(),
        "upperLetter" => Letters(count),
        "lowerLetter" => Letters(count).ToLowerInvariant(),
        "ordinal" => count + Ordinal(count),
        "cardinalText" => Words.Cardinal(count, capital: true),
        "ordinalText" => Words.Ordinal(count, capital: true),
        "decimalEnclosedCircle" when count is >= 1 and <= 20 => char.ConvertFromUtf32(0x2460 + count - 1),
        "decimalEnclosedParen" when count is >= 1 and <= 20 => char.ConvertFromUtf32(0x2474 + count - 1),
        "decimalEnclosedFullstop" when count is >= 1 and <= 20 => char.ConvertFromUtf32(0x2488 + count - 1),
        "decimalFullWidth" or "decimalFullWidth2" => string.Concat(count.ToString(CultureInfo.InvariantCulture).Select(digit => (char)(digit - '0' + 0xFF10))),
        "hex" => count.ToString("X", CultureInfo.InvariantCulture),
        "chicago" => Chicago(count),
        "ideographDigital" or "japaneseDigitalTenThousand" => string.Concat(count.ToString(CultureInfo.InvariantCulture).Select(digit => "\u3007\u4E00\u4E8C\u4E09\u56DB\u4E94\u516D\u4E03\u516B\u4E5D"[digit - '0'])),
        "chineseCounting" or "japaneseCounting" or "ideographTraditional" or "chineseCountingThousand" => Ideographic(count),
        "russianLower" => Alphabet(count, "\u0430\u0431\u0432\u0433\u0434\u0435\u0436\u0437\u0438\u043A\u043B\u043C\u043D\u043E\u043F\u0440\u0441\u0442\u0443\u0444\u0445\u0446\u0447\u0448\u0449\u044D\u044E\u044F"),
        "russianUpper" => Alphabet(count, "\u0410\u0411\u0412\u0413\u0414\u0415\u0416\u0417\u0418\u041A\u041B\u041C\u041D\u041E\u041F\u0420\u0421\u0422\u0423\u0424\u0425\u0426\u0427\u0428\u0429\u042D\u042E\u042F"),
        "hebrew2" => Alphabet(count, "\u05D0\u05D1\u05D2\u05D3\u05D4\u05D5\u05D6\u05D7\u05D8\u05D9\u05DB\u05DC\u05DE\u05E0\u05E1\u05E2\u05E4\u05E6\u05E7\u05E8\u05E9\u05EA"),
        "arabicAlpha" => Alphabet(count, "\u0623\u0628\u062A\u062B\u062C\u062D\u062E\u062F\u0630\u0631\u0632\u0633\u0634\u0635\u0636\u0637\u0638\u0639\u063A\u0641\u0642\u0643\u0644\u0645\u0646\u0647\u0648\u064A"),
        "thaiLetters" => Alphabet(count, "\u0E01\u0E02\u0E04\u0E07\u0E08\u0E09\u0E0A\u0E0B\u0E0C\u0E0D\u0E0E\u0E0F\u0E10\u0E11\u0E12\u0E13\u0E14\u0E15\u0E16\u0E17\u0E18\u0E19\u0E1A\u0E1B\u0E1C\u0E1D\u0E1E\u0E1F\u0E20\u0E21\u0E22\u0E23\u0E25\u0E27\u0E28\u0E29\u0E2A\u0E2B\u0E2C\u0E2D\u0E2E"),
        _ => count.ToString(CultureInfo.InvariantCulture),
    };

    private static string Roman(int count)
    {
        if (count <= 0) return count.ToString(CultureInfo.InvariantCulture);

        ReadOnlySpan<(int Worth, string Sign)> numerals = [(1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")];
        var text = new StringBuilder();
        foreach (var (worth, sign) in numerals)
            while (count >= worth)
            {
                text.Append(sign);
                count -= worth;
            }

        return text.ToString();
    }

    /// <summary>A, B … Z, AA, BB … ZZ, AAA — Word's letters, which repeat the letter rather than count in base 26.</summary>
    private static string Letters(int count) => count <= 0 ? string.Empty : new string((char)('A' + ((count - 1) % 26)), ((count - 1) / 26) + 1);

    private static string Alphabet(int count, string letters) =>
        count <= 0 ? string.Empty : new string(letters[(count - 1) % letters.Length], ((count - 1) / letters.Length) + 1);

    private static string Chicago(int count)
    {
        ReadOnlySpan<char> signs = ['*', '\u2020', '\u2021', '\u00A7'];
        return count <= 0 ? string.Empty : new string(signs[(count - 1) % 4], ((count - 1) / 4) + 1);
    }

    private static string Ordinal(int count) => (count % 100) is 11 or 12 or 13 ? "th" : (count % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };

    private static string Ideographic(int count)
    {
        const string digits = "\u96F6\u4E00\u4E8C\u4E09\u56DB\u4E94\u516D\u4E03\u516B\u4E5D";
        if (count < 10) return digits[Math.Max(0, count)].ToString();
        if (count < 20) return "\u5341" + (count % 10 == 0 ? string.Empty : digits[count % 10].ToString());
        if (count < 100) return digits[count / 10] + "\u5341" + (count % 10 == 0 ? string.Empty : digits[count % 10].ToString());

        return count.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Numbers as English writes them in words — what <c>cardinalText</c> and <c>ordinalText</c> lists count in.</summary>
    internal static class Words
    {
        private static readonly string[] Ones = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
        private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];
        private static readonly Dictionary<string, string> Nth = new(StringComparer.Ordinal)
        {
            ["one"] = "first", ["two"] = "second", ["three"] = "third", ["five"] = "fifth", ["eight"] = "eighth", ["nine"] = "ninth", ["twelve"] = "twelfth",
        };

        public static string Cardinal(int count, bool capital) => Capital(Said(count), capital);

        public static string Ordinal(int count, bool capital)
        {
            var said = Said(count);
            var cut = Math.Max(said.LastIndexOf(' '), said.LastIndexOf('-')) + 1;
            var last = said[cut..];
            var nth = Nth.TryGetValue(last, out var irregular) ? irregular : last.EndsWith('y') ? last[..^1] + "ieth" : last + "th";

            return Capital(said[..cut] + nth, capital);
        }

        private static string Said(int count)
        {
            if (count < 0) return "minus " + Said(-count);
            if (count < 20) return Ones[count];
            if (count < 100) return Tens[count / 10] + (count % 10 == 0 ? string.Empty : "-" + Ones[count % 10]);
            if (count < 1000) return Ones[count / 100] + " hundred" + (count % 100 == 0 ? string.Empty : " and " + Said(count % 100));
            if (count < 1000000) return Said(count / 1000) + " thousand" + (count % 1000 == 0 ? string.Empty : (count % 1000 < 100 ? " and " : " ") + Said(count % 1000));

            return Said(count / 1000000) + " million" + (count % 1000000 == 0 ? string.Empty : " " + Said(count % 1000000));
        }

        private static string Capital(string text, bool capital) => capital && text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text;
    }
}
