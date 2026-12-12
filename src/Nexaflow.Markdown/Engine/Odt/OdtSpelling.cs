using System.Globalization;
using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Odt.Stages;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Engine.Odt;

/// <summary>
/// How an OpenDocument spells what a reader writes in a paragraph — the parser's write half (R9). A character XML reserves is written as
/// its reference; a tab as <c>text:tab</c>; a line broken as <c>text:line-break</c>; a space ODF would not draw — at a paragraph's start or
/// end, or after another — as <c>text:s</c>; a paragraph ended by closing every element open at the caret, up to the paragraph or the list
/// item holding it, and opening each again, carrying nothing that names one element alone.
/// </summary>
internal sealed class OdtSpelling : ITranspile
{
    private OdtSpelling() { }

    /// <summary>The character a line broken inside a paragraph is written as while it is being written: a line separator.</summary>
    public const char LineBreak = '\u2028';

    /// <summary>
    /// <paramref name="words"/> spelled to be written at <paramref name="at"/> in the document <paramref name="root"/> reads — or null where
    /// <paramref name="at"/> stands in no paragraph, and there is nowhere for words to go.
    /// </summary>
    public static string? Spelled(ContentPart root, int at, string words)
    {
        var path = OdtDrawn.Path(root, at);
        var paragraph = path.FindLastIndex(OdtDrawn.IsParagraph);
        if (paragraph < 0) return null;

        var spelled = new StringBuilder(words.Length + 16);
        var afterSpace = DrawnBefore(root, at, path[paragraph]) is not { } before || before is ' ' or '\t' or LineBreak;
        var next = DrawnAfter(root, at, path[paragraph]);

        for (var index = 0; index < words.Length;)
        {
            var c = words[index];

            switch (c)
            {
                case '\n':
                    spelled.Append(Ended(path, paragraph));
                    afterSpace = true;
                    index++;
                    continue;

                case '\r':
                    index++;
                    continue;

                case '\t':
                    spelled.Append(Tag(path, "tab"));
                    afterSpace = true;
                    index++;
                    continue;

                case LineBreak:
                    spelled.Append(Tag(path, "line-break"));
                    afterSpace = true;
                    index++;
                    continue;

                case ' ':
                {
                    var end = index;
                    while (end < words.Length && words[end] == ' ') end++;

                    var following = end < words.Length ? words[end] : next;
                    var plain = !afterSpace && following is { } after && !char.IsWhiteSpace(after) && after != LineBreak && words[end..].IndexOf('\n') != 0;

                    if (plain)
                    {
                        spelled.Append(' ');
                        if (end - index > 1) spelled.Append(Spaces(path, end - index - 1));
                    }
                    else
                    {
                        spelled.Append(Spaces(path, end - index));
                    }

                    afterSpace = true;
                    index = end;
                    continue;
                }
            }

            // XML holds no control character but these; one pasted from elsewhere is left out.
            if (char.IsControl(c)) { index++; continue; }

            spelled.Append(c switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", _ => c.ToString() });
            afterSpace = false;
            index++;
        }

        return spelled.ToString();
    }

    /// <summary>One space written as ODF writes a space it always draws.</summary>
    public static string Space(int count) => count <= 1 ? "<text:s/>" : $"<text:s text:c=\"{count.ToString(CultureInfo.InvariantCulture)}\"/>";

    /// <summary>A value escaped for an attribute in double quotes.</summary>
    public static string Attribute(string value) =>
        value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal);

    /// <summary>Spaces written as <c>text:s</c> with the prefix the paragraph's own tag is written with.</summary>
    private static string Spaces(List<ContentPart> path, int count)
    {
        var prefix = Prefix(path);
        return count <= 1 ? $"<{prefix}:s/>" : $"<{prefix}:s {prefix}:c=\"{count.ToString(CultureInfo.InvariantCulture)}\"/>";
    }

    private static string Tag(List<ContentPart> path, string local) => $"<{Prefix(path)}:{local}/>";

