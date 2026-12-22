using System.Text;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// The words a document's body reads as, for whatever wants them without drawing them — a search, a count, the assistant: each paragraph a
/// line, the cells of a table's row apart by tabs, a tab and a break inside a paragraph as themselves. Words a change took out and a field's
/// instruction are not read; what a change put in is.
/// </summary>
internal static class DocxWords
{
    /// <summary>The words of <paramref name="package"/>, read as it was parsed.</summary>
    public static string Of(ContentNode package)
    {
        var named = DocxNaming.Instance.Run(package);
        if (DocxParts.Find(named, DocxParts.MainDocument(named)) is not { } document) return string.Empty;

        var text = new StringBuilder();
        foreach (var root in DocxParts.Elements(document))
            if (root.Is(DocxSpaces.W, "document") && root.Child(DocxSpaces.W, "body") is { } body)
                Blocks(body, text);

        return text.ToString().TrimEnd('\n');
    }

    /// <summary>The paragraphs and tables <paramref name="holder"/> holds, a line each, into <paramref name="text"/>.</summary>
    public static void Blocks(DocxElement holder, StringBuilder text)
    {
        foreach (var block in holder.Elements())
        {
            if (block.Space != DocxSpaces.W) continue;

            switch (block.Local)
            {
                case "p":
                    Words(block, text);
                    text.Append('\n');
                    break;

                case "tbl":
                    foreach (var row in block.Elements(DocxSpaces.W, "tr"))
                    {
                        var first = true;
                        foreach (var cell in row.Elements(DocxSpaces.W, "tc"))
                        {
                            if (!first) text.Append('\t');
                            first = false;

                            var inside = new StringBuilder();
                            Blocks(cell, inside);
                            text.Append(inside.ToString().TrimEnd('\n').Replace('\n', ' '));
                        }

                        text.Append('\n');
                    }

                    break;

                // What holds blocks without being one: content controls, inserted and moved blocks, custom markup.
                case "sdt" when block.Child(DocxSpaces.W, "sdtContent") is { } content:
                    Blocks(content, text);
                    break;

                case "ins" or "moveTo" or "customXml" or "smartTag":
                    Blocks(block, text);
                    break;
            }
        }
    }

    /// <summary>The words of a paragraph, or of whatever holds runs, as a reader reads them, into <paramref name="text"/>.</summary>
    internal static void Said(DocxElement holder, StringBuilder text) => Words(holder, text);

    /// <summary>The words of a paragraph, or of whatever holds runs, into <paramref name="text"/>.</summary>
    private static void Words(DocxElement holder, StringBuilder text)
    {
        foreach (var piece in holder.Elements())
        {
            if (piece.Space != DocxSpaces.W) continue;

            switch (piece.Local)
            {
                case "t": text.Append(piece.Content()); break;
                case "tab" or "ptab" when holder.Local == "r": text.Append('\t'); break;
                case "br" or "cr": text.Append('\n'); break;
                case "noBreakHyphen": text.Append('\u2011'); break;
                case "softHyphen": break;
                case "sym" when piece.Attribute(DocxSpaces.W, "char") is { } code && int.TryParse(code, System.Globalization.NumberStyles.HexNumber, null, out var symbol):
                    text.Append((char)(symbol >= 0xF000 ? symbol - 0xF000 : symbol));
                    break;

                // What a change took out, and how a field is told what to show, are not read.
                case "del" or "moveFrom" or "instrText" or "delText" or "pPr" or "rPr": break;

                default: Words(piece, text); break;
            }
        }
    }
}
