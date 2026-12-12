using System.Globalization;
using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// Says the label a list or the document's outline gives each paragraph — <c>3.</c>, <c>2.1)</c>, <c>•</c> — and where the label and the
/// words after it stand, counting every list through the document as ODF counts it: a list carrying on another by its id or by carrying on
/// its numbering, an item starting at a number of its own, a level counted afresh when one above it moves on, a heading numbered by the
/// outline. The label hangs on the paragraph's look (<see cref="OdtParagraphLook.Label"/>); a paragraph after the first in an item stands
/// where the item's words do, with no label of its own.
/// </summary>
internal sealed class NumberLists(StageMemory? memory = null) : IAstStage
{
    public string Name => "odt-lists";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not OdtDocumentNode document) return tree;

        var counting = new Counting(document.Sheet, memory);
        var parts = new ContentNode[document.Children.Count];

        for (var at = 0; at < parts.Length; at++)
        {
            var part = document.Children[at];
            parts[at] = part is OdtElementNode root ? counting.Walk(root, OdtDocumentNode.PartOf(root), null) : part;
        }

        return document.With(parts);
    }

    /// <summary>The counters of one list as it runs through the document: a number and whether it has begun, at each level.</summary>
    private sealed class Counters
    {
        public const int Levels = 10;

        private readonly int[] _at = new int[Levels + 1];
        private readonly bool[] _begun = new bool[Levels + 1];

        public int this[int level] => _at[Math.Clamp(level, 1, Levels)];

        /// <summary>Moves <paramref name="level"/> on — to <paramref name="start"/> where an item says, or to <paramref name="first"/> where it begins.</summary>
        public void Advance(int level, int? start, int first)
        {
            level = Math.Clamp(level, 1, Levels);

            _at[level] = start ?? (_begun[level] ? _at[level] + 1 : first);
            _begun[level] = true;

            // Every level beneath it counts afresh.
            for (var below = level + 1; below <= Levels; below++) _begun[below] = false;
        }

        /// <summary>A level above one being counted that has not begun stands at its first number, as ODF numbers a list started deep.</summary>
        public void Begin(int level, int first)
        {
            level = Math.Clamp(level, 1, Levels);
            if (_begun[level]) return;

            _at[level] = first;
            _begun[level] = true;
        }

        /// <summary>Where every level stands, as a value: what a heading numbered from it is kept with.</summary>
        public CountersState State => new([.. _at], [.. _begun]);

        /// <summary>Every level put back where <paramref name="state"/> says.</summary>
        public void Restore(CountersState state)
        {
            state.At.CopyTo(_at, 0);
            state.Begun.CopyTo(_begun, 0);
        }
    }

    /// <summary>Where every level of some counters stands, compared by value.</summary>
    private sealed record CountersState(int[] At, bool[] Begun)
    {
        public bool Equals(CountersState? other) => other is not null && At.AsSpan().SequenceEqual(other.At) && Begun.AsSpan().SequenceEqual(other.Begun);

        public override int GetHashCode() => At.Length;
    }

    /// <summary>What a heading of the document's was numbered with: the sheet, its part, and where the outline stood before it.</summary>
    private sealed record Outlining(OdtStyleSheet Sheet, OdtPart Part, CountersState Before);

    /// <summary>What a heading was numbered as, and where the outline stood once it was.</summary>
    private sealed record Outlined(OdtElementNode Made, CountersState After);

    /// <summary>Where an element stands among lists: the list's counters, its style and the level of the items in it.</summary>
    private sealed record Within(Counters Counters, string? Style, int Level, OdtPart Part);

    private sealed class Counting(OdtStyleSheet sheet, StageMemory? memory)
    {
        private readonly Dictionary<string, Counters> _byId = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Counters> _lastByStyle = new(StringComparer.Ordinal);
        private Counters? _lastList;
        private readonly Counters _outline = new();

        public OdtElementNode Walk(OdtElementNode element, OdtPart part, Within? list)
        {
            // An origin holding nothing this numbers is passed by unwalked, what it holds touching no count — known once for the very piece it is.
            if (element.IsOrigin && list is null && memory is not null)
            {
                if (OdtKept.Recalled<OdtElementNode>(memory, typeof(NumberLists), element, null) is { } unnumbered) return unnumbered;

                if (!Numbers(element))
                {
                    OdtKept.Keep(memory, typeof(NumberLists), element, null, element);
                    return element;
                }
            }

            if (element.Is(Text.H) && list is null) return element.IsOrigin && memory is not null ? KeptOutlined(element, part) : Outlined(element, part);

            var made = element.Is(Text.List) ? Listed(element, part, list)
                : element.Is(Text.NumberedParagraph) ? Numbered(element, part)
                : Children(element, child => Walk(child, part, list));

            return element.IsOrigin && list is null && memory is not null ? Settled(element, made) : made;
        }

        /// <summary>
        /// A heading of the document's numbered by the outline — kept while it is the very heading it was and the outline stands where it stood before
        /// it, the outline then put where numbering it left it.
        /// </summary>
        private OdtElementNode KeptOutlined(OdtElementNode heading, OdtPart part)
        {
            var basis = new Outlining(sheet, part, _outline.State);
            if (OdtKept.Recalled<Outlined>(memory, typeof(NumberLists), heading, basis) is { } kept)
            {
                _outline.Restore(kept.After);
                return kept.Made;
            }

            var made = Outlined(heading, part);
            OdtKept.Keep(memory, typeof(NumberLists), heading, basis, new Outlined(made, _outline.State));
            return made;
        }

        /// <summary>
        /// What an origin holding a list came to, numbered afresh from the counts carried into it — or what it came to last time, the very object,
        /// where it is numbered just as it was: so whatever was kept of it after this stage is found again.
        /// </summary>
        private OdtElementNode Settled(OdtElementNode element, OdtElementNode made)
        {
            if (OdtKept.Recalled<Numbering>(memory, typeof(NumberLists), element, null) is { } kept && Alike(made, kept.Made)) return kept.Made;

            OdtKept.Keep(memory, typeof(NumberLists), element, null, new Numbering(made));
            return made;
        }

        /// <summary>What an origin holding a list was numbered as last.</summary>
        private sealed record Numbering(OdtElementNode Made);

        /// <summary>Whether <paramref name="made"/> is <paramref name="kept"/> over again: the same pieces, every element set and numbered the same.</summary>
        private static bool Alike(ContentNode made, ContentNode kept)
        {
            if (ReferenceEquals(made, kept)) return true;
            if (made.GetType() != kept.GetType() || made.Children.Count != kept.Children.Count || !Equals(made.Held, kept.Held)) return false;
            if (made is OdtElementNode element && !Equals(element.Worked, ((OdtElementNode)kept).Worked)) return false;
            if (made.IsLeaf) return false;

            for (var at = 0; at < made.Children.Count; at++)
                if (!Alike(made.Children[at], kept.Children[at])) return false;

            return true;
        }

        /// <summary>Whether <paramref name="element"/> is, or holds, something this numbers: a list, a numbered paragraph or a heading.</summary>
        private static bool Numbers(OdtElementNode element)
        {
            if (element.Is(Text.List) || element.Is(Text.NumberedParagraph) || element.Is(Text.H)) return true;

            foreach (var child in element.Children)
                if (child is OdtElementNode held && !held.IsDerived && Numbers(held)) return true;

            return false;
        }

        private OdtElementNode Listed(OdtElementNode list, OdtPart part, Within? outer)
        {
            var style = list[Text.StyleName] ?? outer?.Style;
            Counters counters;

            if (outer is not null) counters = outer.Counters;
            else if (list[Text.ContinueList] is { } id && _byId.TryGetValue(id, out var carried)) counters = carried;
            else if (list[Text.ContinueNumbering] == "true" && (style is not null && _lastByStyle.TryGetValue(style, out var same) ? same : _lastList) is { } last) counters = last;
            else counters = new Counters();

            if (outer is null)
            {
                if (list[Xml.Id] is { } own) _byId[own] = counters;
                if (style is not null) _lastByStyle[style] = counters;
                _lastList = counters;
            }

            var within = new Within(counters, style, (outer?.Level ?? 0) + 1, part);

            return Children(list, child => child.Is(Text.ListItem) || child.Is(Text.ListHeader) ? Item(child, within) : Walk(child, part, within));
        }

        private OdtElementNode Item(OdtElementNode item, Within list)
        {
            var header = item.Is(Text.ListHeader);
            var wrapper = item.Elements.FirstOrDefault(child => !child.Is(Text.Number)) is { } opening && opening.Is(Text.List);
            var level = Level(list.Style, list.Part, list.Level);

            if (!header && !wrapper)
            {
                var start = int.TryParse(item[Text.StartValue], out var value) ? value : (int?)null;
                var first = Start(level);

                for (var above = 1; above < list.Level; above++) list.Counters.Begin(above, Start(Level(list.Style, list.Part, above)));
                list.Counters.Advance(list.Level, start, first);
            }

            var labelled = false;

            return Children(item, child =>
            {
                if (child.Is(Text.List)) return Walk(child, list.Part, list);
                if (!(child.Is(Text.P) || child.Is(Text.H))) return Walk(child, list.Part, list);

                // The item's first paragraph carries its label; every other stands where its words do.
                var label = labelled || header || wrapper
                    ? Label(level, list, child, string.Empty, shown: false)
                    : Label(level, list, child, Said(level, list.Counters, list.Level, list.Style, list.Part));

                labelled = true;
                return child.Working(((OdtParagraphLook)child.Worked!).Labelled(label));
            });
        }

        private OdtElementNode Numbered(OdtElementNode numbered, OdtPart part)
        {
            var id = numbered[new OdtName(TextSpace, "list-id")];
            var counters = id is not null && _byId.TryGetValue(id, out var known) ? known : new Counters();
            if (id is not null) _byId[id] = counters;

            var depth = int.TryParse(numbered[Text.Level], out var l) ? Math.Clamp(l, 1, Counters.Levels) : 1;
            var style = numbered[Text.StyleName];
            var list = new Within(counters, style, depth, part);
            var level = Level(style, part, depth);

            counters.Advance(depth, int.TryParse(numbered[Text.StartValue], out var s) ? s : null, Start(level));

            return Children(numbered, child => child.Is(Text.P) || child.Is(Text.H)
                ? child.Working(((OdtParagraphLook)child.Worked!).Labelled(Label(level, list, child, Said(level, counters, depth, style, part))))
                : Walk(child, part, list));
        }

        /// <summary>A heading of the outline, numbered by the outline style where it numbers its level.</summary>
        private OdtElementNode Outlined(OdtElementNode heading, OdtPart part)
        {
            if (heading.Worked is not OdtParagraphLook { OutlineLevel: { } rank } look || sheet.Outline is not { } outline) return heading;
            if (heading[Text.IsListHeader] == "true") return heading;

            var level = LevelOf(outline, rank);
            if (level is null) return heading;

            var restart = heading[Text.RestartNumbering] == "true";
            var start = int.TryParse(heading[Text.StartValue], out var value) ? value : restart ? Start(level) : (int?)null;

            for (var above = 1; above < rank; above++) _outline.Begin(above, Start(LevelOf(outline, above)));
            _outline.Advance(rank, start, Start(level));

            var said = Said(level, _outline, rank, null, part, outline);
            if (said.Length == 0) return heading;

            var list = new Within(_outline, null, rank, part);
            return heading.Working(look.Labelled(Label(level, list, heading, said)));
        }

        // ── Levels ──────────────────────────────────────────────────────────

        /// <summary>
        /// The level style of <paramref name="style"/> for <paramref name="depth"/> — or, past those it declares, its deepest. A list naming the outline
        /// style is numbered by it, as LibreOffice numbers one: a document's outline is a list style no list style element declares.
        /// </summary>
        private OdtElementNode? Level(string? style, OdtPart part, int depth) =>
            (sheet.ListStyleNamed(style, part) ?? (style is not null && sheet.Outline is { } outline && outline[Style.Name] == style ? outline : null)) is { } list
                ? LevelOf(list, depth)
                : null;

        private static OdtElementNode? LevelOf(OdtElementNode list, int depth)
        {
            OdtElementNode? deepest = null;

            foreach (var level in list.Elements)
            {
                if (!int.TryParse(level[Text.Level], out var at)) continue;
                if (at == depth) return level;
                if (at < depth) deepest = level;
            }

            return deepest;
        }

        private static int Start(OdtElementNode? level) => int.TryParse(level?[Text.StartValue], out var start) ? start : 1;

        /// <summary>What a level's label says for the counters as they stand: its number or numbers, between its prefix and suffix — or its bullet.</summary>
        private string Said(OdtElementNode? level, Counters counters, int depth, string? style, OdtPart part, OdtElementNode? outline = null)
        {
            if (level is null) return "•";

            if (level.Is(Text.ListLevelStyleBullet)) return level[Text.BulletChar] is { Length: > 0 } bullet ? bullet : "•";
            if (level.Is(Text.ListLevelStyleImage)) return string.Empty;

            var format = level[Style.NumFormat] ?? string.Empty;
            var shown = int.TryParse(level[Text.DisplayLevels], out var levels) ? Math.Clamp(levels, 1, depth) : 1;
            var said = new StringBuilder();

            said.Append(level[Style.NumPrefix]);

            for (var at = depth - shown + 1; at <= depth; at++)
            {
                var own = at == depth ? level : outline is not null ? LevelOf(outline, at) : Level(style, part, at);
                var number = OdtNumberFormat.Formatted(counters[at], own?[Style.NumFormat] ?? format, own?[Style.NumLetterSync] == "true");
                if (number.Length == 0) continue;

                if (at > depth - shown + 1 && said.Length > (level[Style.NumPrefix]?.Length ?? 0)) said.Append('.');
                said.Append(number);
            }

            said.Append(level[Style.NumSuffix]);
            return said.ToString();
        }

        /// <summary>
        /// The label <paramref name="said"/> as <paramref name="level"/> sets it before <paramref name="paragraph"/>: in the paragraph's own text,
        /// with the level's text properties and character style over it, and standing where the level says.
        /// </summary>
        private OdtLabel Label(OdtElementNode? level, Within list, OdtElementNode paragraph, string said, bool shown = true)
        {
            var text = sheet.ParagraphText(paragraph[Text.CondStyleName] ?? paragraph[Text.StyleName], list.Part);

            if (level?[Text.StyleName] is { } character) text = sheet.SpanText(character, list.Part, text);
            if (level is not null) text = OdtStyleSheet.Own(level, Style.TextProperties).Over(text);

            var run = sheet.Run(text);
            if (level?[Text.BulletRelativeSize] is { } relative && OdtMeasure.Percent(relative) is { } share) run = run with { Size = run.Size * share };

            // A paragraph with no label of its own — an item's later paragraph, a list's header — stands where the item's words do: its first
            // line hangs no further than the rest.
            var place = Place(level?.Element(Style.ListLevelProperties), list.Level);
            if (!shown) place = place with { FirstLine = 0 };

            var label = new OdtLabel(said, run, place);

            // A picture bullet stands for the label only where the paragraph is labelled: a list's header and an item's later paragraphs take its place, not its label.
            if (shown && level is not null && level.Is(Text.ListLevelStyleImage))
            {
                var properties = level.Element(Style.ListLevelProperties);
                var width = properties?[Fo.Width] is { } w ? OdtMeasure.Points(w) ?? run.Size : run.Size;
                var height = properties?[Fo.Height] is { } h ? OdtMeasure.Points(h) ?? run.Size : run.Size;

                label = label with { Picture = level[Xlink.Href], PictureSize = (width, height), PictureAlign = properties?[Style.VerticalPos] ?? "bottom" };
            }

            return label;
        }

        /// <summary>Where a level sets its label and the words after it: as a label aligned at a stop, or as a label of a width before them.</summary>
        private static OdtLabelPlace Place(OdtElementNode? properties, int depth)
        {
            var usual = 18.0 * depth;

            if (properties is null) return new OdtLabelPlace(usual, -18, OdtLabelGap.Tab, usual, OdtAlign.Start, 0);

            var align = properties[Fo.TextAlign] switch { "center" => OdtAlign.Centre, "end" or "right" => OdtAlign.End, _ => OdtAlign.Start };

            if (properties[Text.ListLevelPositionAndSpaceMode] == "label-alignment" && properties.Element(Style.ListLevelLabelAlignment) is { } alignment)
            {
                var indent = alignment[Fo.MarginLeft] is { } m ? OdtMeasure.Points(m) ?? usual : usual;
                var first = alignment[Fo.TextIndent] is { } t ? OdtMeasure.Points(t) ?? 0 : 0;
                var gap = alignment[Text.LabelFollowedBy] switch { "space" => OdtLabelGap.Space, "nothing" => OdtLabelGap.Nothing, _ => OdtLabelGap.Tab };
    // No stop of the list's own: the tab after the label goes on to the paragraph's next.
                var stop = alignment[Text.ListTabStopPosition] is { } s ? OdtMeasure.Points(s) : null;

                return new OdtLabelPlace(indent, first, gap, stop, align, 0);
            }

            var before = properties[Text.SpaceBefore] is { } b ? OdtMeasure.Points(b) ?? 0 : 0;
            var width = properties[Text.MinLabelWidth] is { } w ? OdtMeasure.Points(w) ?? 0 : 0;
            var distance = properties[Text.MinLabelDistance] is { } d ? OdtMeasure.Points(d) ?? 0 : 0;

            return new OdtLabelPlace(before + width, -width, OdtLabelGap.Tab, before + width, align, width + distance);
        }

        private static OdtElementNode Children(OdtElementNode element, Func<OdtElementNode, OdtElementNode> each)
        {
            ContentNode[]? made = null;

            for (var at = 0; at < element.Children.Count; at++)
            {
                if (element.Children[at] is not OdtElementNode child) continue;

                var walked = each(child);
                if (ReferenceEquals(walked, child)) continue;

                made ??= [.. element.Children];
                made[at] = walked;
            }

            return made is null ? element : (OdtElementNode)element.With(made);
        }
    }
}