    /// <summary>The prefix the paragraph holding the caret binds the text namespace to, as its own tag is written.</summary>
    private static string Prefix(List<ContentPart> path)
    {
        var paragraph = path.Last(OdtDrawn.IsParagraph);
        var name = OdtDrawn.Tags(paragraph).Open?.Children.FirstOrDefault(child => child.Kind == OdtKinds.Name)?.Text ?? "text:p";

        return name.Contains(':') ? name[..name.IndexOf(':')] : "text";
    }

    /// <summary>
    /// What ends the paragraph at the caret and begins the next: every element open there closed, innermost first — up to the paragraph, or
    /// the list item holding it — and each opened again, outermost first, carrying nothing that names one element alone.
    /// </summary>
    private static string Ended(List<ContentPart> path, int paragraph)
    {
        var from = paragraph;
        if (paragraph > 0 && path[paragraph - 1].Node is OdtElementNode item && (item.Is(Text.ListItem) || item.Is(Text.ListHeader))) from = paragraph - 1;

        var ended = new StringBuilder();

        for (var at = path.Count - 1; at >= from; at--)
            ended.Append(OdtDrawn.Tags(path[at]).Close?.Print() ?? $"</{Written(path[at])}>");

        for (var at = from; at < path.Count; at++) ended.Append(Reopened(path[at]));

        return ended.ToString();
    }

    /// <summary>An element's name as its tag writes it.</summary>
    private static string Written(ContentPart element) =>
        OdtDrawn.Tags(element).Open?.Children.FirstOrDefault(child => child.Kind == OdtKinds.Name)?.Text ?? "text:span";

    /// <summary>What names one element alone: its id, and where a list item says it starts its numbering.</summary>
    private static readonly string[] Unique = ["id", "start-value", "restart-numbering"];

    /// <summary>An element's opening tag as written, without what names it alone.</summary>
    private static string Reopened(ContentPart element)
    {
        if (OdtDrawn.Tags(element).Open is not { } open) return $"<{Written(element)}>";

        var tag = new StringBuilder(open.Length);
        var closer = OdtDrawn.Shut(element);

        foreach (var child in open.Children)
        {
            if (child.Derived) continue;

            if (child.Kind == OdtKinds.Attribute && child.Children.FirstOrDefault(part => part.Kind == OdtKinds.Name)?.Text is { } name
                && Unique.Contains(name.Contains(':') ? name[(name.IndexOf(':') + 1)..] : name))
                continue;

            // One written shut is opened again as the paragraph it is, so what follows it is in it.
            tag.Append(ReferenceEquals(child, closer) ? ">" : child.Print());
        }

        return tag.ToString();
    }

    /// <summary>The character drawn just before <paramref name="at"/> in <paramref name="paragraph"/>, or null at its start.</summary>
    internal static char? DrawnBefore(ContentPart root, int at, ContentPart paragraph)
    {
        foreach (var piece in OdtDrawn.Within(root, paragraph.Start, at).AsEnumerable().Reverse())
        {
            if (piece.Kind is OdtPieceKind.Mark or OdtPieceKind.Stop || piece.Start >= at || !Within(piece.Part, paragraph)) continue;

            var reads = piece.Kind == OdtPieceKind.Letters ? piece.Reads[..Math.Min(at - piece.Start, piece.Reads.Length)] : piece.Reads;
            if (reads.Length > 0) return reads[^1];
        }

        return null;
    }

    /// <summary>The character drawn just after <paramref name="at"/> in <paramref name="paragraph"/>, or null at its end.</summary>
    private static char? DrawnAfter(ContentPart root, int at, ContentPart paragraph)
    {
        foreach (var piece in OdtDrawn.Within(root, at, paragraph.End))
        {
            if (piece.Kind is OdtPieceKind.Mark or OdtPieceKind.Stop || piece.End <= at || !Within(piece.Part, paragraph)) continue;

            var reads = piece.Kind == OdtPieceKind.Letters ? piece.Reads[Math.Max(at - piece.Start, 0)..] : piece.Reads;
            if (reads.Length > 0) return reads[0];
        }

        return null;
    }

    private static bool Within(ContentPart part, ContentPart holder)
    {
        for (var up = part.Parent; up is not null; up = up.Parent)
            if (up == holder) return true;

        return false;
    }
}
