# Markdown Support

What the Nexaflow markdown renderer (`Nexaflow.Markdown`, drawn by `Nexaflow.Visuals.Avalonia.Text`) currently supports, checked against
[CommonMark's specification](https://spec.commonmark.org/0.31.2/) and the specifications of the extensions it reads —
copied in as test data (`Tests.Markdown/Prose/Corpus/Specs`), each extension's as Markdig defines it.

## How it's wired

- **Parser:** the reading's own. Blocks are found by its scan
  ([`MarkdownScanner`](../src/Nexaflow.Markdown/Prose/MarkdownScanner.cs)) — CommonMark's block algorithm, with each
  extension below a rule of its own — and the words inside a block by its tokens and matching
  ([`MarkdownTokenizer`](../src/Nexaflow.Markdown/Prose/MarkdownTokenizer.cs),
  [`MarkdownDelimiters`](../src/Nexaflow.Markdown/Prose/MarkdownDelimiters.cs)) — CommonMark's inline algorithm, with the
  extensions below. Every piece of the tree is cut from the source, so a document always prints back as exactly what was
  written ([markdown-ast.md](markdown-ast.md)). Both are held to the specifications through the HTML a document is
  written out as (`MarkdownHtmlSpecTests`), and over the specifications' examples, the samples and these pages — whole,
  and every block stopped part-way — by `MarkdownCorpusTests`.
- **Writing out:** copying as HTML and plain text writes the document as it is shown: laid out, walked into a
  format-neutral document by [`LayoutExport`](../src/Nexaflow.Markdown/Engine/Export/LayoutExport.cs), and spelled by
  the writers in `Nexaflow.IO.Documents` — the HTML one held to the HTML every example of the specifications gives
  (`MarkdownHtmlSpecTests`). The help's search text and its list of sections read the reading's words and the names its
  headings answer to.
- **Reading:** `MarkdownParser.Read` finds the blocks and what the document defines (link definitions,
  abbreviations — `MarkdownDefinitions`), reads each block's body by the reader its kind names (`MarkdownBlocks`, each
  block's words read beside those definitions), pairs definition lists, and names the language every fence and formula
  is written in. The engine ([`ContentEngine`](../src/Nexaflow.Markdown/Engine/ContentEngine.cs)) has that
  language's parser read each one, then runs the stages (`WithImages`, `WithLinks`).
- **Drawing:** one builder, [`MarkdownBuilder`](../src/Nexaflow.Markdown/Layout/Prose/MarkdownBuilder.cs), turns
  the tree into the shared layout tree; another language's content is laid by that language's builder when the
  markdown builder asks for it, and grafted in where its fence was, so its pieces are selectable in the document that
  holds them.
- **Surface:** [`NexaTextSurface`](../src/Nexaflow.Visuals.Avalonia.Text/Surface/NexaTextSurface.cs) is the one control every
  markdown host uses — read-only or written in, a whole document or content in one language (`WrittenIn`). It
  draws the whole document on one element; there is no text box underneath. What it shows is the page's
  [`EditedDocument`](../src/Nexaflow.Markdown/Editing/EditedDocument.cs) (`Document`), which says what changed and whether it
  was saved; a page that only shows text binds it through `AsEditedDocument`.
- **Consequence:** a feature can be *read* by a rule yet not *drawn* if the builder has no case for it. The tables below
  track **drawn** support, which is what actually matters.

### Legend

- **Status** — drawn support: ✅ full · ⚠️ partial · ❌ none.
- **Tests** — does a test exercise the read/draw path for *this* feature?
  ✅ direct test · ⚠️ indirect (parse-only or covered by a broad smoke test) · ❌ none.
  "Tested" means the markdown **read/draw** path; editor-model tests
  (`MarkdownBlocksTests`) and HTML-paste tests (`HtmlToMarkdownTests`) cover different
  concerns and are **not** counted here. Test files are listed under
  [Test coverage](#test-coverage).

---

## CommonMark (base spec)

The base CommonMark block/inline set is always on. Every row is asked of the laid tree — what is drawn, what each piece
stands for — in `MarkdownBuilderTests` and `MarkdownParityTests`.

| Feature | Status | Tests | Notes |
|---|---|---|---|
| ATX headings (`#`…`######`) | ✅ | ✅ | `MarkdownBuilderTests`. H1/H2 are ruled off under. |
| Setext headings (`===` / `---`) | ✅ | ✅ | `MarkdownParityTests`. Set as a heading written with hashes is. |
| Paragraphs | ✅ | ✅ | `MarkdownBuilderTests`. |
| Thematic breaks (`---`, `***`, `___`) | ✅ | ✅ | `MarkdownParityTests`. A rule drawn across. |
| Block quotes | ✅ | ✅ | `MarkdownParityTests`. A bar beside the words; the marks are not drawn. |
| Unordered lists | ✅ | ✅ | `MarkdownBuilderTests`. |
| Ordered lists | ✅ | ✅ | `MarkdownBuilderTests` (drawn with the number the item is, keeping what was typed). |
| Nested / loose lists | ✅ | ✅ | `MarkdownBuilderTests`, `MarkdownParityTests`. |
| Indented code blocks | ✅ | ✅ | `MarkdownParityTests`. On a panel, monospaced, as written. |
| Fenced code blocks | ✅ | ✅ | `MarkdownBuilderTests`, `CodeLanguageTests`. Coloured by the fence's grammar once its reading lands; drawn plain until then. |
| Inline code | ✅ | ✅ | Its own piece, monospaced, without the backticks. |
| Emphasis (`*` / `_`) | ✅ | ✅ | Italic piece. |
| Strong (`**` / `__`) | ✅ | ✅ | Bold piece. |
| Inline links | ✅ | ✅ | `MarkdownLinkTests`. A `#anchor` is the document's to answer; anything else goes to the host. A relative link that is not an anchor says nowhere and is inert. |
| Reference links | ✅ | ✅ | `MarkdownParityTests`. The definition may be anywhere in the document — in a list, a quote, after the words — and is not drawn. |
| Images `![]()` | ⚠️ | ✅ | `MarkdownImageTests`. **Files only**, read by the page showing the document (`IContentPictures`): relative to the document, a rooted path or a `file:` URL, through the file system — on this disk, in an archive or on a location (`DocumentPictures`); help reads its own out of the language pack. Remote `http(s)`/`data:` images are never fetched — alt text is shown instead. A size after a bar at the end of the words, Obsidian's way (`![alt\|300](…)`, `![alt\|300x200](…)`), is the size drawn — a width alone keeps the picture's proportions; without one a picture is fitted down to 600 and never up (`MarkdownPictureSize`). |
| Autolinks `<https://…>` | ✅ | ✅ | A link to itself, the brackets not drawn. |
| Hard line breaks | ✅ | ✅ | Two trailing spaces / backslash, told apart by the reader (`MarkdownRoles.Hard`). |
| Soft line breaks | ✅ | ✅ | Drawn as a space. |
| Backslash escapes | ✅ | ✅ | Drawn as the character escaped, still the two typed underneath. |
| Entity & numeric refs (`&amp;`, `&#9731;`) | ✅ | ✅ | Drawn as the character they stand for. |
| Raw inline HTML (`<b>`, `<br>`, …) | ❌ | ✅ | Not drawn (asserted). |
| Raw HTML blocks (`<div>…`) | ❌ | ✅ | Not interpreted; shown as muted raw source text. |

---

## Extensions — read

Each is a rule of the reading — a block rule in `MarkdownBlockRules`, or what the words' reading makes of a run of
characters (`MarkdownTokenizer`, `MarkdownDelimiters`) — **and** drawn by the builder. Every row is asserted in
`MarkdownBuilderTests` or `MarkdownParityTests` unless noted otherwise.

| Extension | Read by | Status | Tests | Notes |
|---|---|---|---|---|
| Pipe tables | `PipeSeparatorRule`, `PipeTables` | ✅ | ✅ | A piece per cell (minimal, no outer pipes, alignment, words set in cells, CRLF, empty and escaped cells, ragged rows, inside a quote, straight under a line of words). |
| Grid tables | `GridTableRule` | ✅ | ✅ | Columns, cells spanning columns, cells written over several lines, cells written down through the rule under them to cover the next row too, and cells holding blocks — a list in a cell is drawn as one. Each cell is read as its own slice of every line it covers; a grid whose cells do not add up is the paragraph its lines are. |
| Task lists | `ItemRule` (the box) | ✅ | ✅ | A tick that says what pressing it means. A press writes the mark between the brackets as an edit like any other — through the document's edit handling, onto the undo history. |
| Emphasis extras | `MarkdownTokenizer` (runs of `~` `^` `=` `+`) | ✅ | ✅ | `~~strike~~`, `~sub~` and `^super^` (set smaller), `==mark==` (a wash behind, `Marked` token), `++ins++` (underlined) — each its own piece, the marks not drawn. |
| Auto links | `MarkdownTokenizer` (bare addresses) | ✅ | ✅ | A bare `https://…` address is a link to itself. |
| Definition lists | `DefinitionRule` | ✅ | ✅ | The term set apart from what it means. |
| List extras | `ItemRule` (lettered) | ✅ | ✅ | `a.`/`A.` alphabetic and `i.`/`I.` roman ordered markers. |
| Abbreviations | `AbbreviationRule`, `WithReferences` | ✅ | ✅ | `*[HTML]: HyperText…` defines an abbreviation wherever it is written; each occurrence is drawn with a dotted rule under it, and says what it stands for while the pointer rests on it — read by a stage (`Roles.Tip`) and put by the builder in the layout's tips beside the piece it draws (`LayoutBuilder.Tip`). The definition line is not drawn. |
| Alert blocks | `AlertRule` | ✅ | ✅ | `> [!NOTE]` / `[!TIP]` / `[!IMPORTANT]` / `[!WARNING]` / `[!CAUTION]` → the kind's word and colour (`Accent`/`Success`/`Important`/`Warning`/`Danger`). |
| YAML front matter | `FrontMatterRule` | ✅ (not drawn) | ✅ | What a document says about itself is not on the page — until the caret is put in it. |
| Figures | `FigureRule` | ✅ | ✅ | `^^^` figure block, caption under the middle. |
| Footers | `QuoteRule` (`^^`) | ✅ | ✅ | `^^ footer`, ruled off from the document above. |
| SmartyPants | `MarkdownTokenizer`, `MarkdownQuotes` | ✅ | ✅ | `--` an en dash, `---` an em dash, `...` an ellipsis, and a pair of `'…'`, `"…"` or `<<…>>` curled — on every surface, the CommonMark examples it changes named in the HTML writer's ledger. A quote opens or closes by the flanking `_` has, so `it's` keeps its apostrophe; quotes pair across emphasis and links as Markdig pairs them, and one nothing pairs is the character typed. Each is drawn as other characters than were typed, as an entity is, so a press on one shows the source; a heading's anchor is named by what was written. |
| Emoji shortcodes | `MarkdownTokenizer`, `MarkdownShortcodes` | ✅ | ✅ | `:rocket:` → 🚀 — GitHub's gemoji names, never straight after a letter or digit (`10:30:00` is a time). Drawn in one colour, through the system's font fallback. Smileys (`:)`) are the characters typed. |
| Citations | `MarkdownTokenizer` (runs of `"`) | ✅ | ✅ | `""text""` → raised, coloured citation text. **Delimiter is a doubled double-quote, not `^^`** (see note below). |
| Mathematics | `FenceRule` (`$$`), `MarkdownTokenizer` (`$…$`) | ✅ | ✅ | Block `$$…$$` and inline `$…$`, typeset by the repo's own LaTeX engine as the `latex` language. A formula keeps its typesetting while it is being written, whatever is wrong with it — maths under a caret is invalid most of the time — and a wave goes under what could not be read; only being read, or with nothing it could set, it is shown as written, delimiters and all, with what is wrong marked and why beneath. **Inline and display are the same**; a sentence reads on round an inline formula shown as written. |
| Diagrams | — (a fenced language) | ✅ (custom) | ✅ | `MarkdownSampleRenderTests`. Drawn **natively** (see below). |
| Musical notation | — (a fenced language) | ✅ (custom) | ✅ | `AbcBuilderTests`, `LilyPondBuilderTests`, `EngravingRulesTests`, `MusicRendererTests`, `MusicSampleDocTests`, `MarkdownSampleRenderTests`. Fenced `abc` / `lilypond` blocks → engraved sheet music, filling a share of the page and centred in it (see below). |

> **Citation delimiter.** A citation is written between doubled double-quotes (`""…""`), not `^^`.

> **Everything is one page.** Every block — prose, tables, formulas, diagrams, scores — is pieces of the one laid tree,
> so a drag runs from a heading through a diagram's labels to a note of a score, and each piece still stands for the
> characters it was written as.

---

## Diagrams — sub-support

Diagram fences are laid by their language ([`ContentLanguage`](../src/Nexaflow.Markdown/Engine/ContentLanguage.cs),
found in [`ContentLanguages`](../src/Nexaflow.Markdown/Engine/ContentLanguages.cs)) and drawn natively by the app (no
JS/Mermaid.js, no browser).

**Languages:**

| Language | Status | Tests |
|---|---|---|
| `nomnoml` | ✅ | ✅ — UML class notation on the shared layout tree; see [nomnoml](#nomnoml--sub-support) below |
| `packet` | ✅ | ✅ — a packet or a register on the shared layout tree, written in place; see [packet](#packet--sub-support) below |
| `treemap` | ✅ | ✅ — values as nested tiles on the shared layout tree, split, merged and grouped as boxes; see [treemap](#treemap--sub-support) below |
| `treeview` | ✅ | ✅ — a folder tree on the shared layout tree, worked like an outline; see [tree view](#tree-view--sub-support) below |
| `eventmodeling` | ✅ | ✅ — frames along time in swimlanes on the shared layout tree, written in place; see [eventmodeling](#eventmodeling--sub-support) below |
| `mermaid` | ⚠️ Partial | ✅ — see sub-types below |
| `qr` | ✅ | ✅ — see [QR codes](#qr-codes--sub-support) below |
| `barcode` | ✅ | ✅ — see [Barcodes](#barcodes--sub-support) below |
| `datamatrix` | ✅ | ✅ — see [Data Matrix](#data-matrix--sub-support) below |
| `pdf417` | ✅ | ✅ — see [PDF417](#pdf417--sub-support) below |
| `aztec` | ✅ | ✅ — see [Aztec Code](#aztec-code--sub-support) below |
| `smiles` | ✅ | ✅ — chemical structures on the shared syntax tree; see [Chemical structures](#chemical-structures--sub-support) below |
| `wordcloud` | ✅ | ✅ — words packed on the shared syntax tree; see [Word clouds](#word-clouds--sub-support) below |
| `scatter` | ✅ | ✅ — points on the shared syntax tree; see [Correlation plots](#correlation-plots--sub-support) below |
| `bubble` | ✅ | ✅ — a scatter plot with a column mapped to size; see [Correlation plots](#correlation-plots--sub-support) below |
| `heatmap` | ✅ | ✅ — tiles, a correlation matrix written or worked out, or rows counted into bins; see [Correlation plots](#correlation-plots--sub-support) below |
| `density2d` | ✅ | ✅ — the contours of a kernel density estimate; see [Correlation plots](#correlation-plots--sub-support) below |
| `abc` | ✅ | ✅ — ABC music on the shared syntax tree; see [Musical Notation](#musical-notation--sub-support) below |

**Mermaid sub-types** (each a language of its own, a `mermaid` fence handing it the block — [`MermaidFenceParser`](../src/Nexaflow.Markdown/Mermaid/MermaidFenceParser.cs)):

| Sub-type | Status | Tests |
|---|---|---|
| `graph` / `flowchart` | ✅ (shared layout tree; ranked layout, subgraphs with their own direction, written in place) | ✅ parser (`FlowchartParserTests`) + subgraphs, links, metadata, styling + config (`FlowchartStagesTests`) + nodes and draw (`FlowchartBuilderTests`) + writing (`FlowchartEditingTests`) + layout (`DiagramLayersTests`) + links (`MermaidLinksTests`) + sample render. See sub-features below. |
| `pie` | ✅ (shared layout tree; donut, legend positions, highlight) | ✅ parser (`PieParserTests`) + chart + config (`PieChartTests`) + draw (`PieBuilderTests`) + routing (`DiagramRendererTests`) + sample render. See sub-features below. |
| `quadrantChart` | ✅ (shared layout tree; styled points and classes, written in place) | ✅ parser (`QuadrantParserTests`) + points, styles + config (`QuadrantStagesTests`) + draw (`QuadrantBuilderTests`) + writing (`QuadrantEditingTests`) + sample render. See sub-features below. |
| `sequenceDiagram` | ✅ (shared layout tree; participants, frames, bars, notes, numbering and menus, written in place) | ✅ parser (`SequenceParserTests`) + frames, numbering + config (`SequenceStagesTests`) + participants and timeline (`SequenceReadingTests`) + draw (`SequenceBuilderTests`) + writing (`SequenceEditingTests`) + sample render. See sub-features below. |
| `gantt` | ✅ (shared layout tree; dependencies, excluded days, milestones and markers, written in place) | ✅ parser (`GanttParserTests`) + schedule + config (`GanttStagesTests`) + rows and draw (`GanttBuilderTests`) + writing (`GanttEditingTests`) + dates (`MermaidTimeTests`, `DiagramTimeTests`) + sample render. See sub-features below. |
| `gitGraph` | ✅ (shared layout tree; lanes, merges and cherry-picks, LR/TB/BT, written in place) | ✅ parser (`GitParserTests`) + history, lanes + config (`GitStagesTests`) + draw (`GitBuilderTests`) + writing (`GitEditingTests`) + sample render. See sub-features below. |
| `mindmap` | ✅ (shared layout tree; tidy tree with every shape, titles wrapped and written in place) | ✅ parser (`MindmapParserTests`) + config (`MindmapConfigTests`) + nesting, shapes and draw (`MindmapBuilderTests`) + writing (`MindmapEditingTests`) + layout (`DiagramTreeTests`) + sample render. See sub-features below. |
| `stateDiagram` / `stateDiagram-v2` | ✅ (shared layout tree; composite states, forks, notes, written in place) | ✅ parser (`StateParserTests`) + composites, dots, styles + config (`StateStagesTests`) + states, transitions, notes and draw (`StateBuilderTests`) + writing (`StateEditingTests`) + sample render. See sub-features below. |
| `classDiagram` / `classDiagram-v2` | ✅ (shared layout tree; compartments, namespaces, lollipops, written in place) | ✅ parser (`ClassParserTests`) + namespaces, members, styles + config (`ClassStagesTests`) + classes, relations and draw (`ClassBuilderTests`) + writing (`ClassEditingTests`) + sample render. See sub-features below. |
| `requirementDiagram` | ✅ (shared layout tree; two compartments, SysML relations, written in place) | ✅ parser (`RequirementParserTests`) + styles + config (`RequirementStagesTests`) + requirements, fields, relations and draw (`RequirementBuilderTests`) + writing (`RequirementEditingTests`) + sample render. See sub-features below. |
| `kanban` | ✅ (shared layout tree; columns of cards with metadata, titles wrapped and written in place) | ✅ parser (`KanbanParserTests`) + columns, cards + config (`KanbanStagesTests`) + draw (`KanbanBuilderTests`) + writing (`KanbanEditingTests`) + sample render. See sub-features below. |
| `xychart` / `xychart-beta` | ✅ (shared layout tree; bar + line, both orientations, written in place) | ✅ parser (`XyParserTests`) + config (`XyConfigTests`) + axes, series and draw (`XyBuilderTests`) + writing (`XyEditingTests`) + sample render. See sub-features below. |
| `radar-beta` | ✅ (shared layout tree; polar plot, written in place) | ✅ parser (`RadarParserTests`) + spokes, curves, options + config (`RadarStagesTests`) + draw (`RadarBuilderTests`) + writing (`RadarEditingTests`) + sample render. See sub-features below. |
| `ishikawa` / `ishikawa-beta` | ✅ (shared layout tree; fishbone, written in place) | ✅ parser (`IshikawaParserTests`) + config (`IshikawaConfigTests`) + nesting and draw (`IshikawaBuilderTests`) + writing (`IshikawaEditingTests`) + sample render. See sub-features below. |
| `sankey` | ✅ (shared layout tree; ribbons by what they are worth, written in place) | ✅ parser (`SankeyParserTests`) + config (`SankeyConfigTests`) + nodes, flows and draw (`SankeyBuilderTests`) + writing (`SankeyEditingTests`) + sample render. See sub-features below. |
| `erDiagram` | ✅ (shared layout tree; attributes in columns, crow's feet, subgraphs, written in place) | ✅ parser (`ErParserTests`) + subgraphs, joins, styles + config (`ErStagesTests`) + entities, attributes, relationships and draw (`ErBuilderTests`) + writing (`ErEditingTests`) + sample render. See sub-features below. |
| `venn-beta` | ✅ (shared layout tree; circles by area, written in place) | ✅ parser (`VennParserTests`) + regions, styles + config (`VennStagesTests`) + draw (`VennBuilderTests`) + writing (`VennEditingTests`) + sample render. See sub-features below. |
| `architecture-beta` | ✅ (shared layout tree; laid out by the sides its edges leave by, written in place) | ✅ parser (`ArchitectureParserTests`) + config (`ArchitectureConfigTests`) + groups, edges, places and draw (`ArchitectureBuilderTests`) + writing (`ArchitectureEditingTests`) + sample render. See sub-features below. |
| `swimlane-beta` | ✅ (shared layout tree; lane bands, written in place) | ✅ parser (`SwimlaneParserTests`) + draw (`SwimlaneBuilderTests`) + writing (`SwimlaneEditingTests`) + lanes (`DiagramLanesTests`) + sample render. See sub-features below. |
| `cynefin-beta` | ✅ (shared layout tree; five-domain grid, written in place) | ✅ parser (`CynefinParserTests`) + config (`CynefinConfigTests`) + domains, movements and draw (`CynefinBuilderTests`) + writing (`CynefinEditingTests`) + sample render. See sub-features below. |
| `timeline` | ✅ (shared layout tree; period spine, LR or TD, written in place) | ✅ parser (`TimelineParserTests`) + config (`TimelineConfigTests`) + sections, events and draw (`TimelineBuilderTests`) + writing (`TimelineEditingTests`) + sample render. See sub-features below. |
| `journey` | ✅ (shared layout tree; scored faces, actor legend, written in place) | ✅ parser (`JourneyParserTests`) + config (`JourneyConfigTests`) + sections, tasks, actors and draw (`JourneyBuilderTests`) + writing (`JourneyEditingTests`) + sample render. See sub-features below. |
| `C4Context` / `C4Container` / `C4Component` / `C4Dynamic` / `C4Deployment` | ✅ (shared layout tree; element cards, nested boundaries, a key, written in place) | ✅ parser (`C4ParserTests`) + elements, boundaries, relationships, styling + config (`C4StagesTests`) + draw and grading (`C4BuilderTests`) + writing (`C4EditingTests`) + sample render. See sub-features below. |
| `C4Sequence` *(Nexaflow extension)* | ✅ (shared layout tree; element cards, boundaries, numbering and a key, written in place) | ✅ parser (`C4SequenceParserTests`) + cards, boundaries, relationships + config (`C4StagesTests`) + draw (`C4SequenceBuilderTests`) + writing (`C4SequenceEditingTests`) + sample render. See sub-features below. |
| `packet` / `packet-beta` | ✅ (handed whole to the `packet` language — see [packet](#packet--sub-support)) | ✅ — the packet language's own tests |
| `treemap-beta` / `treemap` | ✅ (handed whole to the `treemap` language — see [treemap](#treemap--sub-support)) | ✅ — the treemap language's own tests |
| `treeView-beta` | ✅ (handed whole to the `treeview` language — see [tree view](#tree-view--sub-support)) | ✅ — the tree view language's own tests |
| `block-beta` | ✅ (shared layout tree; the author's own grid, nested composites, written in place) | ✅ parser (`BlockParserTests`) + composites, styles + config (`BlockStagesTests`) + grid, links and draw (`BlockBuilderTests`) + writing (`BlockEditingTests`) + shapes (`MermaidShapesTests`) + sample render. See sub-features below. |

**Flowchart sub-features** ([`FlowchartParser`](../src/Nexaflow.Markdown/Mermaid/Flowchart/FlowchartParser.cs) →
its stages [`ResolveSubgraphs`](../src/Nexaflow.Markdown/Mermaid/Flowchart/Stages/ResolveSubgraphs.cs),
[`ResolveJoins`](../src/Nexaflow.Markdown/Mermaid/Flowchart/Stages/ResolveJoins.cs),
[`ResolveLinks`](../src/Nexaflow.Markdown/Mermaid/Flowchart/Stages/ResolveLinks.cs),
[`ResolveMetadata`](../src/Nexaflow.Markdown/Mermaid/Flowchart/Stages/ResolveMetadata.cs),
[`ResolveStyles`](../src/Nexaflow.Markdown/Mermaid/Flowchart/Stages/ResolveStyles.cs) and
[`ResolveShapes`](../src/Nexaflow.Markdown/Mermaid/Flowchart/Stages/ResolveShapes.cs) →
[`FlowchartBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Flowchart/FlowchartBuilder.cs)). The stages gather each
subgraph with the lines written in it and say what the whole block means where no line says it alone — what each link joins
and how a `linkStyle` numbering it styles it, which names are a subgraph's, what each `id@{ … }` line is about and says, and
what styles each node and subgraph; the builder reads the rest down the tree in the order it is written.
Nodes joined by links, laid out in ranks by how far along the links reach them
([`DiagramLayers`](../src/Nexaflow.Markdown/Layout/Mermaid/DiagramLayers.cs) — Sugiyama's: ranks, then an order that keeps
as few lines crossing as can be managed, then each node set across its rank beside the ones it joins). A node is an id with a
label in the brackets that say its shape — all fourteen Mermaid writes — or one named by `@{ shape: … }`, every one of Mermaid's
fifty-odd names drawn as its own shape: its markers (a start, a stop, a junction, a fork, a collate, a communication link, a
summary) at a size of their own and without their words, as Mermaid draws them, a fork standing across the way the chart runs,
and a name Mermaid has no shape by said to be wrong, as Mermaid refuses it; a bare id is carried on by a dash or a dot, and ends where a link starts, which is
Mermaid's own rule and the reason `A-->B` needs no space in it. **A node written again is the same node**, the second writing
saying more about it, so a link may name nodes a line above laid out. Links are read from the characters they are drawn as
([`MermaidLinks`](../src/Nexaflow.Markdown/Mermaid/MermaidLinks.cs)): `-->`, `---`, `--o`, `--x`, `<-->`, `o--o`, `x--x`, thick
`==>`, dotted `-.->`, invisible `~~~`, each as long as it is written — a longer one holding what it joins that many ranks apart —
with a label between bars (`-->|yes|`) or between its opening and its closing (`-- yes -->`, `== yes ==>`, `-. yes .->`). `&`
joins several nodes at once, a chain carries on from what the link before it reached, and a link back to the node it leaves runs
round beside it. **A subgraph holds its nodes in the layout**: what is inside one is laid out in its own space, which is what lets
a `direction` line run it its own way, and drawn inside the subgraph's piece — so pressing a node means that node and pressing the
room round it means the subgraph, which stands only where its nodes and the links over it leave it uncovered. A subgraph is named
`subgraph id [Label]`, in words (`subgraph The first part`) or in quotes (`subgraph "One"`), the name being its title as well,
a colon, an ampersand or a comma in it included. `classDef`, `class`,
`:::`, `style` and `linkStyle` (by number, or `default`) colour it all, the `default` class being what every node starts from;
`click` says where a node leads and what it says while pointed at; `accTitle`/`accDescr` are read. **It is read as Mermaid's
own lexer reads it**: a `;` ends a statement as a line ending does, so a chart may be written on one line
(`graph LR; A-->B; B-->C`); a word is a keyword only in lowercase, so `End` and `Style` are nodes; the header may be
`flowchart-elk`, and its way `>`, `<`, `^` or `v`; `id@{ … }` may stand among the nodes on a link's line and run over several
rows, a key a row, a key nothing reads being read and setting nothing; a space may stand between a link and its `|label|`; a
link written at the end of a row, or at the start of the next, joins what stands either side of the line ending, as the space
either side of a link is the link's, line endings and all; a `%%` in a label is the label's (`A[CPU 100%%]`); `click A call
fn(args)` takes what is written in its brackets; a `style` line naming a node nothing writes makes that node, styled as it
says; and a `class` line naming nothing, or a class no `classDef` writes, styles nothing. **Everything drawn stands for
what was written**: a node for the node written for it, a line for the link that was written, and what is drawn on a node is the
characters written — its label, or its id where nothing else says anything — typed into where it is drawn. **The front matter is
applied** ([`FlowchartConfig`](../src/Nexaflow.Markdown/Mermaid/Flowchart/FlowchartConfig.cs)): `config: flowchart:`
`nodeSpacing`, `rankSpacing`, `diagramPadding`, `wrappingWidth`, `subGraphTitleMargin` and `curve`, and the shared
`markdownAutoWrap`. **How a link is drawn** ([`ConnectorCurve`](../src/Nexaflow.Markdown/Mermaid/ConnectorCurve.cs)): with
straight runs and rounded corners where nothing asks otherwise, which keeps to the route the layout chose and runs straight into
what it meets; `curve: basis` sweeps a B-spline inside the corners, `catmullRom`, `cardinal` or `natural` passes through every
point as a pen would, `linear` draws straight lines, and `look: handDrawn` draws by hand where no `curve` is named. A link's own
`curve` beats the front matter's. State, C4, requirement, mind-map and Cynefin diagrams read the same `curve` under their own
section, and `look`; a mind map's branches sweep as `basis` draws them where neither asks otherwise. **Divergences from Mermaid:** a label is written on one line, where
Mermaid lets a markdown string run across several — `<br/>` breaks a line here; `htmlLabels`, `defaultRenderer` and `useMaxWidth`
have nothing to ask for, since labels are drawn by the layout tree, there is one layout, and the chart is drawn at the size its
nodes come to; nothing is fetched, so an `icon:` node is drawn in its `form:` as an icon of a pack the app ships, where it names
one — `material-icon-theme:rust` as itself — and otherwise as the Fluent UI icon drawing the same thing
([`MermaidIcons`](../src/Nexaflow.Markdown/Mermaid/MermaidIcons.cs)) — `fa:user` a person, `mdi:account` too, the
app's own `fluent:name` as itself — and as a question mark where the app draws none, which is what Mermaid draws for an icon it
has no pack for, and `fa:fa-…` in a label is drawn as the characters written; an `img:` node is the
picture the host finds by that name, found as a document's `![](…)` is (`WithDiagramPictures`), at the `w:`/`h:` it asks for
and in its own shape under `constraint: on`, and a dashed box of that size where nothing is found; a markdown string (`` ["`**bold**`"] ``) is drawn as the characters written
rather than styled; `interpolate` on a `linkStyle` is read, `linear` against anything else being all that changes how a line is
drawn; and a `click` line's link is read and not followed, because a press in a diagram on the shared tree puts the caret in the
source. **A
flowchart asking for nodes that open and close** — anything in a `config: nexaflow:` block — is drawn by the expandable graph view
instead (below), which is the one thing the shared layout tree cannot do yet.

**Pie sub-features** ([`PieParser`](../src/Nexaflow.Markdown/Mermaid/Pie/PieParser.cs) →
[`PieChart`](../src/Nexaflow.Markdown/Mermaid/Pie/PieChart.cs) →
[`PieBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Pie/PieBuilder.cs)).
A pie is the first diagram drawn on the **shared layout tree** rather than by a renderer of its own, so it is selectable
and its values are the numbers themselves. Supported: `pie`, `showData`, a `title` after the keyword or on a line of its
own, `"label" : value` slices in clockwise order — a label in double quotes or single, a backslash keeping a quote or a
backslash in it, and running across a line ending to its closing quote — `%%` comments and `accTitle`/`accDescr`; in a
`pie` fence the header is optional. A slice called what one above it is called is no part of the pie — no wedge, no row and
no place in the palette — as Mermaid keeps only the first slice of a label. A slice worth `0` has its
row and colour in the legend and no wedge, as in Mermaid. A value that is not a number of nought or more keeps its
slice and carries the reason on the number; a line that is no slice is held as written with the reason, and a pie with
no slice whose value counts is shown as its own source — unless it is being written in.
**Written in place:** a label or value deleted to nothing leaves a hole rather than an error, Enter anywhere on a slice
starts a new slice under it with holes for its label and value (Tab moves between them), Backspace in a slice nothing
has been written on takes it back, Backspace and Delete stop at the edges of a label, value or title rather than
taking the quote, colon or line end past them, Up and Down move between legend rows and between the title and the
legend, Ctrl+Z takes an edit back with the pie still drawn, and the pointer is a bar only over labels, values, the
title and holes. A quote typed into a label is written `#quot;` and drawn as a quote — in a label written in single
quotes, that quote is kept by a backslash — a backslash is kept by another, and Shift+click and Ctrl+click
choose as they do in any diagram on the layout tree.
**The front matter is applied** — `config: pie:` `textPosition` (0.75), `donutHole` (0, to 0.9), `legendPosition`
(`right`/`left`/`top`/`bottom`/`center`) and `highlightSlice` (a label, or `hover`), and the `themeVariables`
`pie1`…`pie12`, `pieStrokeWidth` (the gap between slices), `pieOuterStrokeColor`/`pieOuterStrokeWidth`, `pieOpacity`,
the section/legend text sizes and colours, and `pieTitleTextColor`. A size or colour nobody wrote is the theme's.
Each wedge **stands in its own shape**, so a press means the slice it lands in rather than whichever bounding box was
asked first, and the gaps between slices are real gaps of even width. A wedge, the share written on it and its legend
row all point at the same slice, so choosing one highlights all three. A wedge too thin to hold its share (under 5%)
says, while pointed at, what its slice is called, what it is worth where `showData` shows values, and its share; a
wedge showing its share says nothing more. **Limitations:** `hover` highlighting needs a
pointer the layout does not yet report, so it picks out nothing; and a value is typed into only where the host makes
the block editable.

**State-diagram sub-features** ([`StateParser`](../src/Nexaflow.Markdown/Mermaid/State/StateParser.cs) →
its stages [`ResolveComposites`](../src/Nexaflow.Markdown/Mermaid/State/Stages/ResolveComposites.cs) and [`ResolveStates`](../src/Nexaflow.Markdown/Mermaid/State/Stages/ResolveStates.cs) →
[`StateBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/State/StateBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and every word is the characters it was written as.
Supported: `stateDiagram` and `stateDiagram-v2`; a state written as an id, as `id : what it says`, or as
`state "what it says" as id`; transitions `a --> b`, with `: what it says` on them; `[*]`, which is **the one dot each
scope starts at and the one it stops at** — whichever way the transitions round it run, so a diagram writing it four
times draws two dots; composite states `state X { … }`, nested as deep as they are written and each laid out in its own
space so a `direction` line runs it its own way; `<<fork>>`, `<<join>>` and `<<choice>>`, and the `[[fork]]` form Mermaid
also reads; `--` dividing a composite state into regions running at the same time, each laid out on its own with dots of its own and a
dashed line between one and the next;
notes written `note left of` or `note right of`, on one line or **across several until an `end note`**, and floating
notes `note "…" as id`; `classDef`, `class`, `:::` and `style`, where `start` and `end` name the dots; `direction`; `accTitle`/`accDescr`; comments, `%%` or `#`; and a title from the front matter. A word is a keyword only in
lowercase, so a state may be called `End` or `Direction`, and a composite's braces are read where they stand —
`state X { A --> B }`, `state X {}`, a `}` after a statement, or the `{` on the row below. Statements follow one another on a
row with only space between them (`A --> B C --> D`), and an id holds what Mermaid's does — anything but a colon, a dash, a
brace and space, so `B;` is an id. A `class` or `style` line naming a state nothing writes makes that state, as Mermaid does,
and a class no `classDef` writes styles nothing. Two transitions between
the same pair of states — one each way — are **bowed apart** so both arrows show. **A composite state
holds its states in the layout** and is drawn behind them, so pressing a state means that state and pressing the room
round it means the composite state — which stands for the whole `state … }` it was written as. **The front matter is
applied** ([`StateConfig`](../src/Nexaflow.Markdown/Mermaid/State/StateConfig.cs)): `config: state:` `nodeSpacing`,
`rankSpacing`, `padding`, `wrappingWidth`, `minNodeWidth`, `titleTopMargin`, `noteMargin`, `dividerMargin`, `forkWidth`
and `forkHeight`, and the shared `markdownAutoWrap`. **Divergences from Mermaid:** a note is drawn beside the state it is
about, but which side is settled by the layout rather than by `left of` / `right of`; `hide empty description` is read
and changes nothing, since a state with nothing written on it is already drawn as its id alone; `click` is read and changes
nothing, a diagram here leading nowhere when pressed; `scale 350 width` is read
and changes nothing, the diagram being drawn at the size it comes to; and `theme`,
`look`, `layout`, `arrowMarkerAbsolute`, `defaultRenderer`, `useMaxWidth`, `sizeUnit`, `textHeight`, `titleShift`,
`miniPadding`, `fontSizeFactor`, `fontSize`, `labelHeight`, `edgeLengthFactor`, `compositTitleSize` and `radius` name a
renderer, a drawing style, a layout engine, or sizes for a drawing made of SVG text.

**Class-diagram sub-features** ([`ClassParser`](../src/Nexaflow.Markdown/Mermaid/Class/ClassParser.cs),
its stages [`ResolveNamespaces`](../src/Nexaflow.Markdown/Mermaid/Class/Stages/ResolveNamespaces.cs) and [`ResolveMembers`](../src/Nexaflow.Markdown/Mermaid/Class/Stages/ResolveMembers.cs),
[`ClassBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Class/ClassBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and every word is the characters it was written as.
Supported: `classDiagram` and `classDiagram-v2`, optional in a `classDiagram` fence; what is in double quotes or backticks
running to the mark that closes it, across a line ending as in Mermaid, and what follows a colon being the rest of its line;
a class declared `class A`, `class A { … }` or `class A{}` — its members on the braces' own rows as well as between them
(`class A { +int x }`) — given a
label `class A["Shown instead"]`, named in backticks `` class `Car Class!` ``, given type parameters `A~T~` — drawn
`A<T>`, nested ones and all (`List~List~int~~` → `List<List<int>>`) — or made by being named anywhere else; members
written between the braces or after a colon (`A : +int age`), with visibility `+ - # ~`, a method told from a field by
the brackets after its name, what a method gives back drawn after a colon (`getId() int` → `getId() : int`), and the
classifiers `$` (drawn underlined) and `*` (drawn in italics) written at the end or hard against the brackets;
annotations `<<interface>>` written after the name, on a line of their own or among the members, drawn «so» over the
name; the whole relation set — `<|--` inheritance, `*--` composition, `o--` aggregation, `-->` association, `--` and
`..` links, `..>` dependency, `..|>` realization — either way round and **both ways at once** (`<|--|>`, `<-->`), with
how many of each class the other has in quotes at that end (`A "1" --> "*" B`) and `: what it says` on the line;
**lollipop interfaces** (`A --() iface`, `iface ()-- A`), drawn as a small circle on a short stub off the class with
its name beside it — a decoration on the class, neither a class of its own nor a line; `namespace N { … }`, nested as
deep as it is written and **nesting by the dots in its name** (`namespace A.B.C` boxes `C` in `B` in `A`), with a label
`namespace N["The name"]`; notes `note "…"` and `note for A "…"`, with `<br>` breaking a line; `direction`;
`classDef`, `cssClass "A,B" blue,bold`, `:::` and `style`, several classes given at once; `click`, `link` and `callback` with
a URL, a tooltip and a target;
`accTitle`/`accDescr`; comments; and a title from the front matter. A word is a keyword only in lowercase, so a class may be
called `Note` or `Style`. A class declared with a label takes its class after it (`class A["Shown"]:::hot`); and a `style`
or `cssClass` line naming a class nothing declares, or a class no `classDef` writes, styles nothing, as in Mermaid. **A class is three compartments in one box** — its
name, its fields, then its methods — with a rule the width of the box between them, and **a namespace holds its classes
in the layout**, so pressing a class means that class and pressing the room round it means the namespace, which stands
for the whole `namespace … }` it was written as. **A member may lead somewhere**: a trailing ` @@<url>`, which nothing
in Mermaid writes and the Code feature's *As Code* writes, draws the row as a link and a press on it opens the
declaration ([`LayoutActions`](../src/Nexaflow.Markdown/Layout/LayoutActions.cs)) — as does a class a `click` line points
somewhere. **The front matter is applied** ([`ClassConfig`](../src/Nexaflow.Markdown/Mermaid/Class/ClassConfig.cs)):
`config: class:` `nodeSpacing`, `rankSpacing`, `diagramPadding`, `dividerMargin`, `titleTopMargin`, `wrappingWidth`,
`hideEmptyMembersBox` and `hierarchicalNamespaces`, and the shared `markdownAutoWrap`. **Divergences from Mermaid:** an
id ends at the punctuation a relation is drawn with, so a class called anything holding a brace is written in backticks — a
dash or a dot carries a bare id on (`user-service`, `com.acme.Db`) unless a relation's `--` or `..` starts there — and a rename drops what a bare id cannot hold, since a `style` line names a class bare and a
`cssClass` line inside quotes of its own; a label is drawn as the characters written, where Mermaid renders markdown in
one; `o--` is read as aggregation after a space, a bare `o` otherwise carrying a
name on; a note is drawn beside the class it is about, but where it goes is settled by the layout; a `callback`, and a
`click … call`, name a function nothing here calls, so only a URL leads anywhere; a `#` comment is not read, only `%%`;
and `theme`, `look`, `layout`, `htmlLabels`, `arrowMarkerAbsolute`, `defaultRenderer`, `useMaxWidth` and `textHeight`
name a renderer, a drawing style, a layout engine, or sizes for a drawing made of SVG text.

**Requirement-diagram sub-features** ([`RequirementParser`](../src/Nexaflow.Markdown/Mermaid/Requirement/RequirementParser.cs),
its stage [`ResolveStyles`](../src/Nexaflow.Markdown/Mermaid/Requirement/Stages/ResolveStyles.cs),
[`RequirementBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Requirement/RequirementBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and every word is the characters it was written as.
Supported: every kind of requirement SysML names — `requirement`, `functionalRequirement`, `interfaceRequirement`,
`performanceRequirement`, `physicalRequirement` and `designConstraint` — and the `element`s that meet them, named bare — spaces and all — or in
quotes, each holding the fields `id`, `text`, `risk` and `verifymethod` (an element `type` and `docref`), drawn a row each
behind Mermaid's own word for the field — `Id`, `Text`, `Risk`, `Verification`, `Type`, `Doc Ref` — under what kind of thing it
is, which is drawn «Functional Requirement» over the name; what a field is set to in quotes, markdown and all; the whole
relation set — `contains`, `copies`, `derives`, `satisfies`, `verifies`, `refines` and `traces` — written
`A - satisfies -> B` or the other way round `B <- satisfies - A`, drawn «so» over the line joining them, with `contains` the
whole and its parts (a solid line with SysML's crosshair at the end that holds) and the rest dashed arrows; a name on a line
of its own, which writes the box, and a relation naming what no block writes, which writes the box for that too; `direction`;
`classDef`, `class "A,B" name`, `:::` (several classes at once) and `style`; `accTitle`/`accDescr`; comments, `%%` or `#`;
and a title from the front matter. A block's braces are read where they stand, its fields on the braces' own rows as well as
between them. A `class` or `style` line naming nothing written, or a class no `classDef` writes, styles nothing, as in Mermaid.
**A requirement is two compartments in one box** — what kind of thing it is over its name, then its fields — with a rule the
width of the box between them, and a box nothing writes fields for is the one compartment. **The front matter is applied**
([`RequirementConfig`](../src/Nexaflow.Markdown/Mermaid/Requirement/RequirementConfig.cs)): `config: requirement:`
`rect_min_width`, `rect_min_height`, `rect_padding`, `fontSize` and `line_height`, and the shared `markdownAutoWrap`.
**Divergences from Mermaid:** a name ends at the punctuation a relation is drawn with, so one holding a dash, a brace or a
colon is written in quotes, and a rename drops what a bare name cannot hold, since a `style` line names one bare; a risk and a
verification method are drawn as the word written rather than capitalised, so the caret can go into them; what a field is set
to is drawn as the characters written, where Mermaid renders markdown in it; the smallest box is
what it takes rather than Mermaid's 200 by 200, because the words in it are measured rather than guessed; and `rect_fill`, `text_color`, `rect_border_size`, `rect_border_color`, `theme`, `look`, `layout` and
`useMaxWidth` name colours the theme decides here, a renderer, a drawing style and a layout engine.

**Sequence-diagram sub-features** ([`SequenceParser`](../src/Nexaflow.Markdown/Mermaid/Sequence/SequenceParser.cs) →
its stages [`ResolveFrames`](../src/Nexaflow.Markdown/Mermaid/Sequence/Stages/ResolveFrames.cs), which gathers each box and
frame with the lines written in it, and [`ResolveNumbers`](../src/Nexaflow.Markdown/Mermaid/Sequence/Stages/ResolveNumbers.cs) →
[`SequenceBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Sequence/SequenceBuilder.cs), which reads the timeline down
the tree in the order it is written).
Drawn on the **shared layout tree**, so what is drawn is selectable and every word is the characters it was written as.
Supported: participants written where they are used or declared `participant A` / `actor A` to fix the order they stand
in, with a label `as Alice` or an `"alias"` in the `@{ … }` metadata against the name (the label wins), and the whole
stereotype set that metadata's `"type"` names — `actor`, `boundary`, `control`, `entity`, `database`, `collections`,
`queue`; `create participant B` and `destroy B`, which start a lifeline partway down and end one with a cross; every
message Mermaid draws — `->` `-->` `->>` `-->>` `-x` `--x` `-)` `--)`, `<<->>` and `<<-->>` both ways at once, and the
half heads `-|\` `-|/` `/|-` `\|-` and the sticks `-\\` `-//` `//-` `\\-`, each drawing its head at the end its
characters put it — with `()` running an end to the middle of a lifeline, `+`/`-` turning a bar on and off, and a
message to a participant itself drawn as a loop off its own lifeline; `activate`/`deactivate`, nested as deep as they
are written; `Note left of`, `Note right of` and `Note over A,B`; the frames `alt`/`else`, `opt`, `loop`, `par`/`and`,
`par_over`, `critical`/`option`, `break` and `rect`, nested as deep as they are written; `box … end` grouping a run of participants
behind a tint; `autonumber`, `autonumber off` and `autonumber 10 10` (hundredths and all); `link A: Label @ url`,
`links`, `properties` and `details`; `title`, `accTitle`/`accDescr`, comments — `%%`, and `#` where it starts no entity
code — a `;` ending a statement as a line ending does, entity codes and `<br>`; and a title from the front matter. **The drawing nests where the source does not**: the lines of the block are a list, and the picture is
a frame holding the messages written inside it, holding the frames written inside those — so a frame stands for the
whole of what was written from the word that opened it through its `end`, and a press on the room round a message means
the `alt` it is under. **A participant may lead somewhere**: a `link` line draws its label under the lifeline and a
press on it follows the url ([`LayoutActions`](../src/Nexaflow.Markdown/Layout/LayoutActions.cs)). **The front matter is
applied** ([`SequenceConfig`](../src/Nexaflow.Markdown/Mermaid/Sequence/SequenceConfig.cs)): `config: sequence:`
`activationWidth`, `diagramMarginX`, `diagramMarginY`, `actorMargin`, `width`, `height`, `boxMargin`, `boxTextMargin`,
`noteMargin`, `messageMargin`, `messageAlign`, `noteAlign`, `mirrorActors`, `bottomMarginAdj`, `rightAngles`,
`showSequenceNumbers`, `hideUnusedParticipants`, `actorFontSize`, `noteFontSize`, `messageFontSize`, `wrap`,
`wrapPadding`, `labelBoxWidth` and `labelBoxHeight` — every key Mermaid documents, on Mermaid's own defaults but one:
`rightAngles` is on unless it is turned off, so a message to a participant itself loops back square.
**Divergences from Mermaid:** a name ends at what a line is written with — a colon, a comma, a semicolon, an angle
bracket, a plus, the `@` opening its metadata — or at the characters of an arrow, so `Order-Service` is a name and
`Order->>Service` is a message, and typing into a name drops what would end one, a name here having no quotes to hold
it; a bare word is a box's colour only where CSS names one, a `#` opening a comment as it does in Mermaid; a menu of several links is set out under the participant rather than
popped, a layout tree popping none, so `forceMenus` changes nothing and `properties` and `details` are read and kept
with nothing drawn for them; a name and a label are drawn as the characters written, where Mermaid renders markdown in
them; and `useMaxWidth`, `arrowMarkerAbsolute`, `theme`, `look` and the font families and weights name a renderer, a
drawing style and fonts a page has.

**Git-graph sub-features** ([`GitParser`](../src/Nexaflow.Markdown/Mermaid/Git/GitParser.cs) →
its stage [`ResolveGraph`](../src/Nexaflow.Markdown/Mermaid/Git/Stages/ResolveGraph.cs), writing [its own nodes](../src/Nexaflow.Markdown/Mermaid/Git/GitNodes.cs) →
[`GitBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Git/GitBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and every branch name is the characters it was written
as. Supported: the way it runs after the keyword (`gitGraph LR:`, `TB:`, `BT:`, and the bare `gitGraph:`); `title`;
`commit` with `id:`, `tag:` and `type: NORMAL|REVERSE|HIGHLIGHT`, written one after another with only space between them;
`branch <name>` with `order:`, `checkout`/`switch <name>`, `merge <branch>` with a commit's own options, and
`cherry-pick id: "<commit>"` with `parent:` and `tag:`; a commit may be tagged more than once, and given a message in quotes
after `commit` or `msg:`; a name or a value may be in single quotes as well as double, a backslash keeping the character after
it, and run across line endings to its closing quote, as Mermaid's strings do — a branch called `"say \"hi\""` is the one
`'say "hi"'` checks out. A backslash typed into a string goes in kept by another. A branch takes its lane
as Mermaid orders them: by its `order:`, a branch asking none coming before any that asks for 1 or more, and the branch
everything starts on at `mainBranchOrder` (nought unless written); a commit follows the last commit on its branch, a merge
follows the branch merged in as well, and a cherry-pick follows the commit it takes, drawn dashed. A merge is ringed, a
cherry-pick drawn as a cherry, a reversed commit crossed through and a highlighted one squared off inside a square of the
lane's `gitInv` colour. **The lanes are a grid the lines run on**: each is a faint dashed line from its label — set right
against where the lane starts, over it running down the page and under it running up — to past its last commit, and lanes
stand as far apart as the ids and tags written between them need. A line between lanes runs along them through the
columns: out of a branch it turns at the commit it leaves, into a merge or a cherry-pick at the commit taking it, the
other way round where a commit stands in its way, and along a track of its own between the lanes where both ways are
blocked. An id is written on a faint backing (`commitLabelBackground`) so a line under it does not strike it through, and
nothing written is cut off at the edges. **What the history means together is said where it is wrong**: a branch made twice,
checked out or merged before it is made, or merged into itself; an id given to two commits; a commit picked that nothing
above writes; a cherry-pick of a commit on the branch it is picked onto, or onto a branch with nothing committed yet; a
cherry-pick of a merge that does not name which of the merge's parents it takes, or names one that is not a parent; and
a `type:` a git graph does not keep. An id given twice is said to be wrong — git gives no two commits one id — and is
drawn as Mermaid draws it, the id naming the newest commit given it. A cherry-pick is tagged `cherry-pick:<id>` (and
`|parent:<id>` for a merge) unless it is tagged itself, as Mermaid tags one. **The front matter is applied**
([`GitConfig`](../src/Nexaflow.Markdown/Mermaid/Git/GitConfig.cs)): `config: gitGraph:` `mainBranchName`,
`mainBranchOrder`, `showBranches`, `showCommitLabel`, `rotateCommitLabel` (an id turned where it is written, which a press
and a caret follow round) and `parallelCommits` (each commit one past what it follows, so branches made together run
level), and the `themeVariables` `git0…git7` lane colours, `gitBranchLabel0…7` label ink and `gitInv0…7` highlight
colours — a ninth lane taking the first's again — and the `commitLabel`/`tagLabel` colours and sizes. Mermaid's named
themes are read and kept; the graph is drawn in the app's palette with any `themeVariables` over it. Writing in
place: a branch's name is typed into in its label, and **renaming it where it is made renames it wherever it is checked
out or merged**; a name that cannot go bare is put in quotes, and a quote typed into a value in quotes goes in as
`#quot;`. Enter writes nothing: another `commit` is a line of its own. **Limitations:** an id and a tag are read as one value with its quotes, so they are
pressed rather than typed into.

**Mindmap sub-features** ([`MindmapParser`](../src/Nexaflow.Markdown/Mermaid/Mindmap/MindmapParser.cs) →
its stage [`ResolveRoot`](../src/Nexaflow.Markdown/Mermaid/Mindmap/Stages/ResolveRoot.cs) →
[`MindmapBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Mindmap/MindmapBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and every title is the characters it was written as.
Supported, as Mermaid documents it: `mindmap`, optional in a `mindmap` fence; a title written in quotes hard inside its
brackets — markdown strings included — running across line endings to the quote closing it, and one holding a quote
anywhere but hard inside its brackets (`root[The "best" idea]`) read as the characters written; a title written bare running
across line endings to its own closing bracket, and a `%%` in a title, or in an id written bare, being part of it — only one
after the brackets is a comment — as Mermaid's lexer reads them; a node as `id[Title]`,
`[Title]` or a bare `Title`, read as every outline
diagram's is ([`MermaidOutline`](../src/Nexaflow.Markdown/Mermaid/MermaidOutline.cs)); each pair of brackets its own shape —
`[…]` a square, `(…)` a pill, `((…))` a circle, `)…(` a cloud, `))…((` a bang, `{{…}}` a hexagon, and a bare id a softly
rounded box; the first node is the root and every later node hangs off the nearest node before it indented
less, so unclear indentation — deeper than an uncle, shallower than a sibling — still nests as Mermaid nests it, and a second
root is said to be wrong; `<br>` breaks a title's line; an `::icon(…)` line, drawn over the title of the node above it as the
Fluent UI icon it names ([`MermaidIcons`](../src/Nexaflow.Markdown/Mermaid/MermaidIcons.cs)); `:::class` lines (read); and `%%` comments.
**Drawn as a tidy tree** ([`DiagramTree`](../src/Nexaflow.Markdown/Layout/Mermaid/DiagramTree.cs)): the root in the
middle, its children taking turns either side of it, each node beside its parent with its subtree given the room it needs;
every node washed and edged in its branch's colour, and each branch sweeping in that colour from its parent's side into the
middle of its child's, thinning as it goes further out. Where the theme's `cScale` colours a branch, its nodes are filled solid. Mermaid's own mindmap layout is a force
simulation (`cose-bilkent`) that settles somewhere different every run; this is its `tidy-tree` layout, which is the same every
time, and what `layout:` names is read and kept.
**The front matter is applied** ([`MindmapConfig`](../src/Nexaflow.Markdown/Mermaid/Mindmap/MindmapConfig.cs)): `config:
mindmap:` `padding`, `maxNodeWidth` and `curve` (a B-spline, as `basis` draws it, where none is named; `useMaxWidth` read); and the `themeVariables:` `cScale0`…`cScale11`,
`cScaleLabel0`…`cScaleLabel11` and `cScaleInv0`…`cScaleInv11` for the branches, with `git0` and `gitBranchLabel0` for the root.
A colour nobody wrote is the theme's. **Not applied:** classes, since a mindmap declares none; markdown strings' formatting — `**bold**` is drawn as written, because what is drawn is
what is typed into, and hiding the asterisks would leave a caret nowhere to stand; and the `handDrawn` look.
**Written in place:** a title is typed into where it is drawn, on whichever of its wrapped lines is pressed; a quote, a closing
bracket or a comment typed into a title in brackets puts it in quotes, and a bracket typed into a bare title makes it a title in
quotes; Enter on a node starts another as far in as it.

**Kanban-board sub-features** ([`KanbanParser`](../src/Nexaflow.Markdown/Mermaid/Kanban/KanbanParser.cs) →
its stage [`ResolveColumns`](../src/Nexaflow.Markdown/Mermaid/Kanban/Stages/ResolveColumns.cs), which says it in
[its own nodes](../src/Nexaflow.Markdown/Mermaid/Kanban/KanbanNodes.cs) →
[`KanbanBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Kanban/KanbanBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and every title is the characters it was written as.
Supported, as Mermaid documents it: `kanban`, optional in a `kanban` fence; a title written in quotes hard inside its
brackets, and a node's metadata, each running across line endings to the mark closing it; a node as `id[Title]`, `[Title]`
or a bare `Title`, read as every outline
diagram's is ([`MermaidOutline`](../src/Nexaflow.Markdown/Mermaid/MermaidOutline.cs)), its title in any of Mermaid's brackets
bare or in quotes, and `<br>` breaking a line of it; the first node's indentation is a
column's, and a node indented further is a card in the column above it (one indented less than the first is said to be
wrong); a node's `@{ … }` metadata — `ticket`, `assigned`, `priority` (`Very High`, `High`, `Medium`, `Low`, `Very Low`),
`label`, `icon`, `shape` — values bare or quoted, a comma inside quotes kept, a comma between them or a key a row as YAML
writes them, a key nothing reads being read and setting nothing; a title in brackets holding a quote anywhere but hard inside
them, read as the characters written, a title written bare running across line endings to its own closing bracket, and a `%%`
in a title or a bare id being part of it, as Mermaid's lexer reads them; an `icon`, in the metadata or on an `::icon(…)`
line under the card, drawn before its title as the Fluent UI icon it names; `:::class` lines (read); and
`%%` comments. Drawn as a board: columns side by side as lanes, each `sectionWidth` wide and all as tall as the longest,
washed in the column's colour under a deeper heading holding its title and how many cards it has; each card a raised box in
its lane, its title wrapped at its top, a chip each for its ticket, its priority and its assignee under the title, and a
stripe down its left edge in its priority's colour (Very High → `Danger`, High → `Warning`, Low → `Accent`, Very Low → a
faded `Accent`) or, with no priority, its column's. A title is wrapped by the kit ([`DiagramText.Wrapped`](../src/Nexaflow.Markdown/Layout/Mermaid/DiagramText.cs)),
each line standing for the characters it holds.
**The front matter is applied** ([`KanbanConfig`](../src/Nexaflow.Markdown/Mermaid/Kanban/KanbanConfig.cs)): `config: kanban:`
`ticketBaseUrl` (a linked ticket drawn in the accent), `sectionWidth`, and `padding` and `useMaxWidth` (read); and the
`themeVariables:` `cScale0`…`cScale11` and `cScaleLabel0`…`cScaleLabel11` for the columns — the first column taking the
scale's third, as Mermaid numbers them — and `background`, `nodeBorder` and `textColor` for the cards. A colour nobody wrote
is the theme's. **Not applied:** following a ticket's link (which wants a press on a piece to reach the host); classes, since
a kanban board declares none; and the `handDrawn` look.
**Written in place:** a column's or a card's title is typed into where it is drawn, on whichever of its lines is pressed; a
quote, a closing bracket or a comment typed into a title in brackets puts it in quotes, and a bracket typed into a bare title
makes it a title in quotes; Enter on a column starts a card under it with its title still to write, and on a card another.
**Gantt-chart sub-features** ([`GanttParser`](../src/Nexaflow.Markdown/Mermaid/Gantt/GanttParser.cs) →
its stages [`ResolveSchedule`](../src/Nexaflow.Markdown/Mermaid/Gantt/Stages/ResolveSchedule.cs) and
[`ResolveTasks`](../src/Nexaflow.Markdown/Mermaid/Gantt/Stages/ResolveTasks.cs) →
[`GanttBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Gantt/GanttBuilder.cs)). What a task's schedule means depends on
the rest of the chart and on the day, so the stages say when each task runs and what the chart's settings mean, today being
the day the block is read; the builder gives each task its row.
Drawn on the **shared layout tree**, so what is drawn is selectable and every task's and section's name is the characters it
was written as. Supported, as Mermaid documents it: `title`; `section`s; tasks as `name :tags, id, start, end`, the tags
`active`, `done`, `crit`, `milestone` and `vert`, the id, start and end each left out as Mermaid allows; a start as a date or
`after` one or more ids (the latest end), or else the end of the task written before; an end as a date, a length of time
(`500ms`, `30s`, `30m`, `4h`, `3d`, `1.5d`, `2w`, `1M`, `1y`) or `until` one or more ids (the earliest start), an id no task has
standing for today; `dateFormat` in day.js tokens, read strictly, with `X`/`x` stamps
([`MermaidDate`](../src/Nexaflow.Markdown/Mermaid/MermaidTime.cs)); `axisFormat` in d3 directives
([`MermaidTimeFormat`](../src/Nexaflow.Markdown/Mermaid/MermaidTime.cs)); `tickInterval` and `weekday`; `excludes` and
`includes` (dates, days of the week, `weekends`, several lines merged) with `weekend friday|saturday`, an excluded day pushing a
length's end on and banded on the chart; `inclusiveEndDates`; `topAxis`; `todayMarker` styled (`stroke`, `stroke-width`,
`opacity`, `stroke-dasharray`) or `off`; `click … href` and `click … call` (the task's name set bold in the clickable colour);
and `%%` comments. `dateFormat` reads `DDD`/`DDDD` as the day of the year; `tickInterval` counts in Mermaid's units
(`millisecond` to `month`), and one that does not — `1year`, `1decade` — is said to be wrong and the dates chosen as if none
were written. Drawn as Mermaid lays it out: a row per task banded by its section, with a faint dashed line along it that its
bar sits on in the middle of the band; its section's name set right against the dates, the room left of them as wide as the
widest name needs; the name in its bar where it fits and beside it where it does not; a milestone's diamond half way through
its time; a marker's line down the chart with its name under it; dates along the foot.
What is wrong is said on the piece it is wrong in — a start that is no date in the chart's format, an end that is neither a date
nor a length, an id no task has, a first task with no start, a day `excludes` names that is none — and a task whose schedule
never comes to a start and an end is not drawn.
**The front matter is applied** ([`GanttConfig`](../src/Nexaflow.Markdown/Mermaid/Gantt/GanttConfig.cs)): `displayMode:
compact` at the top of the front matter or under `config: gantt:`; `config: gantt:` `titleTopMargin`, `barHeight`, `barGap`,
`topPadding`, `leftPadding`, `rightPadding`, `gridLineStartPadding`, `fontSize`, `sectionFontSize`, `numberSectionStyles`,
`axisFormat`, `tickInterval`, `topAxis`, `weekday`, `useWidth` and `useMaxWidth` (read); and the `themeVariables:` gantt colours
— `sectionBkgColor`, `altSectionBkgColor`, `sectionBkgColor2`, `excludeBkgColor`, `taskBkgColor`, `taskBorderColor`,
`taskTextColor`, `taskTextOutsideColor`, `taskTextDarkColor`, `taskTextClickableColor`, `activeTaskBkgColor`,
`activeTaskBorderColor`, `doneTaskBkgColor`, `doneTaskBorderColor`, `critBkgColor`, `critBorderColor`, `gridColor`,
`todayLineColor`, `vertLineColor`, `titleColor` and `textColor`. A bar nobody sizes is 16 tall with 10 between rows — slimmer
than Mermaid's 20 and 4 — and a bar's edge is fine unless it is active or critical; any other size nobody wrote is Mermaid's,
and a colour the theme's. The front matter's YAML may quote its keys and write comments after its values, and a quoted value
may run on over several lines.
The chart is as wide as its room; where nothing says how far apart the dates are, as many are marked as have room to be read.
A section's name wraps to the room left of the chart and breaks where a `<br>` says to; a milestone's name is set in italics.
**Not applied:** following a `click`'s link (which wants a press on a piece to reach the host) or its `call` (a JavaScript
callback, which there is nothing here to call), and `themeCSS`, which is CSS for an SVG.
**Written in place:** a task's name is typed into in its bar or beside it, a section's name at the left; a colon typed into a
task's name is not written, since a name runs to its colon; an id renamed where it is declared is renamed in every `after`,
`until` and `click` naming it; Enter on a task or a section starts a task with its name still to write.

**Quadrant-chart sub-features** ([`QuadrantParser`](../src/Nexaflow.Markdown/Mermaid/Quadrant/QuadrantParser.cs) →
its stage [`ResolvePoints`](../src/Nexaflow.Markdown/Mermaid/Quadrant/Stages/ResolvePoints.cs), which says it in
[its own nodes](../src/Nexaflow.Markdown/Mermaid/Quadrant/QuadrantNodes.cs) →
[`QuadrantBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Quadrant/QuadrantBuilder.cs)).
Drawn on the **shared layout tree**. Supported, as Mermaid documents it: `quadrantChart`; a `title`; `x-axis Low --> High`
and `y-axis Low --> High`, the high end optional and either end in quotes; `quadrant-1`…`quadrant-4` captions (the first top
right, then anticlockwise); points as `Name: [x, y]` from 0 to 1, a class after `:::` and a style after the position —
`radius`, `color`, `stroke-color`, `stroke-width` — laid over the class's; and `classDef` lines, written above the points
or below; a `;` ending a statement as a line ending does; and an axis's arrow as long as it is written (`--->`). The axes' ends stand out at the chart's corners, the y-axis's reading up its side; the x-axis's go over the chart
where there are no points and under it where there are, clear of any dot hanging over its edge. Each point's name goes under
its dot where that is clear, or wherever round the dot covers least of the other dots, names and axes' words; then each
caption, in the axes' colour, sits in the middle of its quadrant where that is clear, or at whichever edge or corner is
clearest. A quadrant stands for its caption's line, a dot for its
point. What Mermaid would refuse is said beneath — a position outside 0 to 1 or not two numbers, a style key nobody knows; a
class no `classDef` writes styles nothing, as in Mermaid. **The front matter is applied** ([`QuadrantConfig`](../src/Nexaflow.Markdown/Mermaid/Quadrant/QuadrantConfig.cs)):
`config: quadrantChart:` `chartWidth`, `chartHeight`, `titleFontSize`, `quadrantLabelFontSize`, `x`/`yAxisLabelFontSize`,
`pointLabelFontSize`, `pointRadius`, `xAxisPosition`, `yAxisPosition` and the border widths; and `themeVariables`
`quadrant1Fill`…`quadrant4Fill`, `quadrant1TextFill`…`quadrant4TextFill`, `quadrantPointFill`, `quadrantPointTextFill`, the
axis text fills, the border fills and `quadrantTitleFill`. Mermaid's paddings are not applied.
**Written in place:** a caption, an axis's end and a point's name are typed into where drawn; a colon, quote, bracket or
semicolon typed into bare text puts it in quotes; a class renamed in its `classDef` is renamed in the points taking it; Enter on a
caption starts the next quadrant's and elsewhere a point with its name still to write.

**XY-chart sub-features** ([`XyParser`](../src/Nexaflow.Markdown/Mermaid/Xy/XyParser.cs) →
[`XyBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Xy/XyBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and each category, title and name is the characters it
was written as. Supported, as Mermaid documents it: `xychart` / `xychart-beta`, **vertical** (default) or **`horizontal`**;
a `title`; a categorical x-axis (`x-axis "Month" [jan, "feb 2"]`) or a numeric range (`x-axis title 0 --> 100`); a y-axis
with a title and a range (`y-axis "Revenue" 4000 --> 11000`), either left out — the range then the values' own, from
nought where there are bars, widened to round numbers; `bar` and `line` series, named or not (a named series has a
legend row), bars side by side where several share a slot and lines over them; labels on line points
(`line [540 "PaLM", 7]`); signed and leading-point values (`+1.3`, `.6`, `-.34`); `%%` comments; and a `;` ending a statement as a line ending does, statements
following one another on a row — the header's first among them — and a list hard against its word (`bar[1, 2]`). What is in quotes runs
to the quote that closes it, across a line ending and past a `%%`, as in Mermaid. In an `xychart` fence the header is optional. A bar stands for its
value and a line for its series; over a numeric x-axis the values are spread from the range's start to its end. What
Mermaid would refuse is held with the reason beneath — categories on a y-axis, a value that is no number, a list never closed.
**The front matter is applied** ([`XyConfig`](../src/Nexaflow.Markdown/Mermaid/Xy/XyConfig.cs)): `config: xyChart:`
`width`, `height`, `showTitle`, `titleFontSize`, `showLegend`, `legendFontSize`, `legendPadding`, `chartOrientation`,
`showDataLabel`, `showDataLabelOutsideBar`, `useMaxWidth`, and each axis's `xAxis:`/`yAxis:` `showLabel`,
`labelFontSize`, `showTitle`, `titleFontSize`, `showTick`, `tickLength`, `showAxisLine` and `axisLineWidth`; and
`themeVariables: xyChart:` `backgroundColor`, `titleColor`, `dataLabelColor`, `legendTextColor`, the eight
`xAxis…Color`/`yAxis…Color` keys and `plotColorPalette`. A size nobody wrote is the app's own, and a colour the theme's.
The upright axis's title is **turned a quarter turn** to read up the axis, as Mermaid sets it, and it is still typed into where
it is drawn: a press in turned words means the letter under the pointer, and the caret and the wash over a stretch of them are
turned with them (`LayoutPiece.Turned`).
**Not applied:** each axis's `labelRotation`, which would turn its tick words as well — the turning is there, but the room an
axis leaves for its words is worked out square, so turned tick words would want that worked out again. And
`plotReservedSpacePercent`, `titlePadding`, `labelPadding` and `tickWidth`, which size Mermaid's own layout.
**Written in place:** a category is typed into under its tick, an axis's title where it is drawn, and a series' name in
its legend row; a word given a space or a bracket is put in quotes; a category deleted to nothing leaves a hole; Enter
on a series starts another of its kind with its values still to write.

**Radar-chart sub-features** ([`RadarParser`](../src/Nexaflow.Markdown/Mermaid/Radar/RadarParser.cs) →
its stages [`ResolveCurves`](../src/Nexaflow.Markdown/Mermaid/Radar/Stages/ResolveCurves.cs) and
[`ResolveOptions`](../src/Nexaflow.Markdown/Mermaid/Radar/Stages/ResolveOptions.cs), which say it in
[its own nodes](../src/Nexaflow.Markdown/Mermaid/Radar/RadarNodes.cs) →
[`RadarBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Radar/RadarBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and each label is the characters it was written as.
Supported, as Mermaid documents it: `radar-beta` (with or without a colon); a `title`, on its own line or in the front
matter; `axis` lines naming axes as bare ids (`axis A, B, C`) or `id["Label"]` — a label in double quotes or single, a backslash
keeping a quote or a backslash in it, and running across a line ending to its closing quote — several to a line; `curve` lines naming
curves with their values in braces, several to a line — **positional** (`curve c["Label"]{1, 2, 3}`, one per axis in the
order the axes are written, wherever they are written) or **keyed** (`curve c{ axisId: value, … }`); the options `min`
(0), `max` (the greatest value where none is written), `ticks` (5 rings; a fraction spaces them by it and draws one more, past the spokes' ends, as Mermaid does), `graticule circle|polygon` and `showLegend`,
several to a line with a comma between them or none; statements following one another on a row with nothing between them
(`axis a, b, c curve x{1, 2, 3}`), the header's first among them, a title running to the end of its row; and `%%` comments. The first axis points up and the rest follow clockwise; a curve
reaches along each axis as far as its value is from `min` to `max`, rounded by `curveTension` over circles and straight
over a polygon, and the legend sits right of the chart, or under it where the room is too narrow. Beyond Mermaid, a name
may be written in quotes and a label without them. What Mermaid would refuse is drawn as far as it goes with the reason
beneath — a curve not giving each axis one value, a value naming no axis or mixing the two kinds, an axis written twice,
values never closed, an option set to something it cannot be. A curve's values may run across several lines, with a `%%`
comment on any of them; braces never closed before the next curve opens its own end with their line. In a `radar` fence
the header is optional.
**The front matter is applied** ([`RadarConfig`](../src/Nexaflow.Markdown/Mermaid/Radar/RadarConfig.cs)): `config: radar:`
`width`, `height` (the radius is half the smaller), `margin*`, `axisScaleFactor`, `axisLabelFactor`, `curveTension` and
`useMaxWidth`; `config: themeVariables: radar:` `axisColor`, `axisStrokeWidth`, `axisLabelFontSize`, `curveOpacity`,
`curveStrokeWidth`, `graticuleColor`, `graticuleOpacity`, `graticuleStrokeWidth`, `legendBoxSize` and `legendFontSize`;
and `themeVariables` `titleColor`, `fontSize` and `cScale0`…`cScale11`. A size nobody wrote is the app's own, and a colour
the theme's.
**Written in place:** an axis's label (or its name) is typed into at the end of its spoke, and a curve's in its legend
row; an axis renamed is renamed in every value naming it, bare or in quotes; Enter on a curve starts another curve with a
hole for its name, on an axis another axis, and on an option nothing; a label deleted to nothing leaves a hole. A quote
typed into a label in quotes is written `#quot;`, and a backslash typed into a label or a name is kept by another.
**Ishikawa-chart sub-features** ([`IshikawaParser`](../src/Nexaflow.Markdown/Mermaid/Ishikawa/IshikawaParser.cs) →
[`IshikawaBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Ishikawa/IshikawaBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and every cause is the characters it was written as.
Supported, as Mermaid documents it: `ishikawa-beta` (alias `ishikawa`); the **first line is the event** (the fish's head),
on the header line or its own; every later line is a cause, nested by indentation as Mermaid nests it — the first cause's
indentation is where causes start, however the event is indented, and a line sits under the nearest line before it
indented less; a line is its text to its end, `%%` starting a line is a comment; in an `ishikawa` fence the header is optional. Drawn as Mermaid draws it: the event in
the head on the right, the spine running left from it, the event's causes boxed at the ends of bones slanting off the spine
above and below in turn, and every cause further in on a bone of its own off its parent's — level where its parent's
slants, slanting where its parent's is level — the bones' lengths shared out by how many causes each side holds.
**The front matter is applied** ([`IshikawaConfig`](../src/Nexaflow.Markdown/Mermaid/Ishikawa/IshikawaConfig.cs)):
`config: ishikawa:` `diagramPadding` and `useMaxWidth` (read, the diagram drawn to its content), `config: fontSize`, and
`themeVariables:` `lineColor`, `mainBkg` and `textColor`; a front-matter `title:` is set over the diagram. A fine bone's
arrowhead is half the size of a cause's, as Mermaid sizes its heads by the line they end. Nexaflow's own
`config: ishikawa: singleBone: true` draws the diagram another way: the spine running into the event in an accented box, each
of the event's causes on one short bone off it — above and below in turn — named in a chip of its own colour, and everything
under a cause listed beside a stem running out from its chip, each level further in and quieter.
A cause's words wrap onto several lines where they are long, as Mermaid wraps them — the event's at thirteen characters and a
cause's at fifteen — each line typed into as the characters it holds.
**Not applied:** the `handDrawn` look, which is a look for every Mermaid diagram rather than this one.
**Written in place:** the event is typed into in the head, a cause in its box or beside its bone.
**Sankey sub-features** ([`SankeyParser`](../src/Nexaflow.Markdown/Mermaid/Sankey/SankeyParser.cs) →
[`SankeyBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Sankey/SankeyBuilder.cs)).
A flow to a line, written as the three columns of a CSV row — where it comes from, where it goes, and what it is worth.
**Nothing declares a node**: the nodes are the names the flows are written between, in the order they are first written,
which is the order they are stacked in and the colour each takes. A field holds anything but a comma and a quote as it is;
one given either is written in quotes, and a quote between those is written twice. Each node is drawn as a bar as tall as
it is worth — whatever flows into it or out of it, whichever is the more — in a column as far along as the longest run of
flows reaching it, and each flow as a ribbon as thick as it is worth, leaving and arriving stacked in the order the flows
are written. Every column is drawn to one scale, so the tallest of them fills the height. **Everything drawn stands for
what was written**: a ribbon for the row it was written on, a bar for the row that first named it, and a name is the
characters written, typed into where it is drawn — a name given a comma or a quote being put in quotes as it is typed.
Enter writes nothing: a flow is a source, a target and an amount, so another one is a line of its own. **The front matter is applied**
([`SankeyConfig`](../src/Nexaflow.Markdown/Mermaid/Sankey/SankeyConfig.cs)): `config: sankey:` `width`/`height` (the least
it is drawn at), `linkColor` (`source`, `target`, `gradient` or a colour of its own), `nodeAlignment`
(`justify`/`center`/`left`/`right`), `showValues` with `prefix`/`suffix`, and this renderer's own `nodeWidth`,
`nodePadding`, `labelStyle` (`plain`/`outlined`) and `nodeColors` map. A title is the front matter's, Mermaid's sankey
having no title line of its own. What a flow is worth may be in quotes, and is read as Mermaid reads it, by JavaScript's
`parseFloat`: the number it starts with, anything after that kept as words. A flow worth less than nought counts for nought,
as one worth nought does. **Divergences from Mermaid:** a row is a line, where RFC 4180 lets a quoted field run
across two of them; a fourth column is read as part of what the flow is worth, and said to be no number, where Mermaid
reads three and stops; and `%%` comments are skipped here, which Mermaid's sankey reads as part of a name.

**ER-diagram sub-features** ([`ErParser`](../src/Nexaflow.Markdown/Mermaid/Er/ErParser.cs),
its stages [`ResolveGroups`](../src/Nexaflow.Markdown/Mermaid/Er/Stages/ResolveGroups.cs) and [`ResolveJoins`](../src/Nexaflow.Markdown/Mermaid/Er/Stages/ResolveJoins.cs),
[`ErBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Er/ErBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and every word is the characters it was written as.
Supported: entities — bare `NAME`, quoted `"name with space"`, named in any alphabet, or aliased `id[Alias]` /
`id["Multi word"]` — each with an optional `{ … }` block of attributes, read as what it holds, what it is called, the keys it
is (`PK`, `FK`, `UK`, comma-separated, and a name written `*id` saying `PK` without writing it) and what it says it is for in
quotes, with array and parameterised types
(`string[]`, `string(99)`, `string?`), an attribute named with brackets (`tags[]`) or in backticks, and the braces read where
they stand — `CUSTOMER { string name PK }`, `CUSTOMER {}`, a `}` after the last attribute; the whole relationship set in **both** the symbol form (`||--o{`, `}o..o{`, either
spelling at either end, even with no space round it) and the **word-alias** form (`one to zero or more`,
`many(0) optionally to 0+`), `--`/`to` identifying against `..`/`-.`/`.-`/`optionally to` not, with `: what it is called`;
`subgraph … end` boxes, nested as deep as they are written, named in quotes (`subgraph "Customer Domain"`) or labelled
`subgraph id ["The title"]`, and joined by a relationship naming one by its id or its quoted name, written above the subgraph or below it; `direction`;
`classDef`, `class A,B blue,bold`, `:::` (several classes at once) and `style`; `accTitle`/`accDescr`; comments; and a title
from the front matter. **An entity is its name over its attributes**, a rule the width of the box between them, and the
attributes are **set in columns** so they read down as well as across, which is how Mermaid sets them. **A subgraph holds its
entities in the layout**, so pressing an entity means that entity and pressing the room round it means the subgraph, which
stands for the whole `subgraph … end` it was written as. **The front matter is applied**
([`ErConfig`](../src/Nexaflow.Markdown/Mermaid/Er/ErConfig.cs)): `config: er:` `minEntityWidth`, `minEntityHeight`,
`entityPadding`, `fontSize`, `nodeSpacing`, `rankSpacing`, `diagramPadding`, `titleTopMargin`, `fill`, `stroke` and
`layoutDirection` (where the body has no `direction` line of its own), and the shared `markdownAutoWrap` — every key Mermaid
documents. **Divergences from Mermaid:** a
name ends at the punctuation a relationship is drawn with, so one holding anything else is written in quotes, and a rename
drops what a bare name cannot hold, since a `style` line names one bare; what a relationship is called is read to the end of
its line, where Mermaid reads one word unless it is quoted; a name and a comment are drawn as the characters written, where
Mermaid renders markdown in them; a `#` comment is not read, only `%%`; and `useMaxWidth`, `theme`, `look` and `layout` name a
renderer, a drawing style and a layout engine.

**Venn sub-features** ([`VennParser`](../src/Nexaflow.Markdown/Mermaid/Venn/VennParser.cs) →
its stages [`GroupRegions`](../src/Nexaflow.Markdown/Mermaid/Venn/Stages/GroupRegions.cs), [`ResolveRegions`](../src/Nexaflow.Markdown/Mermaid/Venn/Stages/ResolveRegions.cs) and [`ResolveStyles`](../src/Nexaflow.Markdown/Mermaid/Venn/Stages/ResolveStyles.cs) →
[`VennBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Venn/VennBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and each label is the characters it was written as.
Supported, as Mermaid documents it: `venn-beta`; a `title`, quoted or not; `set id["Label"]:size`, a name bare or in
quotes and a label as `["Label"]` or `[Label]`; `union A,B["Label"]:size` over two sets or more, each written above it;
`text` items indented under a set or a union, or written at the start of a line naming their region first
(`text A,B AB1["OpenAPI"]`), called by a word, a number or words in quotes; `style` of a set, a union (`style A,B`) or
an item, setting `fill`, `color`, `stroke`, `stroke-width` and `fill-opacity`; and `%%` comments on a line of their own
or closing one. **Areas mean sizes:** a circle's area is its set's size — ten where none is written — and two circles
overlap by their union's — ten over the square of the count where none is — placed as Mermaid's venn.js places them; a
union of three sets or more implies an overlap of a quarter of the smaller set for each pair it covers, so it has a
region to sit in, while a size written for what three sets or more share is fitted along with every pair's, as venn.js
fits it; sets nothing says overlap stand apart. A region's words sit where it has most room: a set with no
label shows its name, a union with none the names of its sets, and items stack under the label, spreading into columns
only where a column would run out of the region. What Mermaid would refuse is drawn where it plainly belongs with the
reason beneath — a union naming a set not written above it, an item with no region or indented against the rule, a style
naming nothing or setting something no style sets, a size that is no number.
**The front matter is applied** ([`VennConfig`](../src/Nexaflow.Markdown/Mermaid/Venn/VennConfig.cs)): `config: venn:`
`width`, `height`, `padding` (15), `useMaxWidth` and `useDebugLayout` (a cross at each circle's centre and a box round
each region's words), and the `themeVariables` `venn1`…`venn8`, `vennTitleTextColor` and `vennSetTextColor`. A width
or height nobody wrote is the app's own, and a colour the theme's.
**Written in place:** a label is typed into where it is drawn; Enter on a set or a union starts an item in it and on an
item another in the same region, with a hole for its name — a new set anywhere else; a label deleted to nothing leaves
a hole; and Backspace in an item nothing has been written in takes it back. A character a place cannot hold is escaped as it is
typed: a bare name or a bracketed label is put in quotes, and a quote in quotes is written `#quot;`, which is drawn as a
quote. A set or an item renamed where it is declared is renamed wherever it is used — in the unions, the items naming
their region and the styles — unless another set or item already has the name. Shift+click chooses from the caret to the
press, and Ctrl+click adds a region, a label or an item to what is chosen. Pressing a circle chooses its set and the items
in it, and pressing where a union's circles overlap chooses the union. **Limitations:** a diagram is drawn in the app's
theme, so Mermaid's `redux-color` theme, `neo` look and hand-drawn look are not.

**Architecture sub-features** ([`ArchitectureParser`](../src/Nexaflow.Markdown/Mermaid/Architecture/ArchitectureParser.cs) →
its stage [`ResolveArchitecture`](../src/Nexaflow.Markdown/Mermaid/Architecture/Stages/ResolveArchitecture.cs) →
[`ArchitectureBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Architecture/ArchitectureBuilder.cs)).
**The sides an edge leaves by are what say where things sit**: `db:R -- L:server` puts the server to the right of the
database, and walking the edges out from each service in turn lays the whole diagram on a grid — which is where Mermaid
starts too, before handing the result to a force-directed solver to settle. Here the walk is the answer, so the same
diagram is drawn the same way every time. Supported: `group id(icon)[Title]` nested with `in parent`;
`service id(icon)[Title] in group`, or words shown in the icon's place in quotes (`service fn "λ"[Lambda]`); `junction`, drawn as the dot
its edges meet at; edges `id{group}?:SIDE {<}?--{>}? SIDE:id{group}?`, space allowed round each colon, with a head at either end or both, the `{group}`
that reaches the group a service is in, and `-[reads]-` to say what an edge is; a title as words — a quote among them anywhere but hard inside its bracket, `[The "main" DB]` — or in quotes, double or
single, a backslash keeping a quote or a backslash in it and running across a line ending to its closing quote, as
Mermaid's grammar writes one; `align row` and `align column`; a `title` and the accessibility lines; and, in an
`architecture` fence, no header. A quote typed into a title in quotes is written `#quot;`, and a backslash is kept by
another. An icon of a pack the app ships is drawn as itself — `material-icon-theme:docker` — and any
other as the Fluent UI icon drawing the same thing
([`MermaidIcons`](../src/Nexaflow.Markdown/Mermaid/MermaidIcons.cs)) — the five Mermaid ships, `cloud`, `database`, `disk`,
`internet` and `server`, and a pack's where the app has one, `fa:user` a person — and one the app draws none of is written out
as what it is called, which says as much as a picture nobody has. **Everything drawn
stands for what was written** — a group holds its services in the layout, so pressing a service means that service and
pressing the room round it means the group; what is written under a service is the characters written, or of its id where
nothing else is, typed into where it is drawn. What a bare id cannot hold is dropped, and Enter writes nothing: another
service is a line of its own. **The front matter is applied**
([`ArchitectureConfig`](../src/Nexaflow.Markdown/Mermaid/Architecture/ArchitectureConfig.cs)): `config: architecture:`
`iconSize`, `fontSize`, `padding`, `nodeSeparation` and `idealEdgeLengthMultiplier`, the last being how far apart two
services sharing a cell are spread. **Divergences from Mermaid:** Mermaid keeps one neighbour per side of a service, so
three services reaching a fourth the same way land two deep and `align` exists to pull them apart — here they all land in
one cell and the cell spreads them, across or down as `align` asks, so nothing is ever drawn on top of anything; Mermaid
reads three of the four side pairings one way and the fourth the other, so an edge leaving sideways and arriving at a top
puts that end above rather than below, where here all four read the same way; and `randomize`, `seed`, `numIter` and
`edgeElasticity` steer a solver this does not run.

**Swimlane sub-features** ([`SwimlaneParser`](../src/Nexaflow.Markdown/Mermaid/Swimlane/SwimlaneParser.cs), reading with the flowchart's pieces, and the flowchart's stages →
[`SwimlaneBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Swimlane/SwimlaneBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and every word is the characters it was written as.
**A swimlane is a flowchart**, read by the flowchart's own grammar and stages and drawn by the flowchart's own drawing — which
is how Mermaid reads and draws it too, one parser and one renderer differing only in the layout — so everything in the flowchart section
above holds here: every node shape, every link, `&`, chains, nested subgraphs, `classDef` / `class` / `:::` / `style` /
`linkStyle`, `click`, `id@{ … }` metadata, `accTitle` / `accDescr`, and the `config: flowchart:` keys.
What differs is **the lanes**. A `subgraph` written outside them all is a lane rather than a box: a band running the whole
length of the chart with the lane's own name in a strip at the near end of it — turned a quarter turn to read up the band
where the chart runs across the page (`LR`/`RL`), and flat across the top of it where it runs down (`TB`/`TD`/`BT`). A lane
is named `subgraph id [Label]`, or in words (`subgraph Sales team`), the name being its title as well. **A lane's steps come
one to a rank**, so every step of a lane's own work is a row — or a column — of its own; and **work handed to another lane
goes across rather than on**, leaving what it reaches where that lane's own work has got to, which is what keeps the lanes
in step with each other. Only the name strip is filled, each lane taking a colour of its own, so the lanes are told apart
without colouring over the work; a lane and its strip both stand for the whole of the `subgraph … end` the lane was
written as, so pressing anywhere in the band that nothing else stands means the lane, and everything drawn in it stands
for a stretch of what the lane itself stands for. A subgraph nested inside a lane is still a box, laid out in
its own space within the band; a node in no lane at all sits in a band of its own before them all; and a lane with nothing
written in it yet is still a band. **The front matter is applied**
([`SwimlaneConfig`](../src/Nexaflow.Markdown/Mermaid/Swimlane/SwimlaneConfig.cs)): `config: swimlane:`
`ignoreCrossLaneEdges` (`false` asks for a handoff to count like any other link and hold what it reaches a rank on) and
`automaticLaneOrdering` (which sets the lanes across in an order that keeps the handoffs between them short rather than the
order they are written in); everything else a swimlane is drawn by is the flowchart's own `config: flowchart:` block, as it
is in Mermaid. **Divergences from Mermaid:** `automaticLaneOrdering` settles on an order by swapping neighbouring lanes
while that shortens the handoffs, where Mermaid restarts the same search from several shuffles of the written order, so a
chart with several equally short orders may pick a different one; `lineHops` draws a small arc or a gap where two lines
cross, and a line here is drawn where it runs; `direction` inside a lane is read and changes nothing, a lane running the
chart's own way because its band is the chart; a link naming a lane rather than a node in it is not drawn, a lane being
where work happens rather than a step in it; and `layout`, `look`, `theme` and `optimizeRanksByCrossings` name a layout
engine, a drawing style, a palette and a knob on a layering pass none of which is here.

**Cynefin sub-features** ([`CynefinParser`](../src/Nexaflow.Markdown/Mermaid/Cynefin/CynefinParser.cs) →
[`ResolveDomains`](../src/Nexaflow.Markdown/Mermaid/Cynefin/Stages/ResolveDomains.cs) →
[`CynefinBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Cynefin/CynefinBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and every item is the characters it was written as.
Supported: `cynefin-beta`, with or without its colon and optional in a `cynefin` fence; what an item or a label says in
double quotes or single, a backslash keeping a quote or a backslash in it and running across a line ending to its closing
quote, as Mermaid's grammar writes one — a string opening only where that grammar puts one, so an apostrophe in a bare item
is a character like any other; optional `title`; the five domain words — `clear`, `complicated`, `complex`, `chaotic` and
`confusion` — each opening its domain where it is a line of its own or has items in quotes after it on its line
(`complex "Probe" "Sense"`), and every line after it an item in that domain — items in quotes several to a line, as Mermaid
reads them —
written in quotes or bare (a line starting with a domain's word and saying more than it is an item, and a domain opened
twice is the one domain); and transitions `domainA --> domainB : "label"`, the label optional and the arrow needing no
space round it. An item written before any domain is opened, and a transition to anything that is no domain, say so
where they are written. The four practised domains are drawn in the corners of a grid — complex top left, complicated
top right, chaotic bottom left, clear bottom right — with `confusion` a cloud in the middle and the four boundaries
sweeping the same way round into it, which is the swirl. The boundary at the foot of the grid is the **cliff**, the fall
from clear into chaotic, drawn heavier than the rest as the framework draws it. Each domain says how it is worked under
its name — the decision model and the practice it asks for, `Probe → Sense → Respond` and `Emergent Practices` — which
Mermaid shows unless the front matter says not to. Each domain's items are carded in its outer corner and disorder's are
set inside the cloud; **the grid and the cloud grow to hold what is written in them**, so nothing is trimmed away, and a
movement that would cross the middle bends round the cloud instead. **Mermaid caps disorder at three items with a `+N
more` badge; this renderer draws them all**, because nothing written should be hidden from the reader writing it.
**The front matter is applied** ([`CynefinConfig`](../src/Nexaflow.Markdown/Mermaid/Cynefin/CynefinConfig.cs)):
`config: cynefin:` `width`/`height` (the least the grid is drawn at), `padding` and `showDomainDescriptions`, and the
`themeVariables: cynefin:` domain backgrounds (`complexBg`/`complicatedBg`/`clearBg`/`chaoticBg`/`confusionBg`) with
`boundaryColor`/`boundaryWidth`, `cliffColor`/`cliffWidth`, `arrowColor`/`arrowWidth`, `labelColor`/`domainFontSize` for
a domain's name and `textColor`/`itemFontSize` for its items and description — each read under `themeVariables:` itself
as well, else the theme's own. **Not applied:** `boundaryAmplitude` and `seed`, which wave Mermaid's boundaries and hold
that waviness still for its own image tests. Writing in place: an item's words, disorder's and a movement's label are typed
into where they are drawn; Enter under a domain or an item starts another item with a hole for its words, and anywhere
else the word opening a domain; and text typed in that would open a domain, title the diagram, or hold an arrow, a quote
or a comment is put in quotes.

**Timeline sub-features** ([`TimelineParser`](../src/Nexaflow.Markdown/Mermaid/Timeline/TimelineParser.cs) →
[`ResolveEvents`](../src/Nexaflow.Markdown/Mermaid/Timeline/Stages/ResolveEvents.cs) →
[`TimelineBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Timeline/TimelineBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and every period and event is the characters it was
written as. Supported: `title`; `section`; `period : event : event`, with further events on lines starting with `:`;
`<br>` line breaks; `#colon;` and Mermaid's other entity codes ([`MermaidText`](../src/Nexaflow.Markdown/Mermaid/MermaidText.cs));
`direction LR|TD` on a line with no colon in it (also `timeline TD`, and `TB` for down); `#` comment lines; and
`accTitle`/`accDescr`. An event runs to the next colon with a space after it, as Mermaid's grammar splits one, so a time
(`10:30`) or a link stays in it. A period stands for its line, an
event for what it says where it says it, and a band for its `section` line; periods written before any section are a
section of their own with no name, and a line of events written before any period says so where it is written. Colour
follows Mermaid's rule — with sections every period in one takes that section's slot, without them each period takes the
next. **The front matter is applied** ([`TimelineConfig`](../src/Nexaflow.Markdown/Mermaid/Timeline/TimelineConfig.cs)):
`config: timeline:` `disableMulticolor` (everything on the first slot) and `padding`, and the `themeVariables` slots
`cScale0…11` / `cScaleLabel0…11` (kept by the number they were written for, else the theme's own bank). Writing in
place: a period's name, an event and a section's name are typed into where they are drawn — text holding an entity code
is worked out, so it is pressed rather than typed into — Enter under a period or its events starts another event, and a
colon typed in goes in as `#colon;`, which is how Mermaid writes one inside what something says. **Limitations:** labels wrap at a fixed column width rather than Mermaid's `useMaxWidth` fit.

**Journey sub-features** ([`JourneyParser`](../src/Nexaflow.Markdown/Mermaid/Journey/JourneyParser.cs) →
[`JourneyBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Journey/JourneyBuilder.cs)).
Drawn on the **shared layout tree**, so what is drawn is selectable and every task and actor is the characters it was
written as. Tasks run left to right under a band per section; over each task a **face** floats as high as it scored
(drawn from strokes — no emoji font), coloured by mood from the palette's success/warning/danger tokens: 5–4 smile, 3
flat, 2–1 frown. Each actor takes a colour, shown in a legend along the top and as a mark on every task they take part
in. Supported: `title`; `section`; `Task name: score: actor, actor` (a task may have no actors, and tasks before any
`section` are a group of their own with no name); `%%` and `#` comments; and `accTitle`/`accDescr`. A task stands for its line,
a band for its `section` line, a face for the score it shows, and an actor's mark for where they are named on that
task's line. **A score is any number**, as Mermaid reads one: a face for a score past 1 to 5 floats at the end of the scale it passes. **The front matter is applied**
([`JourneyConfig`](../src/Nexaflow.Markdown/Mermaid/Journey/JourneyConfig.cs)): `config: journey:`
`width`/`height`/`boxMargin`/`taskFontSize`, the colour lists `actorColours`/`sectionFills` (written in brackets or as the
lines under the key), and the `themeVariables` `fillType0…7` slots behind the sections' list. Writing in place: what a
task says, a section's name and an actor's name in the legend are typed into where they are drawn; **an actor renamed in
the legend is renamed in every task they take part in**; Enter under a task starts another, scored in the middle with its
name still to write; and a colon, a comma or a per cent sign typed in goes in as the entity code standing for it, those
being what a line is read by. **Limitations:** actors are matched by name, ignoring the space round it; `useMaxWidth` and
`leftMargin`/`rightMargin` are read and kept, not applied.

**Block sub-features** ([`BlockParser`](../src/Nexaflow.Markdown/Mermaid/Block/BlockParser.cs) →
its stage [`ResolveBlocks`](../src/Nexaflow.Markdown/Mermaid/Block/Stages/ResolveBlocks.cs) →
[`BlockBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/Block/BlockBuilder.cs)).
**Where a block is drawn is what its author wrote** — the whole point of the type, and why nothing here works out a position.
A grid is laid out in the `columns N` it is given, or in one row where it is given none or `auto`; blocks fill it left to
right and wrap as the columns fill; `id:2` takes that many of them; `space` / `space:3` leaves cells empty; and
`block:ID … end`, or an anonymous `block … end`, nests a grid of its own inside a cell, with its own `columns`. A word is a keyword only in lowercase and starts a statement
wherever it stands, as Mermaid's lexer reads it, so `columns 3 a b c` and `block:G a b end` may each be written on one line. Every cell of
a grid is the size of the largest block in it, a block spanning columns being that much wider, and a composite drawn bigger
than it asked for — because something beside it was wider — grows the blocks inside it to fill what it got. A block is drawn
in the shape its brackets say, the fourteen Mermaid writes
([`MermaidShapes`](../src/Nexaflow.Markdown/Mermaid/MermaidShapes.cs)): `[]`, `()`, `([])`, `[[]]`, `[()]`, `(())`, `((()))`,
`>]`, `{}`, `{{}}`, `[//]`, `[\\]`, `[/\]`, `[\/]`. A block arrow `id<["label"]>(right)` is drawn as a shaft and a head for
every direction it points — `right`/`left`/`up`/`down`, `x` and `y` for a pair of opposites, and any of them combined with
commas. Links join the blocks written either side of them: `-->`, `---`, `--x`, `--o`, `<-->`, the thick `==>`, the dotted
`-.->`, the invisible-in-Mermaid `~~~`, and `-- "X" -->` with what is written on it over the middle of the line.
`classDef`, `class` and `style` colour the blocks, above them or below them, the `default` class being what every block starts
from and a `style` line winning over the classes it is given; `fill`, `color`, `stroke`, `stroke-width`, `fill-opacity` and
`stroke-dasharray` are applied. **Everything drawn stands for what was written** — a composite holds its own blocks in the
layout, so pressing one means that block and pressing the room round it means the composite; what is drawn on a block is the
characters of its label, or of its id where nothing else says anything, and is typed into where it is drawn. What a bare id cannot hold is dropped rather
than written, and Enter writes nothing: another block is a line of its own.
**The front matter is applied** ([`BlockConfig`](../src/Nexaflow.Markdown/Mermaid/Block/BlockConfig.cs)): `config: block`
`padding`. A link written at the end of a row, or at the start of the next, joins what stands either side of the line ending, as
Mermaid's lexer reads a block diagram without caring where its lines end; and a `class` or `style` line naming no block, or a
class no `classDef` writes, styles nothing. **Divergences from Mermaid:** Mermaid has no `title` line in a block
diagram and neither does this, so a title is the front matter's; a block whose span overruns the columns left on its row is
drawn to the end of that row rather than outside the grid; a label written with no id before it reads as a block still being
written, where Mermaid needs the id; and `useMaxWidth` is not applied, the block being drawn at the size its blocks come to.

**C4 sub-features** ([`C4Parser`](../src/Nexaflow.Markdown/Mermaid/C4/C4Parser.cs) →
its stages [`ResolveBoundaries`](../src/Nexaflow.Markdown/Mermaid/C4/Stages/ResolveBoundaries.cs), which gathers each boundary
with the lines written in it, and [`ResolveMacros`](../src/Nexaflow.Markdown/Mermaid/C4/Stages/ResolveMacros.cs), which says
what each macro means →
[`C4Builder`](../src/Nexaflow.Markdown/Layout/Mermaid/C4/C4Builder.cs)).
A C4 diagram **is** a graph with richer boxes, so it is drawn on the **shared layout tree** with the same layered layout
([`DiagramLayers`](../src/Nexaflow.Markdown/Layout/Mermaid/DiagramLayers.cs)) a class diagram and a flowchart use,
rather than getting a layout engine of its own. Every element is a card — its label, the `[Kind: technology]` stereotype
worked out from what it is, and the sentence under that — drawn as a person, a cylinder, a queue or a box
([`DiagramCard`](../src/Nexaflow.Markdown/Layout/Mermaid/DiagramCard.cs)); boundaries and deployment nodes are
boxes holding boxes, nested as deep as they are written, each with a `[type]` line under its name; and a relationship is
a line carrying what it is done with and what it is for under what it says.

**The drawing nests where the source does not.** A boundary's piece *holds* the cards inside it and the relationships
that only exist inside it, so a press on one means the thing pressed and a boundary is sized from everything it holds.
A relationship that crosses out of a boundary belongs to whatever holds both its ends, and what is written on it is set
clear of the band each boundary keeps for its own name.

**The body is C4-PlantUML's macro set, not Mermaid's subset** — Mermaid supports a fraction of what people write, the two
agree wherever Mermaid has an opinion, so accepting the larger language rejects far less. Supported: the headers
`C4Context` / `C4Container` / `C4Component` / `C4Dynamic` / `C4Deployment`; `Person`, `System`, `Container`, `Component`
with every `_Ext`, `Db` and `Queue` variant; `Boundary`, `Enterprise_Boundary`, `System_Boundary`, `Container_Boundary`
and `Deployment_Node`/`Node`/`Node_L`/`Node_R`, nested by braces — the opening one on the boundary's row or the row below — or closed with `Boundary_End()`; `Rel` with its
`_U`/`_D`/`_L`/`_R`/`_Neighbor`/`_Back`/`BiRel` variants and `RelIndex`; `$techn`, `$descr`, `$tags`, `$link` and
`$index=Index()`/`LastIndex()`/`SetIndex()`/`increment()`; `UpdateElementStyle` (by element *type* as C4-PlantUML writes
it **or** by *alias* as Mermaid does), `AddElementTag`/`AddBoundaryTag`/`AddRelTag` with `UpdateRelStyle` and
`UpdateBoundaryStyle` — a relationship's `$lineColor`/`$textColor`/`$lineStyle` colour its line in both the structural
diagram and the sequence; `SHOW_LEGEND($hideStereotype, $details)` — which, as in C4-PlantUML, **hides the stereotypes by
default**, since the key then carries what they said; `HIDE_STEREOTYPE`, `LAYOUT_TOP_DOWN`/`LAYOUT_LEFT_RIGHT`, the
`SHOW_PERSON_OUTLINE`/`SHOW_PERSON_PORTRAIT` shape variants; `<br/>` and HTML entities in labels; and both `%%` and
PlantUML `'` comments. **Colours map C4's scheme onto the theme** rather than copying its hex — what carries the meaning
is the grading (depth tracks abstraction level, grey means external), so it is reproduced from the active accent and a
theme can retune it ([`C4Grading`](../src/Nexaflow.Markdown/Layout/Mermaid/C4/C4Grading.cs) over the kit's
[`DiagramTone`](../src/Nexaflow.Markdown/Layout/Mermaid/DiagramTone.cs); see [theming.md](theming.md) →
*Diagram tokens*). **The front-matter `config: c4:` block is applied**
([`C4Config`](../src/Nexaflow.Markdown/Mermaid/C4/C4Config.cs)): `wrap`, `width`, `height`, `c4ShapeMargin`,
`c4ShapePadding`, `boxMargin`, `diagramMarginX` and `diagramMarginY`, on Mermaid's own defaults.

**Divergences:** `Lay_*`, the `_U`/`_D`/`_L`/`_R` direction suffixes, `$sprite`, `c4ShapeInRow`/`c4BoundaryInRow` and
`UpdateRelStyle`'s pixel offsets are read and change nothing — they nudge a grid pack and a graphviz placement, and what
stands beside what here is worked out from what is joined to what. `SHOW_PERSON_OUTLINE` and `SHOW_PERSON_PORTRAIT` are
read and a person is one card either way. An element's own name is never drawn — its label is — so it is renamed in the
source rather than in the drawing, where every macro naming it is in view.

**C4 sequence** ([`C4SequenceParser`](../src/Nexaflow.Markdown/Mermaid/C4/C4SequenceParser.cs) →
a sequence diagram's stages with [`ResolveMacros`](../src/Nexaflow.Markdown/Mermaid/C4/Stages/ResolveMacros.cs) →
[`C4SequenceBuilder`](../src/Nexaflow.Markdown/Layout/Mermaid/C4/C4SequenceBuilder.cs)).
`C4Sequence` is a **Nexaflow extension** — it mirrors C4-PlantUML's `C4_Sequence.puml`, which Mermaid has no keyword
for. Drawn on the **shared layout tree**, **by the sequence diagram's own drawing**, read by the sequence diagram's own
reader with the macro lines taken as its own — only the words a reader wrote to say it differ. Element macros become participant lifelines whose boxes are C4 element cards instead of
plain boxes, a `Boundary`…`Boundary_End()` pair becomes the `box` grouping over the participants it spans, and each
`Rel` becomes a message carrying its technology under the label. `SHOW_INDEX()` numbers the messages (an explicit
`$index`/`RelIndex` wins and the count continues from it), `SHOW_FOOT_BOXES(false)` drops the repeated heads at the
bottom, and `SHOW_ELEMENT_DESCRIPTIONS()` puts each element's description into its card — hidden by default, because a
lifeline head is a column header and a paragraph in every column only pushes the columns apart.

`SHOW_LEGEND()` works here too, drawn below the timeline and built from the same rows as a structural diagram's — both
said by [`ResolveMacros`](../src/Nexaflow.Markdown/Mermaid/C4/Stages/ResolveMacros.cs), which reads what a whole block is
switched to show and what everything in it is styled with ([`C4Said`](../src/Nexaflow.Markdown/Mermaid/C4/C4Said.cs)) and
says what each macro comes to.

**Native sequence syntax works inside it.** Any line the C4 reading does not claim is read by
[`SequenceParser`](../src/Nexaflow.Markdown/Mermaid/Sequence/SequenceParser.cs)'s own pieces, and any line
`C4SequenceBuilder` does not claim is read by the sequence diagram's own reader — so `alt`/`else`/`end`, `loop`, `par`,
`critical`, `note over`, `activate` and even a plain `participant` sit alongside C4 macros in one diagram and nest
around them correctly. It is the native grammar, not a second copy of it. **Divergences from C4-PlantUML:** an element's
own name is never drawn — its label is — so a rename is made in the source rather than in the drawing, while a
participant written as a sequence diagram's own is renamed where it is drawn and carries to the macros naming it;
`SHOW_LEGEND`'s `$details` is read and every row says the same, there being one row of words to say; a boundary's
`$type` is read and its label alone is drawn; `SHOW_PERSON_OUTLINE` and `SHOW_PERSON_PORTRAIT` are read and a person is
one card either way, a lifeline's head being a column heading; and `Lay_*`, `$sprite` and `UpdateLayoutConfig` tune a
graph placement this does not use.

### Nodes that fold (graph-family diagrams)

A `graph`/`flowchart` — and `stateDiagram`, `classDiagram`, `erDiagram`, `requirementDiagram` and `C4Context` with it —
can be drawn with only part of itself showing, which is what a `config: nexaflow:` block asks for.

**A node can hide what is behind it.** A node something spoke about is drawn with a **`[+N]` / `[−]` chip** over its
top-right corner ([`DiagramChip`](../src/Nexaflow.Markdown/Layout/Mermaid/DiagramChip.cs)) — a piece of its own, so
the node's body goes on meaning whatever its own press meant and folding never has to be smuggled into a label or an
href. Which nodes those are is declared in a **`config: nexaflow:`** front-matter block, namespaced so it can never
collide with a key Mermaid reads and so stock Mermaid simply ignores it
([`NexaflowConfig`](../src/Nexaflow.Markdown/Mermaid/NexaflowConfig.cs)):

```yaml
---
config:
  nexaflow:
    defaultExpansion: 2     # depth: draw this many levels down from the roots, deeper nodes folding behind a [+]
    maxFanOut: 24           # breadth: draw this many of one node's children, the rest behind a "+N more"
    collapsed: [n3, n7]     # ids owning a folded subtree — or a keyed block, below
    expanded:
      n0: app.exe           # id → the producer's own name, echoed back on the expand request
    names:
      n2: shlwapi.dll       # id → the producer's own name, with nothing said about folding
---
```

`expandDepth` is an older spelling of `defaultExpansion` and means the same depth. The block is read once, by a stage
([`WithFolds`](../src/Nexaflow.Markdown/Mermaid/WithFolds.cs)) that hangs what it says on the diagram's tree; the builder
draws from that, and a press on a chip finds the same by climbing the syntax tree from the piece pressed, so the key an
opening is kept under is the one the drawing looked it up by and nothing after the reading reads the front matter again.

[`DiagramExpansion`](../src/Nexaflow.Markdown/Mermaid/DiagramExpansion.cs) works out which ids are drawn, which carry a
chip, and which have children left over, from that config plus whatever the reader has since opened. It runs while the
diagram is being planned, so a node that is not drawn is simply never given a cell: the links to it have no end to meet
and a subgraph holding nothing else closes up, rather than a hole being cut in a finished drawing. Nothing touches the
source — what the reader opens is view state
([`DiagramViewState`](../src/Nexaflow.Markdown/Engine/DiagramViewState.cs)), so the diagram is always exactly what
its author wrote — and a diagram that says nothing about any of this gets neither chips nor stand-ins.

**Depth and breadth are the two ways a diagram is too big, and they are answered differently.**

*Depth* is a fact about a tree: only a node with something under it in the planned layout folds, so a flat diagram has
nothing to fold and a leaf never grows a chip. The one exception is a node a `collapsed:` line names, which is the
producer saying it owns a subtree the source does not carry — the PE inspector's unwalked imports — and the chip on it
is what offers to fetch them.

**Every node a producer knows is named, folding or not.** An id in one of these blocks is positional: a producer that
re-emits its graph with one more node in it renumbers every one of them, so what a press hands back is the name beside
the id and never the id itself. `collapsed:` and `expanded:` carry that name for the nodes that fold; `names:` carries
it for the rest — the one the whole graph hangs from, a name the loader resolves for itself, one it could not find, one
already drawn further up. Those are nodes a reader presses to find out what they are, and declaring them `expanded:`
instead would grow a `[−]` chip on any of them with children. A node nobody named is known by its id, which is all
there is to call it.

*Breadth* is the other problem: some nodes have hundreds of children, and all of them at once is a wall rather than a
picture. `maxFanOut` draws the first of them and hangs one node off the parent offering the rest — `+7 more`
([`DiagramSpill`](../src/Nexaflow.Markdown/Layout/Mermaid/DiagramSpill.cs)). **That node is layout only**: nobody
wrote it, so it stands for no part of the source and is in no diagram's model — it is a cell, a line and a press, and
the press means the same `expand` every chip means, answered by the same handler. Place decides what stays: the first
of the children are the ones on the page. A child that holds something still shown is never held back, since that would
orphan it, and neither is one something else visible also points at, since it is still reached that way.

**A press means what the builder said it means.** A builder declares a verb and its argument
([`LayoutAsk`](../src/Nexaflow.Markdown/Layout/LayoutActions.cs)) rather than a handler, since it is a static
function and cannot close over a host's state;
the engine resolves it: a link out of the document is raised to the page as the routed `LinkNavigate`, choosing a node is
the routed `Selected` that anything picked out raises — under the producer's own name for it — and
[`ContentEngine.Folded`](../src/Nexaflow.Markdown/Engine/ContentEngine.Blocks.cs) answers `expand`/`collapse` for
the diagram it was pressed in: the engine's view state for that diagram, and whatever its content is bound to
([bound content](#bound-content-a-diagrams-lines-or-the-whole-of-it)). A chip writes its opening down **before** bound
content is told, because what that content supplies is read into the diagram again once it has walked (the PE inspector
walks one module further) and an opening made here has to survive that; where nothing is bound, the diagram lays itself
out again and opens the node from its own source. A right-click asks the piece under the pointer, and the language drawn there,
what can be done to it and offers exactly that ([`DiagramRibbon`](../src/Nexaflow.Visuals.Avalonia.Text/Surface/DiagramRibbon.cs)).
In the document's own words that is Insert, which opens a row of icons, one for every language a block can be started in —
each diagram, barcode and QR-style symbol, tune, formula, chemical structure, plot and word cloud — and writes a small block of it that already draws, to start from.

**Layout.** A folding diagram is laid out by the same
[`DiagramLayers`](../src/Nexaflow.Markdown/Layout/Mermaid/DiagramLayers.cs) as every other graph-shaped one:
ranks, then an ordering that keeps crossings down, then each node pulled toward the middle of its neighbours so a child
sits under its parent — and a rank too wide for the room wraps onto further rows rather than running off the side.

**A graph shown on its own is laid out at its own size.** In a page a diagram fits the room it is given — reshaped to it
first, drawn smaller last — and there is no honest way to wrap a twelve-way fan into a panel, so set into one it only
comes out too small to read. A host showing nothing but a graph writes it in alone
([`NexaTextSurface.WrittenIn`](../src/Nexaflow.Visuals.Avalonia.Text/Surface/NexaTextSurface.cs)) with its width unlimited
(`UnlimitedWidth`), so it is laid out as the graph it is, stops making the panel hold it, and puts the surface on the shared
[`PanZoomSurface`](../src/Nexaflow.Visuals.Avalonia.Common/Viewport/PanZoomSurface.cs) instead — the one the scratchpad's
corkboard and the image viewer's collage use. The surface asks for its layout's full size, the viewport fits that
(scaling down, never past 1:1), and the reader zooms with the wheel and recentres from the overview, which is a
picture of the content itself (`CapturePicture`, `MiniMapPicture`) because a graph is recognised by its shape. The PE
inspector's dependency tab is the one that does this, and it is what makes opening a module safe: the graph can
double in size and the page still shows all of it.

**A node is not a link.** Written as a Mermaid `click … href` line it is one, and one press on it follows it — which
is right in a document and wrong for a produced drawing whose every node opens a tab. So the PE inspector's import
tree carries no `click` lines: the surface says which node was pressed (`Selected`) and says it again when it was
pressed twice (`DoubleClicked`), and the page picks out on one and opens on two. Neither the renderer nor the diagram
holds that choice.

**Two things cannot both own one press.** Content claims a press only where it took it, and leaves one it made
nothing of unhandled and uncaptured for whatever shows it — which is how the viewport knows it may pan from there.
What settles it is whether the press landed *squarely* on a piece or merely nearest one (`Piece.Squarely`): a press
between shapes means the nearer one however far off it is, which is what makes nodes easy to hit, but out in the
empty part of a drawing it landed on nothing anybody drew. Capturing a press regardless and then losing the capture
to a host is what leaves a drag running with no button-up ever coming to end it, so content that loses its capture
lets go of the press (`OnLostMouseCapture`).

**Still to come.** A diagram *inside a document* has no viewport of its own — the page is one layout and a diagram in
it is part of that, so there is nothing per-diagram to pan. It gets whatever the page gets.

A Mermaid block is read by [`MermaidParser`](../src/Nexaflow.Markdown/Mermaid/MermaidParser.cs) into a lossless tree
of what every diagram type shares — `--- … ---` front-matter (title/config), `%%` comments, `%%{ … }%%` directives
(read as written; none is obeyed), the header naming the diagram, and `accTitle`/`accDescr` — and
[`MermaidBlock`](../src/Nexaflow.Markdown/Mermaid/MermaidBlock.cs) hands each diagram the body past the front matter,
the front-matter title (applied to a chart that has none of its own) and the config between the fences
([docs/markdown-ast.md](markdown-ast.md#mermaid)). Tested by `MermaidParserTests`, `MermaidBlockTests` and
`DiagramRendererTests.Frontmatter_PieRoutesToChartNotSourceText`. The `config:` block is discarded for every diagram
**except `xychart`, `radar-beta`, `ishikawa-beta`, `sankey`, `erDiagram`, `venn-beta`, `architecture-beta` and
`cynefin-beta`** (which read `MermaidBlock.Config` and apply the `config:` options described above) **and the
`config: nexaflow:` block**, which every graph-family diagram reads. A header naming no diagram type shows the block
as written, with a wave under the header's word and the reason beneath: the header is all a `mermaid` block reads for
itself, holding the rest as the diagram its header names
([`MermaidFenceParser`](../src/Nexaflow.Markdown/Mermaid/MermaidFenceParser.cs), tested by `MermaidFenceParserTests` and
`MermaidBuilderTests`).
A document-level YAML front-matter block is handled separately (`UseYamlFrontMatter`, parsed but
not rendered — see the extensions table above); this Mermaid front-matter is a different, fence-local
mechanism.

### Bound words (every diagram on the shared tree)

Anywhere a diagram draws words somebody wrote, a `{{…}}` in them is read against whatever the host handed the
renderer (`NexaTextSurface.DataSource` → `ContentInputs.Data` →
[`IDataContext`](../src/Nexaflow.Markdown/Binding/IDataContext.cs)):

```
graph TD
  a["Owned by {{Team.Name}}"] --> b["{{Team.People[0]}}"]
  c["{{Team.Headcount()}}"]
```

[`ReflectionDataContext`](../src/Nexaflow.Markdown/Binding/ReflectionDataContext.cs) walks an ordinary object:
`A.B.C` reads properties and fields, `A[0]` and `A[key]` index a list or a dictionary, and `A.Method()` calls a
zero-argument method the host marked `[Bindable]`. Properties and fields are read freely because reading one does
nothing; a **call is arbitrary code driven by a string in a document**, so the host says which of its methods it
meant, one at a time. Every step is null-propagating and nothing throws — a path naming nothing leaves a gap, and a
gap is what sends somebody to look at the path.

**Which of a run is a binding is settled while it is read**, not later by whoever draws it: the grammar hands the run
to [`ContentWords`](../src/Nexaflow.Markdown/Ast/ContentWords.cs), which gives each `{{…}}` a node of its own with the
path it names as a part inside it. So nothing downstream looks at a brace to find a binding — it asks the tree.

**What each one stands for is worked out by a pipeline stage**
([`WithBindings`](../src/Nexaflow.Markdown/Pipeline/Stages/WithBindings.cs)), set up where the host's data meets the
content, and hung underneath the binding as a derived part. A builder is handed a tree that already knows what it
says and never learns that there is such a thing as binding.

Hung underneath, so **the source is untouched**: the block still says `{{Team.Name}}` and the value is only what is
drawn over it. That is also what makes a binding writable in place — pressing one reveals the characters and puts the
caret in them, exactly as an entity code does, because they are still there. With no data context at all nothing is
hung under it and a binding is drawn as the text it is, so a document nobody has bound to still reads.

### Bound content (lines of a diagram)

A binding on a line of its own after the header stands for content rather than words — lines of the diagram the header
names:

```
graph LR
  app --> lib
  {{More}}
```

The parser holds the line as written (`Kinds.BoundContent`). Before the stages run, the engine asks the host's data what
it comes to, and the language reads that into its place
([`MermaidParser.Bind`](../src/Nexaflow.Markdown/Mermaid/MermaidParser.cs)) as lines nobody wrote here
(`Roles.Supplied`), so every stage and builder sees them as it sees the rest and the block still prints as it was
written. Supplied lines may open with front matter of their own, which is how they say which of their nodes have more
behind them; every front matter in a block says its part, the first to say a thing winning. A binding nothing supplies
is drawn as written, saying so. A block whose fence names its language — a `packet`, a `treemap`, a `treeview` — may have
no header, and what is supplied into it is then read as the block itself is.

**A diagram is never bound whole.** Its header names its type, and so the language that reads it; a binding before the
header is a parse error, shown as written with the reason.

**Content that grows.** A binding may come to
[`IBoundContent`](../src/Nexaflow.Markdown/Binding/IBoundContent.cs) —
[`BoundGraph<T>`](../src/Nexaflow.Markdown/Binding/BoundGraph.cs) for a graph too big to write out whole. It keeps which
nodes are opened, walks what they show away from the thread that asked (a walk overtaken by another never lands) and
writes what it walked as the diagram's text. A chip pressed in the diagram tells it which node was opened or closed; when
the walk lands it says so, and the engine lays out again only the blocks holding a binding to it. The host keeps no logic
for growing the diagram: the PE inspector's dependency tab is a Mermaid fence holding a `graph LR` header and
`{{Dependencies}}`, bound to one.

**Read, not written — and still picked out.** Supplied content stands for no source, so a press never puts the caret in
it, the arrow keys step over it and nothing is typed into it. It is picked out whole — the node pressed, every node a drag
spans, Ctrl adding or taking one away — raised in `Selected` with its id where the drawing gives one, washed like any
selection and copied as the words drawn. Tested by `MermaidBindingTests`, `BoundGraphTests`, `BoundContentTests` and
`FoldingDiagramTests`.

Nothing watches the object: a host that has changed what it holds calls `NexaTextSurface.Refresh()`, which lays out from
the source again.

### Nested content — one content inside another

Any content can hold a whole block of another, written with a fence. A flowchart node holding a formula is the
obvious one, and it is not a Mermaid feature: a song's lyrics could hold a molecule, a formula could hold a barcode.

```
graph TD
  a["```latex x^2 + y^2"] --> b["Next"]
```

**Two trees, never one.** The outer parser reads only *here is a block of that* and puts one node in its own tree
([`Kinds.Nested`](../src/Nexaflow.Markdown/Ast/Roles.cs)), holding the characters exactly as written. The inner
content is read by **its own** parser, through its own pipeline, into a tree of its own — a tree that mixed two
grammars would be neither — and that tree is told where it was written
([`ContentLink`](../src/Nexaflow.Markdown/Ast/ContentLink.cs) → `ContentPart.Of(tree, at)`), so every part of it
names the characters a reader is actually selecting in the document holding both.

That is what makes it editable rather than a picture: selection and editing go from a layout piece to its part to
the AST node behind it, and for the formula's pieces that is the *formula's* node, at the right offset.

The engine reads that content with its own language the first time a builder asks for it and keeps the reading attached to
the node holding it ([`ContentBody`](../src/Nexaflow.Markdown/Ast/ContentBody.cs)), carried through every edit — so writing
anywhere else never reads it again, and writing inside it reads again only what the change reached, at any depth. The
builder asks for its **layout tree** — `abc`,
`lilypond`, `latex`, `smiles`, `qr` and `mermaid` itself ([`ContentLanguages`](../src/Nexaflow.Markdown/Engine/ContentLanguages.cs)) — sizes its own content
around it, and grafts the two into one combined layout tree
([`LayoutInset`](../src/Nexaflow.Markdown/Layout/Prose/LayoutProse.cs)). A language nothing here draws leaves the
label drawn as the words it is.

Every builder knows where it sits (`Reading.Root.Start`), which is the whole of what embedding costs a language:
nought for a block of its own, and the offset of the slice for one written inside another's.

**Only where the grammar said so.** A run of words is another content because its language declared that it may be
one, never because of how its characters happen to begin — so a `state` description, which nothing has declared,
draws a fence as the characters it is. Every Mermaid label has declared it, quoted or not, and every diagram draws
one without knowing anything about it: a label is `DiagramWords`, and a `DiagramWords` may be a whole layout instead
of a row of glyphs. A wide one is never broken into lines, because breaking a tune in half is not a smaller tune.

**Taking it up in another language** is two things: its grammar emits a `Kinds.Nested` node where it allows a block,
and its layout reserves room for a box where it reserves room for a line of text. The first is a line; the second is
free for anything already drawing through `DiagramWords` and real work for anything not — a score reserves its lyric
and annotation rows from text metrics, so a molecule sung under a note needs the engraver to measure it.

**One line, for now.** A label is one row of source, so a block written across several lines is not read as one yet —
that needs each graph-family parser to read a label across rows, as `StateParser` reads a note to its `end note`.

---

## packet — sub-support

[Packet diagrams](https://mermaid.js.org/syntax/packet.html) draw the fields of a network packet or a hardware register.
A packet is a language of its own here: a `packet` fence names it, and a `mermaid` block headed `packet` or `packet-beta`
is handed to it whole. It is read by a parser of its own
([`PacketParser`](../src/Nexaflow.Markdown/Packet/PacketParser.cs)) — the frame every block written Mermaid's way has
(front matter, comments, directives, `accTitle`, `accDescr`) with Mermaid's own pieces, its fields itself — worked over
by [`PlaceFields`](../src/Nexaflow.Markdown/Packet/Stages/PlaceFields.cs), what a label's escapes read as said by
[`PacketStandIns`](../src/Nexaflow.Markdown/Packet/PacketStandIns.cs), and drawn by
[`PacketBuilder`](../src/Nexaflow.Markdown/Layout/Packet/PacketBuilder.cs) from the diagrams' own sheet, words and ink.

| Written | Read as |
|---|---|
| `0-15: "Source Port"` | a field from bit 0 to bit 15 |
| `106: "URG"` | a field of one bit |
| `+16: "Length"` | sixteen bits, from where the field before it ended |
| `"…"` or `'…'` | a label: a backslash keeps a quote or a backslash, `\n` `\r` `\t` and a line ending inside it draw as a space, and a `%%` inside it is the label's |
| `title …`, after the header or on a line of its own | the title |
| `config: packet:` | `rowHeight`, `bitWidth`, `bitsPerRow`, `showBits`, `bitOrder`, `paddingX`, `paddingY` |
| `config: themeVariables: packet:` | `byteFontSize`, `startByteColor`, `endByteColor`, `labelColor`, `labelFontSize`, `titleColor`, `titleFontSize`, `blockStrokeColor`, `blockStrokeWidth`, `blockFillColor` |

The fields are contiguous, each ends at or after the bit it starts at and takes a bit or more, and a packet is drawn to
10,000 rows, as Mermaid's rules say; a block breaking a rule is shown as written, the number at fault marked. A label is
typed into in its box, and said whole where the pointer rests on a box too narrow for it. The numbers over a field are
worked out from the bits and never written in where they are drawn: a field is made longer, shorter or moved from its
right-click and by dragging it, never by typing a number.

A right-click on a field opens a ribbon of how many bits it takes — a box holding its length that any whole number typed
in replaces, the usual lengths dropped down beside it — and buttons putting a field in before or after it and taking it
out; anywhere else in the packet, a field after everything written. With whole fields picked out, Delete takes them out
and Insert puts one in above them. A field is dragged by its box — with every chosen field, where it is one of them — and
let go on another takes its place. The end of a field — the edge of its box where its last bit ends, where the pointer
turns to say it moves across — is taken hold of and dragged: let go over a bit, the field ends there. Whatever changes, every field is numbered
again from bit 0 and keeps its length and the form it is written in — a range, one bit, or a count — and only its numbers
are written over ([`PacketWriting`](../src/Nexaflow.Markdown/Packet/PacketWriting.cs)). In a label or the title a
right-click offers to cut, copy and paste, a paste spelled for where it lands; over whole fields, only to copy them.

**Divergences from Mermaid**

- The title is set over the packet, as every diagram's is here, rather than under it.
- A packet breaking a rule is drawn with the fault marked; Mermaid draws nothing.
- A packet wider than its room narrows its bits and sets labels on more lines, its rows growing to hold them, before it
  is drawn smaller; Mermaid's labels run past their boxes.
- A `<br>` in a label breaks its line, as in every diagram here; Mermaid writes it as it stands.

---

## treemap — sub-support

[Treemaps](https://mermaid.js.org/syntax/treemap.html) draw values as tiles, each as big as its share. A treemap is a
language of its own here: a `treemap` fence names it, and a `mermaid` block headed `treemap-beta` or `treemap` is handed
to it whole. It is read by a parser of its own ([`TreemapParser`](../src/Nexaflow.Markdown/Treemap/TreemapParser.cs)) —
the frame every block written Mermaid's way has with Mermaid's own pieces, its items itself — and
[`ResolveItems`](../src/Nexaflow.Markdown/Treemap/Stages/ResolveItems.cs) gathers each section with the items indented under
it — an item with a value holds nothing, so one indented under it stands beside it, as Mermaid builds the tree — so a
section in the tree is the section with everything in it, and says what each comes to. It is drawn by
[`TreemapBuilder`](../src/Nexaflow.Markdown/Layout/Treemap/TreemapBuilder.cs) as tiles inside tiles, laid as near square
as they go, largest first ([`TreemapTiles`](../src/Nexaflow.Markdown/Layout/Treemap/TreemapTiles.cs)), coloured as Mermaid
colours them: a section by its label, the colours handed out a level at a time from the top and the largest first, and a
leaf in its section's colour, so the order items are written in changes no colour.

| Written | Read as |
|---|---|
| `"Products"` | a section, holding the items indented under it |
| `"Phones": 50` or `"Phones", 50` | a leaf and its value; `,` and `_` group a value's digits |
| `:::name` after an item | the class it takes, styled by a `classDef` line — by nothing, where none writes it |
| `"…"` or `'…'` | a label, holding anything but its quote, line endings included, each drawn as a space |
| `title …` on a line of its own | the title |
| `config: treemap:` | `padding`, `diagramPadding`, `showValues`, `nodeWidth`, `nodeHeight`, `borderWidth`, `valueFontSize`, `labelFontSize`, `valueFormat` (a d3 format, with Mermaid's `$` shorthands) |

A label is typed into on its tile, and a value too — drawn as `valueFormat` sets it, and shown as written once the caret
is in it, by a press or a key; while it is typed the tiles stay laid out as they were, and move once, when the caret leaves
it. A section's total is worked out and never written in. A tile with no room for its value tells it when pointed at, and one
with no room for its whole label tells its label and its value; a band does the same for its label and total. It is worked
as boxes, not as an outline: where a tile is drawn
follows from what it is worth, so the order lines are written in is nothing a reader sees, and nothing offered moves a line
among its siblings. What the map adds up to is kept wherever a change can keep it. Enter ends the writing and picks the box
out — but in the label of a box whose value is still to write it goes on into the value, so a box put in is made by its
name, Enter, its value, Enter. A box put in has its value still to write (`"shoes":`) and waits under the map until it is
given one, and a group left with nothing in it becomes such a box rather than something nothing can be given to.
Backspace in an empty label takes the box back into the one before it, as it joins a line to the line before, so a split
taken back is the box it was — and the only box in a group gives the group its value back. A right-click on a box offers
to split it in two, each worth half, to merge the boxes picked out with Ctrl+click into it (greyed out
until two are), to put it or the boxes picked out in a new group — a box on its own becomes the group, handing its value to
a box in it — and to take it out; on a group's band, to add a box to it, to let its items out into the group around it,
and to take it out; anywhere else, a box at the top. A box or group dragged by its tile goes into the group it is let go
on — its band, or any box in it — and to the top on a box at the top; while it is carried the map stands still with that
group outlined, and changes once, when it is let go. An item always goes with everything under it, and only its
indentation and the values a change works out are written again
([`TreemapWriting`](../src/Nexaflow.Markdown/Treemap/TreemapWriting.cs), through
[`OutlineWriting`](../src/Nexaflow.Markdown/Mermaid/OutlineWriting.cs)).

**Divergences from Mermaid**

- An item worth nothing yet — a section with nothing in it, a leaf whose value is nought or still to write — is drawn as a
  chip under the map, so it can still be written in; Mermaid draws nothing for it.
- A label too long for its tile wraps, and as many lines as fit are drawn; Mermaid cuts it short with an ellipsis.

---

## eventmodeling — sub-support

An event model lays a system's flow out along time. It reads
[Mermaid's event modeling syntax](https://mermaid.js.org/syntax/eventmodeling.html), from an `eventmodeling` fence or a
`mermaid` fence headed `eventmodeling`, and is built on the engine's contracts alone. That syntax is read token by token,
as Mermaid's grammar reads it, by
[`EventModelingParser`](../src/Nexaflow.Markdown/EventModeling/EventModelingParser.cs): space and line endings only part
the tokens, so several statements may share a row and one may run over several.
[`ResolveTimeline`](../src/Nexaflow.Markdown/EventModeling/Stages/ResolveTimeline.cs) works out what Mermaid's own code
works out: the lane each frame falls in, and what feeds each. It is drawn by
[`EventModelingBuilder`](../src/Nexaflow.Markdown/Layout/EventModeling/EventModelingBuilder.cs) with Mermaid's
measurements: the frames left to right in the order they are written, each a box in its type's lane. A ui or a processor
goes at the top, a command or a read model under them, and an event at the bottom. A frame with a namespace gets a lane
of its own, named for the namespace, as Mermaid's drawing makes one.

| Written | Read as |
|---|---|
| `tf 01 ui CartUI` or `timeframe 01 ui CartUI` | a frame: its number (up to three digits), its entity type and its name |
| `rf 04 evt Changed` or `resetframe …` | a reset frame, which starts a flow afresh, fed by nothing above it |
| `ui`, `pcr`/`processor`, `cmd`/`command`, `rmo`/`readmodel`, `evt`/`event` | the entity types |
| `Inventory.Reserve` | a name in a namespace; the frame is named by its last word, in the namespace's lane |
| `->> 02` after a frame | a frame feeding it; written once or more, these take the place of the feed inferred |
| `{ … }`, `"…"` or `'…'` after a frame | its data, on its row, running to the last closer there |
| `[[AddItem]]` after a frame | the data block it shows |
| `` `json` `` before data | its format: `json`, `jsobj`, `figma`, `salt`, `uri`, `md`, `html` or `text` |
| `data AddItem { … }` | a data block, opening with `{` at the end of a row and closing with `}` at the start of one |
| `note 02 { … }` | a note under frame 02 |
| `entity ItemAdded` | an entity a specification may name |
| `gwt 02 given evt ItemAdded when cmd Add then evt ItemAdded` | a specification under frame 02, each clause listing what it names by type and name |
| `title …`, `accTitle: …`, `accDescr: …` or `accDescr { … }` | the title, drawn over the model, and what is said of it to a screen reader |
| `%%`, `//` to the end of the row, `/* … */`, `%%{ … }%%` | comments and directives, wherever they stand |
| `config: eventmodeling: padding:` and the `em*` `themeVariables` | the padding round the model and the fill and stroke of each type, its lanes and its feeds |

Without `->>`, a frame is fed by the nearest frame above it in another lane, unless it is a reset frame or the first. An
arrow runs from each frame to every frame it feeds. A note or a specification is a card under the frame it is about, and
a frame showing a data block draws that block's rows under its name. A model wider than its room is drawn smaller to fit
it.

A frame's name and its data are typed into where they are drawn, and what is typed is spelled for the place it goes: a
name keeps only word characters and dots, and data on a row stays on that row. Enter on a frame starts the next one under
it — numbered past every number written, of the type that usually comes next (a ui's command, a command's event, an
event's read model, a read model's ui, a processor's command), indented as the frame is and spelled as it is — with the
caret where its name goes. Backspace in a frame's name with nothing written in it takes the frame back. A right-click on a
frame offers its entity type, and whether it is a time frame or a reset frame, each written over the word that says it in
the spelling that word had
([`EventModelingEdits`](../src/Nexaflow.Markdown/Engine/EventModeling/EventModelingEdits.cs)).

**Divergences from Mermaid**

- A feed written with `->>` that breaks Mermaid's rules — a command fed by anything but a ui or a processor, an event by
  anything but a command, a read model by anything but an event, a ui or a processor by anything but a read model — is
  marked where it is written and still drawn; Mermaid checks these only in its validator, which nothing runs when a model
  is drawn.
- A frame numbered twice, a `->>` naming no frame, and a note, a specification or `[[…]]` naming nothing are marked where
  they are written, and the rest is still drawn.
- A statement that cannot be read is set as written under the model, with why, and the rest is still drawn; Mermaid draws
  nothing.

---

## tree view — sub-support

[Tree views](https://mermaid.js.org/syntax/treeView.html) draw a folder tree, or any outline, as rows. A tree view is a
language of its own here: a `treeview` fence names it, and a `mermaid` block headed `treeView-beta` is handed to it whole.
It is read by a parser of its own ([`TreeViewParser`](../src/Nexaflow.Markdown/TreeView/TreeViewParser.cs)), the box
drawing in front of a node held as written, and
[`ResolveNodes`](../src/Nexaflow.Markdown/TreeView/Stages/ResolveNodes.cs) gathers each node with the nodes under it — by
indentation, a tab counting as one as a space does, or by where its branch stands in a tree drawn with one. It is drawn by
[`TreeViewBuilder`](../src/Nexaflow.Markdown/Layout/TreeView/TreeViewBuilder.cs) as a list of rows with the lines joining
each folder to what is in it apart from them.

| Written | Read as |
|---|---|
| indentation, or `├──` `└──` `│` (and their heavy forms) | how deep a node stands |
| `src/` | a folder, drawn in bold; the slash is not drawn |
| `index.js`, `"my file"`, `'it'` | a label, bare to the first annotation, or in quotes |
| `:::highlight` | its row picked out |
| `icon(pack:name)`, `icon(name)`, `icon(none)` | the icon it is drawn with — a shipped pack's by its full name, or by its name alone in the default pack — or none |
| `## words` | words beside it, in italics |
| `config: treeView:` | `rowIndent`, `paddingX`, `paddingY`, `lineThickness`, `showIcons`, `defaultIconPack`, `filenameIcons`, `extensionIcons` |
| `config: themeVariables: treeView:` | `labelFontSize`, `labelColor`, `lineColor`, `iconColor`, `descriptionColor`, `highlightBg`, `highlightStroke` |

A label and the words beside a node are typed into where they are drawn; a label stays bare for as long as nothing in it
would read as something else, and is put in quotes when something would. It works like an outline: Enter adds a node
after the one the caret is in, Tab moves it into the node before it, Page Up and Page Down move it among its siblings, and
Backspace in an empty label takes it out. A right-click on a node offers to put one in before it, after it or inside it,
to move it a level in or out where it can go, to take it out, to turn it into a folder or a file, and words beside it;
anywhere in the tree, to show or hide the icons, which writes `showIcons` into the front matter. A node dragged by its row
goes in front of, after or inside the node it is let go on, as the top, bottom or middle of that row says. A node always
goes with everything under it, and in a tree drawn with a box drawing every branch and bar is drawn again round what
changed ([`TreeViewWriting`](../src/Nexaflow.Markdown/TreeView/TreeViewWriting.cs)).

**Divergences from Mermaid**

- The [Material Icon Theme](https://icon-sets.iconify.design/material-icon-theme/), the pack Mermaid's own examples use, is
  shipped and drawn as itself, every one of its icons in its own colours
  ([`IconPacks`](../src/Nexaflow.Icons/IconPacks.cs)); nothing has to be registered. Another pack's name is drawn as the
  Fluent icon of that name, where there is one, and otherwise as a folder's or a file's; Mermaid draws a question mark for a
  pack the page has not registered.
- With `showIcons: true` a folder and a file are drawn with the Fluent UI folder and document, where Mermaid draws its own two.

---

## nomnoml — sub-support

[nomnoml](https://www.nomnoml.com/) is UML class notation written its own way, and a language of its own here: it is
read by a parser of its own ([`NomnomlParser`](../src/Nexaflow.Markdown/Nomnoml/NomnomlParser.cs)), which gathers a
group written across lines with the lines inside it and reads each association's operator as the end, the line and the
other end it is built from. What a `nomnoml` block says **is** a class diagram — the same classes with the same
compartments, the same relations between them, the same boxes round the ones written together — so
[`NomnomlBuilder`](../src/Nexaflow.Markdown/Layout/Nomnoml/NomnomlBuilder.cs) walks its tree into what the class
diagram's drawing ([`ClassDrawing`](../src/Nexaflow.Markdown/Layout/Mermaid/Class/ClassDrawing.cs)) is made from,
and a fix to how a class diagram is laid out is a fix to both. A node's compartments are its bands as written: the first
past its name above the rule, and every one after it below.

Nothing inside the block names its type — the fence's language does — so every line of the block is a statement, and a
group opened on one line and closed on another holds the lines between, groups inside it among them.

**What is read**

| Written | Read as |
|---|---|
| `[Name]` | a class |
| `[Name\|a field\|a method()]` | its compartments, a member to a semicolon |
| `[<abstract>Name]` | what it says it is, drawn over its name |
| `[<note>What it says]` | a note |
| `[Group\|[A] -> [B]]`, or opened on one line and closed on another | a box round what is written in it |
| `[A] 1 -> 0..n [B]` | how many of each the other has, beside its own end |
| `[A] -> [B] : what it says` | written over the middle of the line |
| `#direction: down \| right` | which way the diagram runs |
| `// a comment`, at the start of a line | kept as written |
| `\[`, `\]`, `\\|`, `\;` | the character itself, not the end of a name |

An association is built the way nomnoml builds one — an end, a line, and another end — rather than from a list, so
every combination of them is read: `-` `->` `<->` `-->` `<-->` `-:>` `<:-` `--:>` `<:--` `+-` `+->` `o-` `o->`
`-o)` `o<-)` `->o` `--` `-/-`, and the spellings that fall out of the same three lists. Only a single dash is drawn
solid; `--` and `-/-` are dashed. A ball and socket is drawn as the class diagram's lollipop.

**Divergences from the reference implementation** ([`skanaar/nomnoml`](https://github.com/skanaar/nomnoml))

- The classifier is drawn as a class box with what it says it is over its name. The reference draws a shape per
  classifier — `actor`, `database`, `ellipse`, `frame`, `package`, `pipe`, `start`, `end`, `choice`, `usecase`,
  `table` and the rest — which is the largest gap.
- `[<actor id=a>User]`: the attributes inside the angle brackets are read as part of what it says it is, so two
  nodes with the same name cannot be told apart by `id`.
- `-/-` is drawn dashed rather than not drawn at all.
- A `;` separates members inside a compartment, not statements on a line.
- Custom classifier styles (`#.box: fill=#8f8 dashed`) are read and kept, not applied; of the other directives only
  `#direction` changes what is drawn.
- An escaped character is stopped from ending a name, but its backslash is still shown; the reference shows `\n` as
  a line break.
- A compartment holds either members or nodes, where the reference holds both at once.

## QR codes — sub-support

A **`qr`** fence ([syntax](https://markdown.org/tools/diagrams/qr/)) generates a QR symbol. It is not a
diagram, but it arrives the same way — a fenced block rendered to an element in place of its source — so
it is registered as a [`ContentLanguage`](../src/Nexaflow.Markdown/Engine/ContentLanguage.cs)
and reaches both markdown surfaces through the one dispatcher.

The body is a flat `key: value` list; the key is everything before the first colon, so a URL on the right
needs no quoting. **Unrecognised keys are refused, not ignored** — a mistyped `cellsize` that silently did
nothing would render a plausible-looking code that is not the one the author asked for.

**Five pieces**, parser to builder:

| Piece | Does |
|---|---|
| [`MatrixParser`](../src/Nexaflow.Markdown/Matrix/MatrixParser.cs) | lines → a lossless tree of fields, shared by every 2D code; a line that is not a field is held with the reason |
| [`QrBlockReader`](../src/Nexaflow.Markdown/Matrix/Qr/QrBlockReader.cs) | the tree → a `QrBlock` (payload + settings), or the line that is wrong and why |
| [`QrPayload`](../src/Nexaflow.Markdown/Matrix/Qr/QrPayload.cs) | `type:` + fields → the one string that gets encoded, in the convention its scanners expect |
| [`QrEncoder`](../src/Nexaflow.Markdown/Matrix/Qr/QrEncoder.cs) | string → a `QrMatrix`. toolkit-free, so a symbol can be asserted on without a UI thread |
| [`EncodeQr`](../src/Nexaflow.Markdown/Matrix/Qr/Stages/EncodeQr.cs) | the stage: reads and encodes the block and names the parts the symbol is made of — its three finders and its timing lines — for [`MatrixBuilder`](../src/Nexaflow.Markdown/Layout/Matrix/MatrixBuilder.cs) to lay out on a quiet-zone ground |

**The encoder is ours** (ISO/IEC 18004 model 2), not a package: versions 1–40, all four error-correction
levels, numeric / alphanumeric / byte modes with the narrowest one chosen for the payload, Reed–Solomon
parity, block interleaving, and all eight masks scored by the penalty rules. The whole job is arithmetic
over a byte array — no IO, no platform, nothing to keep current.

| `type:` | Fields | Encodes as |
|---|---|---|
| `text` | `text` | the text verbatim |
| `url` | `url` | the URL; a missing scheme becomes `https://` |
| `email` | `email`, `subject`, `body` | `mailto:` with a percent-encoded query |
| `phone` | `phone` | `tel:`, spacing and punctuation stripped |
| `sms` | `number`, `message` | `SMSTO:number:message` (the form both mobile OSes act on) |
| `wifi` | `ssid`, `password`, `security`, `hidden` | `WIFI:T:…;S:…;P:…;;` — `;` `,` `:` `"` `\` escaped; no password ⇒ `nopass`; `H:true;` only when hidden |
| `vcard` | `name`, `org`, `title`, `phone`, `email`, `url`, `address` | vCard 3.0, CRLF-delimited, with a structured `N:` split on the last space |
| `mecard` | `name`, `phone`, `email`, `url`, `address`, `note` | DENSO Wave's one-line `MECARD:…;;` — fewer fields, smaller symbol; `\` `;` `:` `,` escaped, and `N:last,first` joined on a raw comma |
| `geo` | `lat`, `lng` | `geo:lat,lng`, range-checked |
| `event` | `title`, `location`, `start`, `end` | a `VCALENDAR`-wrapped `VEVENT` — the form every calendar app takes, where a bare `VEVENT` is read only by some — with `DTSTART`/`DTEND` in basic format; a trailing `Z` is kept as UTC |
| `epc` | `name`, `iban`, `bic`, `amount`, `purpose`, `reference`, `message` | EPC069-12 (GiroCode): twelve LF-separated elements, version `002` so the BIC stays optional, trailing empties dropped, 331-byte cap. The IBAN is validated mod-97; `reference` and `message` are mutually exclusive |
| `crypto` | `coin`, `address`, `amount` | BIP-21 `coin:address?amount=…`; tickers (`BTC`, `ETH`, …) resolve to the scheme |

**Settings** (any type): `ec` (`L`/`M`/`Q`/`H`, default `M`), `cellSize` (1–64, default 4), `margin`
(0–32 modules, default 4), `dark` and `light` (`#RGB`, `#RRGGBB` or `#AARRGGBB`).

**Colour is the one thing the palette does not follow.** `LayoutStyle.QrDark` / `QrLight` are their own
pair rather than `Text` over `FigureBg`: a code that inverted with a dark theme would stop scanning. A theme
can retune them (`QrDarkBrush` / `QrLightBrush`); a block's `dark:` / `light:` win over both.

**Testing it.** A round trip is the only thing that can say a symbol is right, so
[`QrTestDecoder`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Qr/QrTestDecoder.cs) is a scanner
without the camera: it reads the format information, undoes the mask, walks the zigzag, de-interleaves the
blocks, checks every Reed–Solomon syndrome and hands back the string. Where it can it takes a *different*
route to the same answer — log/antilog tables against the encoder's shift-multiply, polynomial evaluation
against its long division — because two copies of one mistake agree with each other.
`RoundTrip_GrowsThroughEveryVersion` walks a payload up until the symbol reaches version 40, so every
version and every row of the block tables is built and read back. The tables themselves are pinned from
outside, on published figures: byte-mode capacities at versions 1/2/10/40 × L/M/Q/H, the alignment-pattern
centres (including version 32, the one that breaks the spacing rule), and the Table C.1 format code words.

---

## Barcodes — sub-support

A **`barcode`** fence ([syntax](https://markdown.org/tools/diagrams/barcode/)) generates a linear
barcode. Like `qr` it is not a diagram but arrives as one, so it is registered as a
[`ContentLanguage`](../src/Nexaflow.Markdown/Engine/ContentLanguage.cs)
and reaches both markdown surfaces through the one dispatcher.

The body is a flat `key: value` list, and **unrecognised keys are refused rather than ignored** — the
same reasoning as `qr`.

**Twenty-three formats, all encoded here**, in
[`Barcode/Encoders`](../src/Nexaflow.Markdown/Barcode/Encoders):

| Encoder | Formats |
|---|---|
| `Code128Encoder` | `CODE128` (auto subset switching), `CODE128A`, `CODE128B`, `CODE128C` |
| `EanEncoder` | `EAN13`, `EAN8`, `EAN5`, `EAN2`, `UPC`/`UPCA`, `UPCE` |
| `WidthEncoders` | `CODE39`, `ITF`, `ITF14`, `MSI` ×4, `PHARMACODE`, `CODABAR` |
| `PublicationEncoder` | `ISBN`, `ISSN`, `ISMN` — each works out the thirteen digits its number stands for and hands them to `EanEncoder`, plus an optional add-on set apart by a 12-module gap |

Every symbology reduces to the same thing — a row of equal-width modules, each ink or paper — so
[`BarcodePattern`](../src/Nexaflow.Markdown/Barcode/BarcodePattern.cs) carries all of them
and the renderer never learns what an EAN is.

**Reading it and encoding it are a stage's.** The body is parsed as every code block's is — `MatrixParser`, a field a
line — with the value spelled out a character at a time
([`BarcodeParser`](../src/Nexaflow.Markdown/Barcode/BarcodeParser.cs)).
[`EncodeBarcode`](../src/Nexaflow.Markdown/Barcode/Stages/EncodeBarcode.cs) reads that tree
([`BarcodeBlockReader`](../src/Nexaflow.Markdown/Barcode/BarcodeBlockReader.cs)), encodes the value, and says in the
block's own nodes what is drawn: how (`BarcodeBlockNode`), the bars (`BarcodeBarsNode`) and every run printed with them
(`BarcodeRunNode`). The line between reading and encoding is the whole design:

- A fault in **reading** it (a line that is not a field, an unknown key, no such format, a width that isn't a number)
  means the block cannot be understood, and it is shown as written with the piece at fault marked and the reason under
  it — the key that is not a setting, the width that is not a number.
- A value the format **cannot carry** is not one of them. The block reads and the value is the part being edited, so
  where it is being written and its value is printed to be typed into, it keeps rendering: a valid sample value's bars
  are drawn faint, struck through, with a red wave under the value and the reason on hover. A value is invalid for every
  keystroke but the last while an EAN-13 is being typed. Where the block is only being read, or its value is not
    printed, there is nowhere to put it right but its source, so it is shown as written with the value marked.
  - A value **not yet written** — `value:` with nothing after it — is a hole under a faint symbol of its kind where the
    block is being written in ([`HoldValue`](../src/Nexaflow.Markdown/Barcode/Stages/HoldValue.cs)), and the caret goes
    into it to type the value; nothing is wrong yet, so nothing is waved. Only being read, it is shown as written with its
    line marked.

**Human-readable layout is a property of the format, not of the encoding**, so it is worked out in one
place — [`BarcodeTextLayout`](../src/Nexaflow.Markdown/Barcode/BarcodeTextLayout.cs) —
from the symbology and the encoded text, rather than threaded back through each encoder. It returns
the text broken into `BarcodeTextRun`s (each with the modules it sits over and whether it goes below,
outside, or above the bars), the guard runs that drop past the digits, and a caption. Everything
outside the retail family returns nothing and is centred underneath.

This matters more than it sounds: an EAN printed as one centred string reads as the wrong barcode even
when every module is right, which is exactly what the reference images caught.

**Editing.** In a document a barcode is pieces of the same laid tree as the words round it, so the caret steps into
it, selects and types there as it does anywhere else, and a key means what it means to the characters — a barcode
registers no edit hook of its own.
It contributes a **layout tree** ([`BarcodeBuilder`](../src/Nexaflow.Markdown/Layout/Barcode/BarcodeBuilder.cs)),
built from what the stage hung under the block ([`BarcodeNodes`](../src/Nexaflow.Markdown/Barcode/BarcodeNodes.cs)) — so
the shared queries answer where the caret can stand and what a press landed on, exactly as they do for a formula.

**Only the characters somebody typed carry a part.** These formats do not print what they are given:
Codabar brackets the value in a start and a stop mark, an EAN-13 works out a thirteenth digit, a UPC-E
fills in both ends, an ISBN takes the hyphens out. Each printed run is cut against the window where the
value appears verbatim, so it becomes worked-out text, then a printed character per typed character, then
worked-out text again. Each printed character that is a character of the value stands for that character as written
(`BarcodePrintedNode`), and a layout piece gets a part only there — the value's own piece; the guard patterns and the
bars get none at all. A piece with no part is drawn and is not selectable — which is why the caret is never offered
inside a check digit, and why an ISBN takes it in the caption (the number as it was written) and not under the bars.

The value in the block's tree is one piece per character, so a caret in the caption stands between the characters of the
document it is written in without the builder working out where any of them are.

**Settings**: `width` (0.5–20, default 2 — the width of one *bar*, not of the symbol), `height`
(4–1000, default 100), `displayValue` (default true), `fontSize` (4–200, default 20), `textAlign`
(`left`/`center`/`right`), `lineColor`, `background` (`#RGB`, `#RRGGBB`, `#AARRGGBB`), `margin`
(0–200, default 10).

**Colour follows the same rule as QR**: `LayoutStyle.BarcodeDark` / `BarcodeLight` are their own
pair (`BarcodeDarkBrush` / `BarcodeLightBrush` to retune), because bars that inverted with a dark theme
would stop scanning. A block's `lineColor:` / `background:` win over both.

**Testing it.** The encoders are checked two ways. `BarcodeEncoderTests` pins the module strings against
the published tables and check-digit rules; `BarcodeReferenceImageTests` reads **externally generated
PNGs** back to modules and compares — point `NEXAFLOW_BARCODE_IMAGES` at a folder of
`barcode_<value>_<format>.png` files. That second one earned its keep immediately: it found four real
faults (Code 39 and Codabar drawing gaps as bars, pharmacode's one-module gap, and Code 128 not
switching subsets), and it is what showed the retail formats were printing their digits wrong.

19 of 20 reference images match at module level. The three publication images do not, and the cause is
the harness rather than the encoder: their readings are off by a module and parse as no valid EAN
symbol code, while ours decode correctly against the digits printed on those same images (the ISSN's
`0111011` then `0010001` are the L- and G-codes for 7, matching body 9770311175001).

---

## 2D symbols — the shared layer

QR was the first matrix symbology and everything about its block that was not the QR encoder turned out
to be the same for the next three: a rectangular grid of modules drawn as merged runs on a quiet-zone
ground, a flat `key: value` body, `cellSize` / `margin` / `dark` / `light`, and Reed–Solomon parity over
some Galois field. Those live in [`Nexaflow.Markdown/Matrix`](../src/Nexaflow.Markdown/Matrix), with the
one builder in [`Layout/Matrix`](../src/Nexaflow.Markdown/Layout/Matrix).

They render the way formulas and scores do — [docs/markdown-ast.md](markdown-ast.md). `MatrixParser`
reads the fence into a tree, and the code's own stage (`EncodeQr`, `EncodeAztec`, `EncodeDataMatrix`,
`EncodePdf417`) reads its fields, encodes them and names the parts the symbol is made of, because each
code reads its own fields, encodes its own way and is made of its own parts. What it leaves is only what a
picture needs (`MatrixSymbolNode`), so one builder, `MatrixBuilder`, lays out all four. The layout is hosted
read-only in the shared `NexaTextSurface`, which the caret arrows over like a word.

| Piece | Does |
|---|---|
| [`IModuleMatrix`](../src/Nexaflow.Markdown/Matrix/IModuleMatrix.cs) | any finished symbol: `Width`, `Height`, and whether a module is dark. Rectangular, because Data Matrix is |
| [`MatrixParser`](../src/Nexaflow.Markdown/Matrix/MatrixParser.cs) | any 2D block's body → a tree: a line per line, a field its key, colon and value. `Print(Parse(s)) == s` for anything |
| [`MatrixSettings`](../src/Nexaflow.Markdown/Matrix/MatrixSettings.cs) + [`MatrixBlockReader`](../src/Nexaflow.Markdown/Matrix/MatrixBlockReader.cs) | the drawing settings every 2D block takes, and the fields the parser found; a symbology's reader takes the fields these hand back and adds its own keys, and its stage marks the part at fault where the block will not read |
| [`MatrixSymbolNode`](../src/Nexaflow.Markdown/Matrix/MatrixNodes.cs) | what a code's stage leaves for drawing: its modules, which of the parts the code is made of each belongs to, the settings and a row-height multiplier for stacked symbologies |
| [`MatrixBuilder`](../src/Nexaflow.Markdown/Layout/Matrix/MatrixBuilder.cs) | the one builder: the symbol laid as a layout tree of the parts it is made of, each part's module runs merged into one geometry, aliased edges so no seam reads as a light line, and the quiet-zone ground. A block that will not read or encode is only ever read, so it is shown as it is written, with the part at fault marked and the reason beneath |
| [`GaloisField` + `ReedSolomon`](../src/Nexaflow.Markdown/Matrix/ReedSolomon.cs) | parity over a field chosen per symbology — `0x11D` for QR, `0x12D` for Data Matrix, the prime field 929 for PDF417, and one of `0x13`/`0x43`/`0x12D`/`0x409`/`0x1069` for Aztec by symbol size — with the generator's first root a parameter, because the standards disagree about it and getting it wrong is silent |

The QR code is re-pointed at all of it; its suite is what proves the shared codec. `QrColor` folded into
`HexColor`. The palette's `QrDark` / `QrLight` pair is what every 2D symbol draws in — a theme retuning
it retunes them all, which is the intent: they are "scannable dark on light", not "QR".

---

## Data Matrix — sub-support

A **`datamatrix`** fence generates an ECC 200 symbol. Registered as a
[`ContentLanguage`](../src/Nexaflow.Markdown/Engine/ContentLanguage.cs)
beside `qr` for the same reason.

**The encoder is ours** (ISO/IEC 16022), in
[`DataMatrixEncoder`](../src/Nexaflow.Markdown/Matrix/DataMatrix/DataMatrixEncoder.cs):
the thirty-row size table; ASCII encodation with digit pairs and the upper shift; C40 with all three
shift sets and every end-of-data rule the standard defines; ECI 26 for text outside ASCII; FNC1 and
Macro 05/06; the 253-state pad; interleaved Reed–Solomon under `0x12D` from the first root; and Annex
F's placement walk with its four corner cases. Both encodations are tried and the shorter wins — a
reader decodes either, so choosing is a matter of size only.

**Payloads** ([`DataMatrixPayload`](../src/Nexaflow.Markdown/Matrix/DataMatrix/DataMatrixPayload.cs))
are the `qr` vocabulary plus four that are message formats rather than text conventions:

| `type:` | Wire form |
|---|---|
| `gs1` | FNC1, then AIs and values with the brackets off; GS after each variable-length element that is followed by another. Fixed-length AIs (00, 01, 02, 11–17, 20, 410–417) are length-checked |
| `ppn` | Macro 06 around `9N` + PPN, `1T` + lot, `D` + expiry, `S` + serial, GS-separated. PPN = `11` + PZN + two check digits (ASCII values weighted 2–11, mod 97). The PZN's check (weights 1–7, mod 11) is verified first |
| `ntin` | FNC1, `01` + GTIN-14 (`0 4150` + PZN + mod-10 check), `17` + expiry, `10` + lot, `21` + serial |
| `mailmark` | the message verbatim, upper-case alphanumerics and spaces, exactly the length the format defines, in the size it mandates: 7 → 51 in 24×24, 9 → 90 in 32×32, 29 → 70 in 16×48 |

*A note on Mailmark:* the block guarantees length, character set and symbol size. The field layout
inside the message — country, format, version, class, supply-chain and item ids, postcode, service
type, customer content — is Royal Mail's barcode specification's, and their induction systems validate
it; the block does not.

**Testing it.** [`DataMatrixTestDecoder`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/DataMatrixTestDecoder.cs)
reads a symbol back: finder patterns checked, mapping unframed, codewords read, every Reed–Solomon
syndrome evaluated at its root (evaluation, not the encoder's division — two copies of one mistake agree
with each other), and ASCII/C40 decoded with the implicit-unlatch ending. The placement walk is the
one thing it shares with the encoder, being a transcription of the annex with no second derivation to
take; it is pinned instead by invariants over all thirty sizes (every bit of every codeword placed
exactly once, only the fixed corner left) and by the standard's own worked example — `123456` is
`142 164 186` with parity `114 25 5 88 102` in a 10×10 — which pins field, generator, first root and
digit pairing in one figure.

---

## PDF417 — sub-support

A **`pdf417`** fence generates a PDF417 symbol (ISO/IEC 15438), registered as a
[`ContentLanguage`](../src/Nexaflow.Markdown/Engine/ContentLanguage.cs)
beside `qr` and `datamatrix`. It is the first stacked symbology here, and the first user of
`MatrixBuilder`'s row-height multiplier.

**The encoder is ours** ([`Pdf417Encoder`](../src/Nexaflow.Markdown/Matrix/Pdf417/Pdf417Encoder.cs)):
text compaction with all four sub-modes and their latches and shifts, numeric compaction in 44-digit
groups through `BigInteger`, byte compaction five-to-six, the symbol-length descriptor, Reed–Solomon
over GF(929), the row indicators, and the layout.

**The symbol-character table is not.** It cannot be derived — every legal character is 17 modules of
four bars and four spaces each one to six wide, but that admits 1,484 characters in cluster 0 where the
standard uses 929, and the ones it picks follow no computable order (six orderings were tried against
known codeword→pattern pairs; all scored zero). So the 3 × 929 table is ingested from Uzi Granot's
PDF417 Barcode Encoder under CPOL 1.02 — see `ThirdPartyNotices.md` — and held packed 15 bits per
character, the leading bar and trailing space being implicit.

**It is verified, not trusted**, three ways:

- `Pdf417EncoderTests.EveryTableEntryIsALegalSymbolCharacter` checks all 2,787 entries against the
  standard's structural rules — 17 modules, eight elements of width 1–6, in the cluster they are filed
  under.
- `MatchesAnotherGeneratorsCodewordsForTheSameText` pins the data codewords for `nexaflow` to
  `[823, 143, 5, 344, 689]`, taken off a symbol this code had no hand in making.
- [`Pdf417ReferenceImageTests`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/Pdf417ReferenceImageTests.cs)
  decodes `*_PDF417.png` files from `NEXAFLOW_BARCODE_IMAGES` end to end.

**A latent bug this found.** `ReedSolomon.Generator` built ∏(x + gⁱ) rather than ∏(x − gⁱ) — written
the way every GF(2ⁿ) implementation writes it, multiply-and-XOR, which is correct only because −1 ≡ 1
in a binary field. QR and Data Matrix were unaffected and always had been; over GF(929) it produced
parity that was perfectly self-consistent and that no real scanner would accept. Only an external
reference could have caught it, which is the argument for keeping those images in the loop.

**Testing it.** [`Pdf417TestDecoder`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/Pdf417TestDecoder.cs)
reads a symbol back: the table reversed, the row indicators cross-checked against the shape they claim
(and against each other — the three clusters each carry part of it, so a disagreement is caught rather
than averaged), every Reed–Solomon syndrome evaluated at its root rather than re-divided, and the
compaction decoded. The rendered picture is rasterised and read back too.

---

## Aztec Code — sub-support

An **`aztec`** fence generates an Aztec Code (ISO/IEC 24778), registered as a
[`ContentLanguage`](../src/Nexaflow.Markdown/Engine/ContentLanguage.cs) beside
`qr`, `datamatrix` and `pdf417`. Both families are supported: **compact** (11-module core, 1–4 layers,
15×15 to 27×27) and the **full range** (15-module core, 1–32 layers, 19×19 to 151×151, with a reference
grid through the larger sizes). `format:` picks one; left alone the encoder takes compact while the
message fits, because at any given side length a compact symbol carries more.

**The high-level encoder is a shortest path, not a scan**
([`AztecHighLevelEncoder`](../src/Nexaflow.Markdown/Matrix/Aztec/AztecHighLevelEncoder.cs)).
Every character can be reached several ways — latch into the set it lives in, shift into it for one
character, or drop a run into a byte shift — and which is cheapest depends on what follows. So it is a
dynamic program over (position, character set in force). A greedy encoder fails this invisibly: the
symbol it makes still scans, it is just bigger than it needed to be. `DigitRunsCostLessThanLetterRuns`
and `ALoneCapitalIsShiftedIntoRatherThanLatched` are the two tests that would catch that. The latch
table itself is derived by Floyd–Warshall over the ten direct latches rather than written out, because
the transitive routes are where a hand-copied table is wrong (`Digit → Lower` goes through `Upper`, and
the cheap way there is not the obvious one).

**Bit stuffing.** A codeword whose leading *width − 1* bits are all equal gets a forced complementary
bit, so no codeword can be all ones or all zeros — a run that wide would read as reference grid rather
than as data. `StuffingLeavesNoUniformCodeword` runs 800 run-heavy bit streams through all four widths.

**The geometry was derived from reference images, and is verified against them**
([`AztecLayout`](../src/Nexaflow.Markdown/Matrix/Aztec/AztecLayout.cs)). This matters more
here than for the other symbologies: an encoder and a decoder that share a placement walk agree with
each other whether or not the walk is right, so a round trip proves nothing about the layout. The
orientation marks (three dark modules then two, one and none, clockwise from the top left), the
mode-message ring, the data spiral's direction and starting corner, the first Reed–Solomon root, and the
leading pad bits were all settled by comparing against symbols from two other generators —
[`AztecReferenceImageTests`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/AztecReferenceImageTests.cs)
keeps that check in the suite, and asserts equality module for module, not merely that the text decodes.

**Two closed forms replace two tables.** The symbol size is `(compact ? 11 : 14) + 4·layers`, plus, for
the full range, the reference-grid lines (`+ 1 + 2·((base/2 − 1) / 15)`); the capacity is
`((compact ? 88 : 112) + 16·layers) · layers`, which is just the area of the ring the layers occupy.
Both are asserted against the standard's published tables — all 32 full-range sizes and all 32
codeword counts — rather than against what the code computes, because a formula that is right for the
sizes you happened to try is the failure mode here.

**Still to build — wanted, not declined:** **Aztec Runes**, **reader-initialisation symbols**, and
**structured append** (`aztec-runes`, `aztec-reader-init`, `aztec-structured-append`).

The first two are *blocked* rather than deferred, and the distinction matters because it says what would
unblock them: both are defined in the standard's annexes, whose bit-level detail is not public, and there
is no reference symbol to validate an implementation against — so an attempt cannot be told apart from a
symbol that looks right and carries nothing. What moves them is a reference symbol or the annex text, not
another go at the encoder. Structured append is a different shape: it is one payload across several
symbols, so what it needs first is a **block syntax for a symbol set**, which is our question rather than
the standard's.

> An earlier version of this section read as a design decision — "not implemented", with the reasons
> arranged as justification. They were obstacles, not choices, and writing them up that way hid three
> wanted features from every list that asks what is left to do.

---

## Chemical structures — sub-support

A **`smiles`** fence draws molecules from SMILES strings, in the format described at
[markdown.org](https://markdown.org/tools/diagrams/chemistry/): a molecule per line, an optional caption in
double quotes after it, `#` comments, and the `chemistry` keyword, which may open the block and may be
left out. It is registered as a
[`ContentLanguage`](../src/Nexaflow.Markdown/Engine/ContentLanguage.cs), and is the
fourth language on the shared syntax tree ([markdown-ast.md](markdown-ast.md#smiles)).

| Piece | What it does |
|---|---|
| [`SmilesParser`](../src/Nexaflow.Markdown/Chemistry/SmilesParser.cs) | the block and each molecule into a lossless tree, to the character: bracket atoms (isotope, symbol, chirality, hydrogens, charge, class), organic-subset and aromatic atoms, the seven bond symbols, branches, ring closures (`1`, `%12`) and dots. What will not read is held with the reason |
| [`SmilesPipeline`](../src/Nexaflow.Markdown/Chemistry/SmilesPipeline.cs) | four stages: `ConnectAtoms` says what each atom is and which are bonded, pairing ring closures; `CountHydrogens` fills unbracketed atoms up to their valence and flags atoms with too many bonds; `Kekulize` gives aromatic rings alternating double bonds by maximum matching; `DepictStructure` says where every atom goes |
| [`Elements`](../src/Nexaflow.Markdown/Chemistry/Elements.cs) | the periodic table, RDKit's valence lists, and a charge moving an atom along its row (N⁺ bonds like carbon) |
| [`SmilesNodes`](../src/Nexaflow.Markdown/Chemistry/SmilesNodes.cs) + [`MoleculeRings`](../src/Nexaflow.Markdown/Chemistry/MoleculeRings.cs) | what the stages say, in the molecule's own nodes: each atom (`AtomNode`), each written bond and ring closure, and the molecule as the graph they make with where its atoms go (`MoleculeNode`); ring bonds, and the smallest set of smallest rings |
| [`StructureLayout`](../src/Nexaflow.Markdown/Chemistry/Depiction/StructureLayout.cs) | 2D coordinates, which `DepictStructure` hangs on each molecule: ring systems as polygons edge on edge, chains grown as zig-zags with `/` `\` honoured, overlaps untangled across single bonds, the result straightened, and a wedge per `@`/`@@` centre |
| [`CageLayout`](../src/Nexaflow.Markdown/Chemistry/Depiction/CageLayout.cs) | a cage drawn as the solid it is: built in 3D from its bonds and angles (classical scaling, then stress majorization), seen from whichever of four hundred directions `Readability` scores clearest — its substituents included — and kept only where that reads better than the flat drawing |
| [`SmilesBuilder`](../src/Nexaflow.Markdown/Layout/Chemistry/SmilesBuilder.cs) | the drawing: carbon as a corner, other elements as symbols with their hydrogens away from the bonds, charges and mass numbers, ring double bonds inside the ring, bonds coloured half and half by `LayoutStyle.Elements`, wedges, captions, and entries flowing to the column |

**Read-only, but selectable.** Every atom and every written bond is a piece carrying the part it was
typed as, so a selection across a structure copies its SMILES. A structure is only ever read, so
anything wrong — a carbon with five bonds, an aromatic ring that cannot alternate, a string with no atom
that reads — shows the block as it is written, the atom or entry at fault waved under and the reason in
red beneath.

**Held to RDKit.** Hydrogen counts and what is refused follow RDKit, which is what most SMILES is written
for. Nitrogen makes three bonds, except that a nitro group written `N(=O)=O` is accepted, as RDKit's
clean-up accepts it; a neutral four-bonded nitrogen is flagged, with the charged form offered.
[`SmilesCorpusTests`](../src/Nexaflow.Tests/Nexaflow.Tests.Markdown/Chemistry/SmilesCorpusTests.cs) runs
the reader and the layout over SmilesDB's 5,481 molecules against a reference RDKit made: every one reads
back exactly, the refusals and every atom's hydrogens agree, and fewer of our drawings overlap atoms than
RDKit's own.

**Cages are drawn as solids.** Adamantane, cubane, hexamine, the phosphorus oxides, quinuclidine, tropane
— a ring system whose rings share three atoms or more, or an atom shared by three rings, is laid out in
three dimensions and drawn as a picture of the solid, the way a textbook draws it, with each bond at the
back broken where it passes behind one at the front. It is framed the way the textbook frames it, because
that is what makes a picture of a solid read as one rather than inside out: a family of parallel bonds
stands straight up the page, seen from above so their tops are nearer the reader, with the nearest of them
left of the middle — the framing of Wikipedia's adamantane and hexamine. The flat drawing is scored by the same yardstick and
wins whenever it reads as well, so norbornane and the bicycles that draw cleanly on a page stay flat. A system holding an aromatic ring, or a ring larger than eight, is never drawn as a solid: morphine
and a cryptand are drawn flat by everyone. Where a cage's symbols crowd one another, the structure's bonds
are drawn up to half as long again.

**Known limits.** A `/` `\` inside a large ring cannot bend the ring it is part of, so its geometry follows the ring. A stereocentre in a cage gets its wedge from the page
as drawn, not from the solid's depth. Only tetrahedral centres get wedges: `@AL`, `@SP`, `@TB`
and `@OH` read, but draw no stereo. There is no option to draw hydrogens explicitly, and no settings line.

---

## Word clouds — sub-support

A **`wordcloud`** fence packs words into a picture, each set at the size its weight comes to. The body is a
flat list of `key: value` lines doing two jobs: **the settings are the lines above the words**, and the
first word closes them — after it, every line is a word and what it counts for, settings' names included.
That rule is what lets a cloud count `shape`, `scale`, `colour` and `gap`, which are ordinary English as
well as settings; the one case it cannot reach — a cloud whose *heaviest* word is named like a setting — is
written in quotes, `"shape": 40`, which makes a word of it wherever it stands. `#` starts a comment. It is
registered as a
[`ContentLanguage`](../src/Nexaflow.Markdown/Engine/ContentLanguage.cs), and is
on the shared syntax tree ([markdown-ast.md](markdown-ast.md#word-clouds)).

| Piece | What it does |
|---|---|
| [`WordCloudParser`](../src/Nexaflow.Markdown/WordCloud/WordCloudParser.cs) | the block into a lossless tree, to the character: a line's key, its colon and its value, the quotes around a word held beside it rather than in it, comments and space as trivia. A line that is neither is held with the reason |
| [`ResolveCloud`](../src/Nexaflow.Markdown/WordCloud/Stages/ResolveCloud.cs) | the stage saying what the settings and colours come to, on the block; a value a setting cannot take stops it being a cloud, marked where it is written |
| [`ResolveWords`](../src/Nexaflow.Markdown/WordCloud/Stages/ResolveWords.cs) | the stage saying each word's weight, when it is packed (heaviest first) and its size — the lightest word at `minSize`, the heaviest at `maxSize`, the rest between them on a linear, root or log scale; a weight that will not read keeps its line, marked where it is wrong |
| [`WordMask`](../src/Nexaflow.Markdown/WordCloud/WordMask.cs) | a word's letters filled onto a grid of cells, from the outlines the type engine hands over — the shape the fitting reads |
| [`WordCloudShapes`](../src/Nexaflow.Markdown/WordCloud/WordCloudShape.cs) | how far the outline reaches at each angle: circle, cardioid, diamond, square, triangle, triangle-forward, pentagon, star |
| [`WordCloudStencil`](../src/Nexaflow.Markdown/WordCloud/WordCloudStencil.cs) | the shape a cloud is packed *into* — letters, or a picture's silhouette — as a grid of cells saying where a word may go |
| [`WordCloudBoard`](../src/Nexaflow.Markdown/WordCloud/WordCloudBoard.cs) | the picture as a grid of free and taken cells, and the search outwards from the middle that finds a word its place |
| [`WordCloudRandom`](../src/Nexaflow.Markdown/WordCloud/WordCloudRandom.cs) | the throw every choice is made from, taken from the block's `seed:` so the same source always gives the same cloud |
| [`WordCloudBuilder`](../src/Nexaflow.Markdown/Layout/WordCloud/WordCloudBuilder.cs) | setting each word, asking for its outline, packing it, and laying it out as a run of text where it landed |
| [`CloudInk`](../src/Nexaflow.Markdown/Layout/WordCloud/CloudInk.cs) | what a word is drawn in: the palette's series colours in turn, colours written out, or a scattered dark or light throw |

**The packing is `wordcloud2.js`'s, ported.** Words go down heaviest first; each takes the first place it
fits, searching outwards from the middle along rings of ever-growing radius; nothing is moved once it is
down. The `shape:` is not a boundary and nothing is clipped by it — it pulls the ring in at the angles where
the outline is nearer the middle, so the words simply run out where the outline is — which means a shape only
reads as one with a few hundred words to run out against. The places at one radius are tried in a shuffled
order, because tried in the order they are computed the words stack into spokes.

**A shape it runs out at, or a stencil it fills.** `shape:` is the first of two ways to shape a cloud and the
weaker one — it pulls the rings in and the words run out at the outline, which is all a circle or a star
needs and is no use at all for a letter, whose edge is not a function of its angle. `letters:` and `mask:`
are the other way round: every cell outside the shape is taken before a word is placed, so the packing fills
it from the inside and never has to know what shape it is. A stencil sets `shape:` and `ellipticity:` aside
while it is in force, sizes the picture to its own proportions, and is what makes a cloud spell a word or
hold a silhouette. A picture is found exactly as an `![](…)` is — the host's resolver, then the document's
folder (`ContentInputs.Pictures`) — so a block can reach no picture an image could not, and the part
of it that is the shape is its own to say: one drawn with transparency means the part that is there, one
without means the part that is dark.

**The fitting is by the letters, not the boxes.** That is what makes a cloud a cloud: a short word slides
under a capital's arm and into the bowl of a `g`. `wordcloud2.js` gets each word's shape by drawing it on a
canvas and reading the pixels back; there is no canvas here, so the glyph outlines are filled straight onto
the grid — the same answer, without a rendering pass, and testable without a desktop.

**The same block always gives the same cloud.** A cloud is laid out again from nothing on every keystroke,
every change of theme and every change of column width, so the throw comes from the block rather than from
the clock (`seed:`, and a generator of its own rather than `System.Random`, which is free to change how it
draws between runtimes). A reader adding a word watches the rest hold still.

**The picture is what was drawn, not the room it was given.** `width:` and `height:` bound how far out the
words may go; the layout is then trimmed to the union of what was placed. A cloud of a dozen words in a wide
column is a small picture rather than a dozen words marooned in a field of nothing pushing the prose either
side of it apart — which is what a fixed canvas, as `wordcloud2.js` has, would give.

**Settings**

| Key | Default | What it is |
|---|---|---|
| `width` | the column, up to 900 | how much room across the packing may use, in pixels |
| `height` | 0.6 × the width | how much room down it may use |
| `shape` | `circle` | `circle`, `cardioid`, `diamond`, `square`, `triangle`, `triangle-forward`, `pentagon`, `star` |
| `letters` | none | letters to pack the cloud into the shape of, set in the block's own face |
| `mask` | none | a picture whose silhouette to pack into, named as an `![](…)` names one |
| `ellipticity` | `0.65` | how far the cloud is squashed towards its waist; `1` is round |
| `font` | `Segoe UI, Arial, sans-serif` | the faces a word is set in, first that the machine has |
| `bold` | `true` | whether the words are set bold |
| `minSize` / `maxSize` | `12` / `72` | the sizes the lightest and heaviest words are set at |
| `scale` | `sqrt` | how a weight becomes a size: `linear`, `sqrt`, `log` |
| `gridSize` | `4` | how finely a word's shape is known when it is fitted, in pixels |
| `gap` | `2` | clear air kept around every word |
| `rotate` | `0.1` | the share of the words set on their side, nought to one |
| `minRotation` / `maxRotation` | `-90` / `90` | the angles a turned word may take, in degrees; negative reads upward |
| `rotationSteps` | `0` | how many angles there are between them; `0` is any angle, `2` the tidier level-or-on-its-side look |
| `color` / `colour` | `theme` | `theme`, `random-dark`, `random-light`, or colours to take in turn |
| `background` | none | what the picture is drawn on; the page it sits on where absent |
| `seed` | `1` | the throw the placement makes |
| `shuffle` | `true` | whether the places at one radius are tried in a shuffled order |
| `fit` | `true` | whether a word too big for the room left is set smaller until it fits |

`weightFactor` has no counterpart: it is a JavaScript function, and a block cannot hold one. `minSize` and
`maxSize` say the same thing in a form a block can — and better, because the weights in a block are whatever
somebody counted, and one multiplier cannot suit counts in the tens and counts in the thousands alike.

**Editable where it is drawn.** Every word is a run of text carrying the characters it was written with, so
the caret stands in it, a drag picks out its letters, and typing into the picture edits the block, as it does in a
formula and a barcode. The weights are drawn nowhere and are edited in the block's source.

**Two kinds of failure.** A setting given something it cannot take, or a line that is not a pair, stops the
block being a cloud at all: its lines are shown as they were written with the reason waved under them, which
is all anyone can do with them. A weight that will not read is a different thing — the block is well formed,
that word is the part being edited, and the other forty words are still a cloud — so the line keeps its wave
and loses its place in the picture. A word there was no room left for says so too, as a warning, because a
word silently missing from a cloud is a word the reader believes was never counted.

**Known limits.** One word to a line: a phrase is drawn as written, but nothing splits prose into words or
counts them. There is no `origin:` and no `drawOutOfBound` — a cloud packs from the middle of its room and
stays inside it — and no hover or click behaviour beyond the selection every block has.

---

## Musical Notation — sub-support

### One path

ABC and LilyPond are two ways of writing the same thing, and one engraver draws both.

- **Where it is written.** A fenced ```abc or ```lilypond block, or a file of its own, `.abc` or `.ly`.
  Both are described in [`Shipped`](../src/Nexaflow.Markdown/Engine/Languages/Languages.cs) — one
  language per notation in [`ContentLanguages`](../src/Nexaflow.Markdown/Engine/ContentLanguages.cs) —
  so one path lights it up on both markdown surfaces. Music has no block syntax of its own: it is a
  fenced language like Mermaid or a QR code, read by the same table.
- **How it is read.** Each notation is read into its own syntax tree, which prints back exactly what was
  written, and worked over by a pipeline of stages —
  [`AbcPipeline`](../src/Nexaflow.Markdown/Music/Abc/AbcPipeline.cs) and
  [`LilyPondPipeline`](../src/Nexaflow.Markdown/Music/LilyPond/LilyPondPipeline.cs) — that say what each note
  lasts and sounds, what each field or command sets, what each mark and each run of words written against a note
  is, and — ABC — which syllable is sung on which note or — LilyPond — how a chord's name is spelled, in the
  notation's own nodes and the ones every notation shares ([`MusicNodes`](../src/Nexaflow.Markdown/Music/MusicNodes.cs)).
- **How it is drawn.** A reading per notation —
  [`AbcEngraver`](../src/Nexaflow.Markdown/Scores/Abc/AbcEngraver.cs),
  [`LilyPondEngraver`](../src/Nexaflow.Markdown/Scores/LilyPond/LilyPondEngraver.cs) — walks that tree,
  each its own way, into rows of bars, and both are an [`Engraver`](../src/Nexaflow.Markdown/Scores/Engraver.cs),
  the one engraver, which lays the rows through a layer onto the layout tree the formulas and barcodes already use —
  [`MusicBuilder`](../src/Nexaflow.Markdown/Layout/Scores/MusicBuilder.cs) lays it out in whatever medium
  the block is drawn in. Every
  piece of the picture says which characters it was drawn from, which is what makes a note something a
  reader can click, select and edit in place. Given a page, the music takes 80% of its width and sits in the middle
  of it — a page decision, made by the builder round the score (`MusicBuilder`) rather than by the engraving, which fills
  whatever width it is handed. Design: [docs/markdown-ast.md](markdown-ast.md).

A notation's builder does only what that notation leaves to it. ABC writes down where its bars and beams
go; LilyPond leaves bars, beams and printed accidentals to whoever engraves it, so its builder plays the
music through to find them (see *LilyPond coverage*). Everything after that — staves, heads, stems, beams,
curves, words, spacing and line breaks — is the one engraver's. What a string, a name, a chord's name and a syllable say
is read off the parts the parser made of them ([`LilyPondText`](../src/Nexaflow.Markdown/Music/LilyPond/LilyPondText.cs)):
a string is its quotes and a letter for each character, an escape being the one it writes, so a title is selected a
letter at a time; a chord's name is its root, its quality and its bass, which a stage spells as a lead sheet does; a
syllable is its words and any duration after them. No builder takes one apart, and none works out what a command's
arguments set: that is said once, on the command, whatever it is played under.

**Editing it.** A ```abc block is written on in place. Click a note head to select the note, click a
beamed pair to select the pair, drag for a run — then:

| | |
|---|---|
| `A`–`G` | a note, in the octave the one before it was in |
| Page Up / Page Down | an octave up or down |
| `#` / `_` | a semitone up or down, spelled out |
| `+` / `-` | longer or shorter |

…all of them on the selection, or on the note the caret has just passed. A right-click offers the same set
as a small ribbon, so nobody has to remember a key. Design: [docs/markdown-ast.md](markdown-ast.md). A
LilyPond block is drawn and selected the same way; the verbs that type on it are ABC's so far.

A part song is a **bracketed system**: one staff per voice, sharing one bar grid, with a bracket down the
left, the bar lines running through, the voice names at the left of the first line, and each voice in the
clef its `V:` asked for. Voices the source barred differently stack honestly instead — forcing a grid onto
parts that disagree about where the bars are would misalign every bar after the first difference.

**What it reads and does not act on.** Everything below parses and round-trips — the tree holds every
character of it — and nothing downstream does anything with it yet. That is the honest shape of a gap in
this design: the reading is never the thing that is missing.

| | |
|---|---|
| Voice overlays (`&`) | read, and marked *read and not engraved* so a reader is told |
| `Q:` tempo, on a line or inline | read; no tempo is printed anywhere |
| `%%` stylesheet directives | read as comments; none is obeyed |
| `P:` parts | read as a field; the part order is not applied |
| A mid-tune `T:` | read; not printed as a section heading |
| Clef **inference** | a voice takes the clef its `V:` or `K:` names, and the treble otherwise. It does not read one off the part's range, so a bass line that names no clef sits in ledger lines |

**What the corpus does and does not say.** Ten thousand real tunes are held against the reading
(`AbcCorpusTests`, parse-level, no fonts): every one round-trips exactly, the parser only ever copies, and
no pipeline stage changes the source. A sample of them is engraved as well (`AbcCorpusRenderTests`): none
throws, almost none comes out empty, and every piece that names source names source the tune has.

**None of that says the drawing is right.** The corpus ships a reference picture beside every tune and
nothing here has ever looked at one. A ranking sweep against them — the shape `LatexPictureSweepTests`
already has, with `GrayImage.InkOverlap` — is the missing oracle, and until it exists "it engraves" is the
strongest claim available.



**One engraver, two readings.** Both notations are drawn with the bundled **Bravura** SMuFL font (SIL OFL)
plus the medium's outlines — no browser, no JS, matching the diagram engine's native approach. Ink follows the
`LayoutStyle`; the score sizes to **40–80% of the column, centred**, and wraps by width (honouring
notation line breaks first). Where nothing can be drawn the source is shown instead; where part of it
cannot, the rest is drawn and that part is marked where it was written.

| Notation | Read by | Support | Not yet |
|---|---|---|---|
| **ABC** ([spec](https://abcnotation.com/wiki/abc:standard:v2.1)) | [`AbcParser`](../src/Nexaflow.Markdown/Music/Abc/AbcParser.cs) | **Complete for the practical language** — see the table below. | Voice overlays (`&`), inline `[L:]`/`[Q:]`, `%%` stylesheet directives, clef inference, `P:` parts. |
| **LilyPond** ([docs](https://lilypond.org/doc/v2.26/Documentation/notation/index)) | [`LilyPondParser`](../src/Nexaflow.Markdown/Music/LilyPond/LilyPondParser.cs) | **Complete for the practical language, at par with ABC** — see the table below. | Polyphony within one staff (`<< … \\ … >>` — the first voice is engraved), dynamics and hairpins, figured bass, mid-staff clef changes, note names other than Dutch, embedded Scheme (read and skipped). |

**The two notations are held to each other.** `TheSameTuneInBothNotations_EngravesTheSame` writes *Speed the
Plough* — the tune both sample docs print — in ABC and in LilyPond, engraves both, and asserts that every bar's
note heads sit on the same lines and spaces. Any drift between the two readings — an octave off, a bar closed
in the wrong place, a duration mis-scaled — moves a head, and that is where it shows.

### A tune can also be a file

`.abc` and `.ly` open in the **markdown tab**, each as the one block it is rather than as a document that
contains one.

The mechanism is `NexaTextSurface.WrittenIn` — the name of a language a fence can name, or empty for a
document. The surface's engine lays the text out in that language alone: nothing is put round it to say what
it is, so `MarkdownViewModel.Markdown` holds the tune and nothing else, `Save` writes exactly what was read,
and **the bytes on disk never carry a wrapper**. A file that was never markdown does not become markdown by
having been opened. Laid out by its own language, it is drawn as that language draws it — at the body size
and from the left edge, not centred as a block in a document is.

The Solver's LaTeX tab is the same property holding `latex`: the concept is "content in one language", and
maths is one of them.

| Touch point | Where |
|---|---|
| Which extensions are one block, and in what language | [`SingleBlockFiles`](../src/Nexaflow.Features/Nexaflow.Features.Markdown/SingleBlockFiles.cs) — one row per file type |
| The tab that opens | [`AsWritingAction`](../src/Nexaflow.Features/Nexaflow.Features.Writing/FileActions/AsWritingAction.cs), experience `/text/writing`, which opens the file in the format claiming its extension ([`MarkdownWritingFormat`](../src/Nexaflow.Features/Nexaflow.Features.Writing.Markdown/MarkdownWritingFormat.cs)) |
| The extension → experience mapping | `default-filemap.json` |
| The editor property | [`NexaTextSurface.WrittenIn`](../src/Nexaflow.Visuals.Avalonia.Text/Surface/NexaTextSurface.cs) |

Adding another notation is a row in `SingleBlockFiles`, a filemap entry, and nothing else — the reading,
the rendering, the inline editing, the dirty tracking and the saving are the markdown tab's, unchanged.



### ABC coverage

| Construct | Written | Engraved as |
|---|---|---|
| Pitches | `C,, … C … c … c''` | Note heads with ledger lines, any octave |
| Note lengths | `A/4 A/2 A/ A A2 A3 A6 A7 A12 A16` | 32nd → **breve** (double whole), with up to 3 augmentation dots |
| Unit note length | `L:1/16`, `L:1/8`, `L:1/4` | Rescales every multiplier; defaults from the meter when absent |
| Beams | whitespace grouping | Primary + secondary beams; **flat unless the group's contour is monotonic** |
| Bar lines | `\|` `\|\|` `[\|` `\|]` `\|:` `:\|` `::` | Single, double, thick-thin, thin-thick, both repeat forms |
| Repeat brackets | `\|1 … :\|2 …`, `[1` | Numbered bracket above the staff, closing at the repeat |
| Broken rhythm | `A>A` `A<A` `A>>A` `A>>>A` | Dots one side, halves the other; the short note keeps a stub beam |
| Tuplets | `(2 (3 (4 … (p:q:r` | Compressed spacing + the number above; a bracket when unbeamed. `q` reads the meter |
| Ties & slurs | `A-A`, `(AB)`, nested `((AA)A)` | Curves; ties cross bar lines and system breaks, slurs bow away from the stems |
| Accidentals | `__A _A =A ^A ^^A` | 𝄫 ♭ ♮ ♯ 𝄪, sized so a double-flat clears its note head |
| Chord symbols | `"Gm7"D` | Text above the staff |
| Annotations | `"^Fine"` `"_x"` `"<x"` `">x"` | Text placed above / below / left / right |
| Decorations | `.` `~` `H` `L` `M` `O` `P` `S` `T` `u` `v`, `!name!` | Staccato, roll, fermata, accent, mordents, coda, segno, trill, bowings — note marks hug the head, staff marks stack above |
| Grace notes | `{g}A`, `{gAGAG}A`, `{/g}A` | Cue-size heads, beamed, slashed for an acciaccatura |
| Chords | `[CEG]2` `[A4d4]` | Stacked heads on one stem; seconds displaced across it |
| Keys & modes | `K:C` `K:Cm` `K:C Lydian` `K:Bb` `K:F# clef=bass` `K:F bass` | Full circle of fifths from tonic + mode, in any case, glued or spaced; a clef named on the `K:` with or without its `clef=` |
| Meter | `M:4/4` `M:C` `M:C\|` `M:none` | Figures, or the **C / ¢ symbols** when the source asked for them; free meter prints none |
| Mid-tune changes | `K:` `M:` in the body, `[K:G]` inline | Key/meter change printed in place and carried into the next system's header. A mid-tune `T:` is read and not printed (see above) |
| Rests | `z2` `x2` `Z` | Visible, invisible (time only), whole-bar (centred) |
| Voices | `V:` / `V: 1` / `[V: P1]` at the start of a line | A **bracketed system**: one staff per voice, sharing one bar grid, with the bar lines running through and the voice names at the left, each voice in the clef its `V:` or `K:` names. A line that opens by naming its voice is that voice's line — the shape a part song written a bar to a line takes. Voices the source barred differently fall back to an honest stack |
| Lyrics | `w:` with `-` `_` `*` `\|` `~` `\-` | Syllables under the notes, hyphens, melisma extenders, bar sync, stacked verses |
| Header fields | `T:` `C:` `O:` `R:` `S:` `Z:` `N:` `W:` | Title + subtitles centred; `R:` italic top-left; `C: (O:)` top-right; `N:`/`S:`/`Z:`/`W:` under the score |

### LilyPond coverage

Three things LilyPond leaves to whoever engraves it have **no ABC counterpart**, and they are where a LilyPond
engraving can be wrong in a way an ABC one cannot. All three follow from the meter and the key in force where a
note is *played* — and a definition's notes are played wherever the definition is used, each time in that
place's meter — so the builder works them out by playing the music through, not by reading them off the tree
([`LilyPondEngraver.Bars`](../src/Nexaflow.Markdown/Scores/LilyPond/LilyPondEngraver.Bars.cs)):

- **Bar lines come from the meter.** A `|` is a bar *check*, not a bar line: a tune with none in it still bars
  itself, and a check names the line the meter implies there, so a reader can point at it — a line nobody
  wrote names nothing. `\partial` shortens the pickup, `\cadenzaOn` suspends barring altogether, and a
  `\bar "…"` may arrive *after* the meter has already closed the bar it belongs to, so it reaches back to it.
- **Beams come from the meter too**, the way LilyPond beams them rather than how the source is spaced: by the
  beat, except that eighths go by the half bar in four-four and two-two and a whole three-four bar goes under
  one beam. Checked against `lilypond.exe`'s own engraving.
- **Accidentals are printed, not written.** A note name carries its own alteration — `fis` is F sharp whatever the
  key — so unlike ABC the source never says "print a sharp here". That is an engraving decision, and it follows the
  ordinary rule: print one only where the note departs from what is already in force in that bar.

| Construct | Written | Engraved as |
|---|---|---|
| Pitch entry | `\relative c'`, `\fixed c'`, `\transpose c d`, absolute | Nearest-octave tracking; `c` is C3 and `c'` middle C; a chord measures note by note, and the note after it measures from its first |
| Note names | `c cis cisis ces ceses`, `as` `es` | Dutch names, including the contracted flats |
| Note lengths | `\breve 1 2 4 8 16 32 64`, `4.`, `2*3` | Breve → 64th, dots, duration scaling; a bare note inherits the last length |
| Beams | the meter, or a manual `[ … ]` | Eighths in fours in common and cut time, the whole bar in three-four, threes in a compound meter, pairs otherwise; shorter values by the beat. A tuplet beams as itself, and a beam never runs from one tuplet into the next |
| Bar lines | `\bar "\|\|" "\|." ".\|:" ":\|." ":\|.\|:"` | Double, final, both repeat forms — reaching back to the bar the meter already closed |
| Bar checks / pickup | `\|`, `\partial 4`, `\cadenzaOn` | A check names the bar line it checks; a pickup shortens the first bar; a cadenza suspends barring and prints no meter |
| Repeats | `\repeat volta 2 { … }`, `\alternative`, `\volta 1,2 { … }` | Repeat bar lines + numbered brackets — numbered as each `\volta` says, or in order — the last one stopping where its ending does; `\repeat unfold n` is written out |
| Tuplets | `\tuplet 3/2 { … }`, `\times 2/3 { … }` | Compressed spacing + the number; the *time* is scaled, so the bar still adds up |
| Ties & slurs | `c~ c`, `c( d e)`, phrasing `\(` `\)` | Curves; `(` opens on the note it *follows*, where ABC's precedes |
| Chords | `<c e g>2`, `<c e g>~`, `q` | Stacked heads on one stem; `q` repeats the chord before it |
| Grace notes | `\grace`, `\acciaccatura`, `\appoggiatura` | Cue-size heads, beamed, slashed for an acciaccatura |
| Articulations | `-.` `->` `--` `-^`, `\staccato` `\fermata` `\trill` `\upbow` … | Note marks hug the head; staff marks stack above |
| Text | `c^"Fine"`, `c_"dolce"`, `\markup` | Placed above / below the note, clear of the staff |
| Chord symbols | `\new ChordNames \chordmode { c1 g:7 bes:maj }` | Spelled as a lead sheet spells them — `G7`, `B♭maj7` rather than LilyPond's own triangle — and placed above the note they start on, matched by *time* against the melody |
| Keys & modes | `\key c \major`, `\minor` `\dorian` `\lydian` … | Full circle of fifths from tonic + mode |
| Meter | `\time 4/4` `2/2` `6/8`, `\numericTimeSignature` | 4/4 and 2/2 print as **C / ¢** — LilyPond's default — until the source asks for figures, which it may do *after* the `\time` it applies to |
| Rests | `r2` `R1*3` `s1*2` | Visible; whole-bar and spacer rests written out one bar at a time, a spacer printing nothing |
| Staves | `\new Staff`, `\with { instrumentName = … }`, `StaffGroup`/`ChoirStaff`/`PianoStaff` | One staff per `\new Staff`; staves that run in step are **bracketed into one system** with a shared bar grid |
| Lyrics | `\addlyrics`, `\new Lyrics \lyricsto "id"`, `--` `__` `_` | Syllables under the notes, hyphens, melisma extenders, stacked verses; a rest takes no syllable, and a slur or tie holds one over the notes it joins |
| Header | `\header { title composer opus poet source … }` | Mapped by *where LilyPond prints each field*: title centred, poet/meter top-left, composer (and opus) top-right |
| Structure | `\score`, `\book`, `name = { … }` + `\name`, `%` and `%{ … %}` | Definitions played where they are used, in that place's meter (so `\global` flows into a voice); Scheme `#( … )` read and skipped |

**Engraving rules.** The judgement calls live in
[`Engraving`](../src/Nexaflow.Markdown/Scores/Rendering/Engraving.cs), separate from the
drawing so they can be asserted rather than eyeballed:

- **Stems** point away from the middle line, and in a beam group or a chord the note reaching furthest from it
  decides for all of them. A note *on* the middle line stems down — a convention borrowed from the corpus,
  whose own engraver does so across all ten thousand of its tunes.
- **Beams** take half the group's interval, capped in both rise and steepness, and go **flat whenever the
  contour isn't monotonic**: `ABcdABcd` climbs twice but zig-zags, so a leaning beam would assert a
  direction the music doesn't have.
- **Justification**: every system but a short final one fills the same width. The short one is *not*
  stretched to match, but nor is it left at its natural width — it is scaled by the same factor its
  siblings were, so its note spacing is continuous with the lines above and only the right edge is ragged.
- **Note spacing** follows `base + rate × √duration` — the classical proportional-but-compressed curve, so a
  whole note is about three times an eighth rather than eight times it — with a floor of a note head plus air
  so a septuplet's heads can't touch.
- **Room outside the staff** is measured from the notation, not fixed: how far the ledger heads, stems, beams
  and marks actually reach decides, and everything that lives outside the staff (chord symbols, text, repeat
  brackets, lyrics) is placed against *that*. A chord symbol belongs above the music, and how high that is
  depends on how high the music went. A row of words is as tall as the words set in it, so text over the
  staff clears its top line.
- **Lyrics** charge a note only *half* its syllable plus half its neighbour's, because a syllable is centred
  under its head. Charging the full width made a line of long and short words lurch.
- **Glyphs** are drawn as filled outlines, not as text: a text pipeline gamma-corrects glyph coverage,
  which visibly fattens a music font's thin strokes.

**A score's words are pieces like its notes.** The title, subtitles, credits and the notes under the score
are drawn by the builder, each naming the characters it was drawn from, so they select in the same drag as
the music.

**Selecting it.** Click a note head for the note, a beamed group for the group, drag for a run — the
selection every engraved block shares, over the pieces the builder names. Figured bass, polyphony within a
single staff, dynamics and MIDI playback remain on the roadmap (tracked as `should` nodes under
`product:score-renderer`).

---

## Extensions — not read

Extensions other markdown readers offer that this one has no rule for. None are supported, so none are tested. Heading
anchors are not among them: every heading is named GitHub's way, numbered over the whole document by its outline
(`WithOutline`, `ContentOutline`).

| Extension | What you lose |
|---|---|
| Generic attributes | `{#id .class key=val}` on headings/blocks/inlines. |
| Smileys | `:)` / `;-)` → emoji. Emoji shortcodes are read; a smiley is the characters typed. |
| Custom containers | `::: warning … :::` fenced/inline containers. |
| Media links | YouTube/Vimeo/audio/video embeds. |
| JIRA links | `ABC-123` → issue links. |
| Soft-as-hard breaks | Treat every newline as a break. |

---


## Correlation plots — sub-support

Four fences — **`scatter`**, **`bubble`**, **`heatmap`** and **`density2d`** — draw a table of values
against a pair of axes. They share one grammar
([`PlotParser`](../src/Nexaflow.Markdown/Plot/PlotParser.cs) →
[`PlotPipeline`](../src/Nexaflow.Markdown/Plot/PlotPipeline.cs) →
[`PlotBuilder`](../src/Nexaflow.Markdown/Layout/Plot/PlotBuilder.cs)), because they differ in what
is drawn rather than in what is written — the division ggplot2 makes. Registered as a
[`ContentLanguage`](../src/Nexaflow.Markdown/Engine/ContentLanguage.cs), one
instance per fence, and drawn on the **shared layout tree**
([markdown-ast.md](markdown-ast.md#correlation-plots)).

**The block is settings, then a table.** The settings are the `key: value` lines above it and the first
row closes them, so a column headed `size` is a column; a bare `data` line closes them on purpose. A `#`
starts a comment. Cells are separated by spaces or commas alike, and a cell in quotes is one value
whatever it holds. A first row no cell of which reads as a number names the columns, and a table whose
every row is one cell wider than that header is read down its side as well — which is how anybody writes
a correlation matrix.

**A setting that names a column maps it to a channel; anything else is set for every mark.** `size: pop`
is the pop column and `size: 4` is the size of all of them, so a mapping and a constant need no separate
syntax. A column may feed several channels at once. What nobody maps, the columns take in order: the
first free column is x and the next is y, which is what makes two columns of numbers a plot with nothing
written at all.

| Group | Keys |
|---|---|
| labs | `title` `subtitle` `caption` `xTitle` `yTitle` `legendTitle` |
| aes | `x` `y` `color`/`colour` `fill` `size` `shape` `alpha` `label` `group` `header` |
| geom | `geom: point\|tile\|bin2d\|hex\|density2d\|corr`, `points` `bins` `jitter` |
| facets | `facet` `facetCols` |
| density | `contour: lines\|bands\|raster` `levels` `bandwidth` `adjust` |
| stat | `fit: none\|lm\|loess` `se` `level` `stats: r r2 n p` `method: pearson\|spearman\|kendall` |
| scales | `xScale`/`yScale: linear\|log\|log10\|log2\|ln\|sqrt\|reverse`, `xLimits` `yLimits` `xBreaks` `yBreaks` `sizeRange` `alphaRange` |
| colour | `palette`, `gradient: viridis\|magma\|plasma\|inferno\|blues\|reds\|greens\|rdbu\|<colours…>`, `midpoint` `fillLimits` `labels` `legend: right\|bottom\|left\|top\|none` |
| panel | `grid: both\|x\|y\|none` `width` `height` `aspect` `flip` |

**`geom: corr` works the matrix out rather than being given one.** The table is the observations, and
every numeric column is correlated with every other by whatever `method:` names, one tile per pair. It is
the only plot whose marks nobody wrote, so a tile is drawn but not typed into — the names down its two
axes are the header cells, which are. A column reads as numeric where more of its cells are numbers than
are not, a pair sharing fewer than three rows says nothing rather than something meaningless, and the
run of colours diverges about nought over −1 to 1 unless `gradient:`, `midpoint:` or `fillLimits:` say
otherwise. Neither axis takes a title from a column, because both axes are the columns.

**`facet:` splits the plot into a panel per value of a column**, laid out `facetCols` across — or about
as wide as tall where nothing says. Every panel is drawn on the **same scales**, which is the whole point
of facets: a panel is there to be read against its neighbours. A fit, a band and the figures `stats:`
asks for are worked out per panel from that panel's own rows. The numbers go round the outside alone —
down the first column of panels and along the bottom row — and each panel carries the value its rows
share over it. One value is no division at all and is drawn as one plot. Like colour, a facet column is
not used up as a place, so it is still free to be x or y.

**What the pipeline works out** ([`Stages/`](../src/Nexaflow.Markdown/Plot/Stages/)) rather than the
parser, said in the block's own nodes ([`PlotNodes`](../src/Nexaflow.Markdown/Plot/PlotNodes.cs)): what the
settings say (`ResolveSettings`), which row is the header and whether the table is long or a matrix
(`ResolveShape`), what each column is called and which one a cell stands in (`ResolveColumns`), what a cell
reads as (`ResolveValues`), which channels each column feeds (`ResolveAesthetics`), the coefficient between
each pair of numeric columns (`ResolveCorrelations`), and what a `stats:` line reports, over every row and
over each facet's own (`ResolveStatistics`). None of it is in the characters of any one line, and every one
of the answers changes as the next line is typed. The builder reads those nodes down the tree into the marks
it draws, and asks what it lays out — how far a channel reaches, what its names are — of the marks of the
panel it is drawing.

**The statistics are neither the parser's nor the builder's to define** — toolkit-free, so they are tested
without a desktop and held against R's own numbers. The ones worked out from the numbers written are
stages; binning, densities and fits are worked out on the panel, so the builder asks for them as it lays
it out:
[`PlotBins`](../src/Nexaflow.Markdown/Plot/PlotBins.cs) (rectangular and hexagonal binning, each point to
its nearest bin), [`PlotDensity`](../src/Nexaflow.Markdown/Plot/PlotDensity.cs) (MASS's `kde2d` with
Silverman's rule, and marching squares for the contours) and
[`PlotFits`](../src/Nexaflow.Markdown/Plot/PlotFits.cs) (least squares with its confidence band, loess,
and Pearson, Spearman and Kendall with r², n and p). `PlotFitsTests` checks them against R's published
values for `mtcars`.

**Drawn out of the Mermaid kit**: marks through `DiagramGlyphs` and `DiagramShapes`, contours and bands
through `DiagramCurve`, axes through `DiagramAxis` and `DiagramSpan`, gridlines through
`DiagramGrid`, colour through `DiagramInk` and `DiagramColours`, and the key through
`DiagramLegend` or `DiagramBar`.

**A channel is a channel, and a place is a place.** Only `x`, `y`, `fill` and `size` use a column up: a
column feeding colour, shape, alpha, label or group is still free to be x, and a column may feed several
channels at once — `colour: region` beside `shape: region` is how a chart tells its groups apart twice
over. What nobody mapped, the free columns take in order.

**What is drawn over the marks is shown by the axes.** A fit's confidence band is part of the answer
rather than decoration over it, so the range opens out to show all of it — unless `yLimits:` wrote the
ends, which are then the ends the reader asked for and the band is held to them. A band takes its own
line's colour and is drawn beneath the marks; the line is drawn over them. A mark shaken off its place by
`jitter:` is held inside the panel, because a mark past the axis stands at a value the axis says is not
there. `flip:` carries each title with its own channel, so `xTitle:` names what `x:` maps wherever it ends
up drawn; `aspect:` holds the panel to a shape and the block takes up only what was drawn, so the key
still sits beside the plot it explains.

**Written in place:** a value drawn on its own tile is the characters it was written with, so a caret
stands in it and typing into the picture edits the block. A number the plot chose — a tick, a
coefficient — is worked out rather than written, and stepping never stops in one. Every mark carries the
row it was drawn from, so a press means that row; a bin, a contour and a fitted line carry nothing,
because nobody typed them. A cell that will not read loses only its own mark and is waved where it
stands, where a setting that will not read stops the block being a plot at all.

---

## Test coverage

Tests live in `Nexaflow.Tests.Visuals`, beside the `Nexaflow.Visuals.*` code they cover.

> The `Nexaflow.Tests.Core/…` paths in the table below are **stale** — the suite moved and the rows
> have not been re-pointed. The files are under
> [`Nexaflow.Tests.Visuals/Markdown/`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown) under the
> same names.

| File | Covers |
|---|---|
| [`Markdown/Export/MarkdownHtmlSpecTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Export/MarkdownHtmlSpecTests.cs) | Every example of CommonMark's specification laid out, walked and written as HTML, compared with the HTML the specification gives; what differs is in a ledger beside it, each under why. (UI category.) |
| [`Markdown/Prose/MarkdownBuilderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Prose/MarkdownBuilderTests.cs) | A document on the layout tree: every document draws and keeps drawing while typed, everything drawn stands for characters that are there, headings, lists, ticks, tables, fences, formulas (display and inline, readable or not), alerts, definition lists, figures, footers, front matter, raw HTML, escapes, citations. (UI category.) |
| [`Markdown/Prose/MarkdownParityTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Prose/MarkdownParityTests.cs) | The corners of CommonMark and its extensions: setext headings, rules, quotes, loose lists, indented code, code spans, reference links wherever their definition is, autolinks bare and bracketed, remote pictures never fetched, emphasis extras, abbreviations, the Important alert, and every pipe- and grid-table edge case. (UI category.) |
| [`Markdown/Prose/MarkdownLinkTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Prose/MarkdownLinkTests.cs) · [`MarkdownAnchorTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/MarkdownAnchorTests.cs) | Where a link goes, in-page anchors resolved by the document and never the host, relative links inert, and the host's say in how a link looks. (UI category.) |
| [`Markdown/DiagramRendererTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/DiagramRendererTests.cs) | Render smoke tests for state, class, requirement and sequence drawn on the shared layout tree; sankey (CSV routing, front-matter config + node colours); ER drawn on the shared layout tree; architecture (grid routing not raw text, groups/icons/cross-group edges/junction); block (grid routing not raw text, nested groups + every shape + block arrows + edges + front-matter padding); front-matter pie routing. (UI category.) |
| [`Unit/Markdown/DiagramParsersTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Core/Unit/Markdown/DiagramParsersTests.cs) | toolkit-free parser tests: the legacy sequence reader a C4 sequence still uses (extensive), flowchart, sankey + `SankeyConfig` (CSV quoting/doubled-quotes/comments, shared nodes, enums + `nodeColors`), architecture + `ArchitectureConfig` (groups/services/icons/membership, nested groups, edge sides + all four arrow forms, cross-group edges, junctions, alignment, custom icon packs); swimlane (direction, top-level subgraph lanes, node shapes, edge styles/labels, cross-lane edges, accessibility lines); block + `BlockConfig` (columns/widths/shapes, every bracket shape, nested groups with own columns, spaces + block arrows incl. combined directions, edges with labels + inline shapes, style/classDef/class incl. forward references, entity/`<br>` labels, header variants); front-matter. |
| [`Visuals/Markdown/MarkdownSampleRenderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Core/Visuals/Markdown/MarkdownSampleRenderTests.cs) | End-to-end: every diagram in the sample dataset parses + renders, plus the `extensions.md` sample (emphasis extras, abbreviations, alert blocks) renders every block. (UI category.) |
| [`Unit/Markdown/MarkdownBlocksTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Core/Unit/Markdown/MarkdownBlocksTests.cs) | **Editor** block model (split/join/compact) — *not* renderer coverage. |
| [`Unit/Markdown/HtmlToMarkdownTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Core/Unit/Markdown/HtmlToMarkdownTests.cs) | **HTML→markdown paste** conversion — *not* renderer coverage. |
| [`Markdown/Qr/QrEncoderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Qr/QrEncoderTests.cs) | The QR encoder: round trips through every version and level via `QrTestDecoder`, non-ASCII, the capacity boundary, and the published capacity / alignment-centre / format-code-word tables. |
| [`Matrix/MatrixParserTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Markdown/Matrix/MatrixParserTests.cs) | The 2D block tree: every block and every prefix of it prints back as written, every leaf is copied from the source, a field's key / colon / value, and a line that is not a field held with its reason. |
| [`Markdown/Qr/QrBlockReaderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Qr/QrBlockReaderTests.cs) | The `qr` block's fields: the exact payload each `type:` builds (escaping included), every setting, and each diagnostic — unknown type, mistyped setting, foreign field, missing field, bad value. |
| [`Markdown/Qr/QrBuilderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Qr/QrBuilderTests.cs) | A `qr` fence drawn by its language with nowhere in it to write, ink covering each dark module once, `cellSize`/`margin` measurement, palette vs. block colours, the finders and timing lines, and every failure — nonsense included — shown as written with its reason. (UI category.) |
| [`Markdown/Barcode/BarcodeEncoderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Barcode/BarcodeEncoderTests.cs) | Every one of the twenty-three formats down to the module: published symbol tables, computed and verified check digits, Code 128 subset switching, and each value a format refuses. |
| [`Markdown/Barcode/BarcodeReferenceImageTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Barcode/BarcodeReferenceImageTests.cs) | Reads externally generated PNGs back to modules and compares. Opt-in via `NEXAFLOW_BARCODE_IMAGES`; inconclusive without it. |
| [`Barcode/BarcodeReadingTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Markdown/Barcode/BarcodeReadingTests.cs) | The `barcode` block as its stage reads it: every setting and its bounds, which line is the value and where it stands, and each structural fault marked on the piece at fault — separately from a value the format cannot carry, which is not one while the block is written in. |
| [`Barcode/BarcodePrintingTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Markdown/Barcode/BarcodePrintingTests.cs) | What is printed with the bars and which of it was typed: Codabar's marks, an EAN-13's check digit, a UPC-E's filled-in ends, an ISBN's caption and add-on, and no character of the value printed as two things. |
| [`Markdown/Barcode/BarcodeLayoutTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Barcode/BarcodeLayoutTests.cs) | The laid symbol: a stop between every typed character and none inside a worked-out digit, the caption of a publication, a refused letter still editable, and the bars standing for nothing. (UI category.) |
| [`Editing/ContentFromABuilderAloneTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Editing/ContentFromABuilderAloneTests.cs) | A tune and a barcode take a caret and are typed into — a barcode's typing landing in its value, where it sits in the fence. (UI category.) |
| [`Markdown/Matrix/DataMatrixEncoderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/DataMatrixEncoderTests.cs) | The Data Matrix encoder: the standard's worked example as a golden vector, placement invariants over all thirty sizes, both encodations and every C40 ending, ECI, GS1, Macro 06, multi-block interleaving, shapes and forced sizes. |
| [`Markdown/Matrix/DataMatrixBlockReaderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/DataMatrixBlockReaderTests.cs) | The `datamatrix` block's fields: the shared types, the exact wire form `gs1`, `ppn`, `ntin` and `mailmark` write (check digits included), `shape:` / `size:`, and each diagnostic. |
| [`Markdown/Matrix/DataMatrixBuilderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/DataMatrixBuilderTests.cs) | Dispatch, a rectangular symbol measuring to its own width and height, a finder and clock on every region, ink covering each dark module once across several regions, a bad block still drawing a code, and the picture rasterised and read back through the test decoder. (UI category.) |
| [`Markdown/Matrix/Pdf417EncoderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/Pdf417EncoderTests.cs) | The PDF417 encoder: all 2,787 table entries checked against the standard's structural rules, another generator's codewords as a golden vector, text/numeric/byte compaction round-trips, every error-correction level, shapes and truncation. |
| [`Markdown/Matrix/Pdf417BuilderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/Pdf417BuilderTests.cs) | The `pdf417` block's fields and its layout: dispatch, the shape settings, rows drawn taller than they are wide, the start / row indicator / codeword / stop columns of a full and a truncated symbol, a bad block still drawing a code, and the picture read back. (UI category.) |
| [`Markdown/Matrix/Pdf417ReferenceImageTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/Pdf417ReferenceImageTests.cs) | Decodes PDF417 symbols made by other generators. Opt-in via `NEXAFLOW_BARCODE_IMAGES`; this is what proves the ingested table. |
| [`Markdown/Matrix/AztecEncoderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/AztecEncoderTests.cs) | The Aztec encoder: both published size and codeword-count tables, the data cells of every one of the 36 symbol sizes covering their capacity exactly once, bit stuffing, the choice of family and layer count, forced sizes, error-correction levels, GS1 and ECI, and round trips through the test decoder. |
| [`Markdown/Matrix/AztecBuilderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/AztecBuilderTests.cs) | The `aztec` block's fields and its layout: dispatch, `format` / `layers` / `ecc` / `eci`, the GS1 wire form, the bullseye, mode message and reference grid, a bad block still drawing a code, and the picture read back. (UI category.) |
| [`Markdown/Matrix/AztecReferenceImageTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Matrix/AztecReferenceImageTests.cs) | Decodes Aztec symbols made by other generators **and** asserts our encoder reproduces them module for module. Opt-in via `NEXAFLOW_BARCODE_IMAGES`; this is the only check that can catch a self-consistent but unreadable layout. |
| [`Chemistry/SmilesParserTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Markdown/Chemistry/SmilesParserTests.cs) | The `smiles` tree: every construct and every prefix of it reads back, the parser only copies, a molecule to the character, bracket atoms as their parts, and what will not read held with its reason. |
| [`Chemistry/SmilesPipelineTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Markdown/Chemistry/SmilesPipelineTests.cs) | The stages, through the molecule's nodes: the source left alone, hydrogens as RDKit counts them, ring closures as bonds, Kekulé structures (and biphenyl's link left single), and each impossibility said where it was written. |
| [`Chemistry/StructureLayoutTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Markdown/Chemistry/StructureLayoutTests.cs) | The 2D layout the stages hang on a molecule: unit bonds, no overlaps, zig-zag chains, regular rings, straight triple bonds, cis and trans as written, mirror-image wedges, cages drawn as solids (and bicycles that read flat left flat), and determinism. |
| [`Chemistry/SmilesCorpusTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Markdown/Chemistry/SmilesCorpusTests.cs) | 5,481 real molecules against RDKit: round trip, refusals, hydrogens, and overlaps. Opt-in via `NEXAFLOW_SMILES_CORPUS` (default `D:\Datasets\smiles`, made by the `make_reference.py` beside it). |
| [`Markdown/Chemistry/SmilesBuilderTests.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Visuals/Markdown/Chemistry/SmilesBuilderTests.cs) | The `smiles` drawing: dispatch, atoms and written bonds carrying their parts, captions, wrapping, element colours, a cage's rear bond broken where it passes behind, and trouble — on the offending atom, or an entry with no atom — shown as written with its reason. (UI category.) |

Sample fixtures (driving `MarkdownSampleRenderTests`) live in
[`Nexaflow.Tests.Fixtures/MarkdownSamples.cs`](../src/Nexaflow.Tests/Nexaflow.Tests.Fixtures/MarkdownSamples.cs):
the `mermaid-*` diagram docs (pie, flowchart, quadrant, sequence, gantt, git graph, mindmap, state, class,
requirement, kanban, xychart, radar, ishikawa, sankey, er, venn, architecture, swimlane, cynefin, timeline, journey, block, C4),
`packet.md`, `treemap.md`, `treeview.md`, and `extensions.md` (YAML front matter, emphasis extras, abbreviations, alert blocks).

**Where coverage is thin:**


- **`nomnoml`** is read and drawn by its own tests (`NomnomlParserTests`, `NomnomlBuilderTests`) and has a sample
  fixture, but none of the classifier shapes beyond a class box are drawn — see [nomnoml](#nomnoml--sub-support).
- The base CommonMark renderer, the enabled extensions, and the Mermaid parser family are
  all well covered.

---

## Known limitations / gaps worth flagging

Each of these is now a node, so it appears in `$nfi query --status should` rather than only here — a
limitation nothing tracks is indistinguishable from a limitation nobody wants fixed.

| Gap | Node | Why it is still open |
|---|---|---|

| **No remote images** — local files only; remote URLs degrade to alt text | `md-remote-images` | Needs a cache, a size cap and a failure state, and would be the first picture fetched from the network — policy as much as feature. Pages read their pictures through one reader (`DocumentPictures`), so it is one place to change |
| **Raw HTML is not rendered** — inline HTML dropped, HTML blocks shown as source | `md-raw-html` | CommonMark passes HTML through; deciding how much of it a page should honour is the real question |
| **Emoji draw in one colour** | `emoji-and-smilies` | The font fallback draws a glyph's outline, not its colour layers; colour needs COLR/CPAL glyphs drawn in their colours, for every surface that sets text |


- **Every Mermaid family now renders** — nothing falls back to raw source.
- **A code fence colours itself** once a grammar has read it, and draws in one colour until then — the
  reading never blocks a lay. **A task box is a real box**: clicking it rewrites `[ ]` / `[x]` in the source.

If any of the extensions not read are wanted, the change is a rule in the reading — a block rule in
`MarkdownBlockRules`, or a token in `MarkdownTokenizer` matched in `MarkdownDelimiters` — with the extension's
specification among `MarkdownSpecs`, so the corpus reads its examples and the HTML writer is held to their HTML, **plus**
a case in `MarkdownBuilder`, in `LayoutExport` and in the writers (and, ideally, a sample + test in
`MarkdownSampleRenderTests`).
