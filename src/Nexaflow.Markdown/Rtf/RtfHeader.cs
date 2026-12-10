using System.Text;

namespace Nexaflow.Markdown.Rtf;

/// <summary>
/// What an RTF document's head names, and where a piece written into the document names more: the fonts its <c>\fonttbl</c> numbers and
/// the colours its <c>\colortbl</c> lists, with the place before each table's closing brace — or, for a table the document does not have,
/// the place one goes. What a paste written as RTF (<see cref="RtfWriter.Fragment"/>) needs to use the document's own numbers for the
/// faces and colours it shares with it, and to add the ones it does not.
/// </summary>
public sealed class RtfHeader
{
    private RtfHeader(IReadOnlyList<(int Number, string Name)> fonts, int? fontsEnd, IReadOnlyList<uint?> colours, int? coloursEnd, int tablesAt)
    {
        Fonts = fonts;
        FontsEnd = fontsEnd;
        Colours = colours;
        ColoursEnd = coloursEnd;
        TablesAt = tablesAt;
    }

    /// <summary>Each font the document numbers, by its number and its name.</summary>
    public IReadOnlyList<(int Number, string Name)> Fonts { get; }

    /// <summary>Where the font table's closing brace is — where a font is added; null where the document has no font table.</summary>
    public int? FontsEnd { get; }

    /// <summary>Each colour the document lists, in order — the colour's number is its place — null for the reader's own (<c>;</c> alone).</summary>
    public IReadOnlyList<uint?> Colours { get; }

    /// <summary>Where the colour table's closing brace is — where a colour is added; null where the document has no colour table.</summary>
    public int? ColoursEnd { get; }

    /// <summary>Where a table the document does not have goes: after the font table where it has one, else after the words naming the format.</summary>
    public int TablesAt { get; }

    /// <summary>What <paramref name="source"/>'s head names — read no further than its body's first words.</summary>
    public static RtfHeader Read(string source)
    {
        var fonts = new List<(int, string)>();
        var colours = new List<uint?>();
        int? fontsEnd = null, coloursEnd = null;
        int? tablesAfter = null;
        var afterOpening = OpeningEnd(source);

        var depth = 0;
        var table = Table.None;
        var tableDepth = 0;
        int font = -1, red = 0, green = 0, blue = 0;
        var coloured = false;
        var name = new StringBuilder();

        foreach (var token in RtfTokenizer.From(source, 0))
        {
            switch (token.Kind)
            {
                case RtfTokenKind.Open:
                    depth++;
                    continue;

                case RtfTokenKind.Close:
                    if (table != Table.None && depth == tableDepth)
                    {
                        if (table == Table.Fonts)
                        {
                            Named();
                            fontsEnd = token.Start;
                        }
                        else
                        {
                            coloursEnd = token.Start;
                        }

                        table = Table.None;
                        tablesAfter = token.End;
                    }
                    else if (table == Table.Fonts && depth == tableDepth + 1)
                    {
                        Named();
                    }

                    depth--;
                    if (depth == 0) return Made();
                    continue;

                case RtfTokenKind.Word when table == Table.None:
                    if (depth == 2 && token.Is("fonttbl")) (table, tableDepth) = (Table.Fonts, 2);
                    else if (depth == 2 && token.Is("colortbl")) (table, tableDepth) = (Table.Colours, 2);
                    else if (depth == 1 && token.Name is "pard" or "par" or "plain" or "sectd") return Made();
                    else if (depth == 1 && tablesAfter is null) afterOpening = token.End;
                    continue;

                case RtfTokenKind.Word when table == Table.Fonts:
                    if (token.Is("f") && token.Parameter is { } number) font = number;
                    continue;

                case RtfTokenKind.Word when table == Table.Colours:
                    if (token.Is("red")) (red, coloured) = (token.Parameter ?? 0, true);
                    else if (token.Is("green")) (green, coloured) = (token.Parameter ?? 0, true);
                    else if (token.Is("blue")) (blue, coloured) = (token.Parameter ?? 0, true);
                    continue;

                case RtfTokenKind.Text when table == Table.Fonts && depth <= tableDepth + 1:
                    foreach (var c in source.AsSpan(token.Start, token.Length))
                    {
                        if (c == ';') Named();
                        else name.Append(c);
                    }

                    continue;

                case RtfTokenKind.Hex when table == Table.Fonts && depth <= tableDepth + 1 && token.Parameter is { } value:
                    name.Append((char)value);
                    continue;

                case RtfTokenKind.Text when table == Table.Colours:
                    foreach (var c in source.AsSpan(token.Start, token.Length))
                    {
                        if (c != ';') continue;

                        colours.Add(coloured ? 0xFF000000u | (uint)(red << 16) | (uint)(green << 8) | (uint)blue : null);
                        (red, green, blue, coloured) = (0, 0, 0, false);
                    }

                    continue;

                case RtfTokenKind.Text when table == Table.None && depth == 1 && !source.AsSpan(token.Start, token.Length).IsWhiteSpace():
                    return Made();
            }
        }

        return Made();

        void Named()
        {
            if (font >= 0 && name.ToString().Trim() is { Length: > 0 } named) fonts.Add((font, named));
            font = -1;
            name.Clear();
        }

        RtfHeader Made()
        {
            // Where no table closed, a table goes after the words the document opens with, naming its format.
            return new RtfHeader(fonts, fontsEnd, colours, coloursEnd, tablesAfter ?? afterOpening);
        }
    }

    /// <summary>Where <c>{\rtf1</c> and its space end — the least a document opens with.</summary>
    private static int OpeningEnd(string source) =>
        RtfTokenizer.From(source, 0).Skip(1).FirstOrDefault() is { Kind: RtfTokenKind.Word } first ? first.End : Math.Min(1, source.Length);

    private enum Table
    {
        None,
        Fonts,
        Colours,
    }
}

