# Diagrams written in Mermaid's syntax

Mermaid is a third party's bundle of diagram syntaxes, and a `mermaid` fence is its way of saying which one a block is
written in. Nexaflow reads those syntaxes so that what is written for Mermaid reads here too; it does not structure itself
the way Mermaid does. **Every diagram is a language of its own** in the language table, read and drawn like every other
language the Markdown renderer draws ([markdown-ast.md](markdown-ast.md)): **parser → stages → builder**, the language
offering each and the engine running them. A `mermaid` fence is a language that reads only the header, and hands the
block whole to whichever language written in Mermaid's syntax reads the word it starts with (`MermaidFenceParser`).

The parser reads the block — what every statement says, and where a statement ends, which is not always where a line
does. The stages the language offers write into the tree everything the lines mean — what goes together, what the front
matter asks with its defaults filled in, the current date, what is shown while somebody is writing — so the builder is
handed the answers. The builder lays the tree out, mostly a `switch` from a node to what is drawn for it, emitting pieces
of the layout tree each standing for the part of the source it was drawn from — which is what makes a diagram selectable,
pressable and written in where it is drawn.

**What these diagrams share is code they call — the kit — never a controller they are handed to.** `MermaidParser`'s
pieces for the frame every block in this syntax shares, `MermaidLine` for reading a statement, the shared stages
(`WithConfig`, `WithHoles`, …) and the pieces every drawing is made of are decided once, and each language calls what it
needs. Every diagram is a language entry of its own: its parser (`<Type>Parser`) reads its block, and its entry
(`Shipped.<Type>`) offers its stages, names its builder (`ContentLayouts.<Type>`) and its edit handler. Nothing registers
a diagram by its type: a `mermaid` fence hands its block to whichever of the languages written in Mermaid's syntax reads
the word its header starts with (`MermaidFenceParser`), and the shared `MermaidParser` reads no more of a block than the
frame every one shares.

No diagram has a model type. What the lines mean together is its stages' to say, in the tree; what is drawn for them is its
builder's, reading the tree in the order it is written.

Every diagram is built from **the kit**: the pieces every diagram shares, decided once. Sankey and Venn are the
references for a diagram as a language of its own — its parser over the kit's pieces, its stages offered by its language
entry; Venn the one with stages of its own. Pie, Venn
and radar are the references for the rest — pie the smallest whole diagram, Venn one with stages, names, styles and a layout of its own, radar one whose
lines list items with values and whose options share a line, xychart one with axes, ranges and series in brackets.

## What a diagram is made of

| File | What it is | Pie / Venn |
|---|---|---|
| `src/Nexaflow.Markdown/Mermaid/<Type>/<Type>Parser.cs` | The diagram's reading, both ways (`ITranspile`). `Parse` drives the read: the frame every block in Mermaid's syntax shares through `MermaidParser`'s pieces (`Fences`, `FrontMatter`, `Row`, `Line`, `StatementLine`, `Directive`, `Accessibility`, `SpacedDescription`), its own header, every statement read through `MermaidLine`, ending where the diagram says a statement ends. `Holds` says where a hole stands, and `Rewrite` spells what is written into the diagram | `SankeyParser`, `VennParser`, `QuadrantParser`, `TimelineParser`, `PieParser`, `RadarParser`, `XyParser`, `IshikawaParser`, `ClassParser`, `ArchitectureParser`, `C4Parser`, `C4SequenceParser`, `SequenceParser`, `JourneyParser`, `CynefinParser`, `MindmapParser`, `KanbanParser`, `FlowchartParser`, `SwimlaneParser`, `ErParser`, `BlockParser`, `StateParser`, `RequirementParser`, `GanttParser`, `GitParser` |

| `src/Nexaflow.Markdown/Engine/Mermaid/<Type>/<Type>Edits.cs` | The diagram's own `IOnEdit`, named by its language entry: what a key means in it — what typing a character a place cannot hold is written as (`Escaping`, through `DiagramWriting.Typed`); where the diagram has decided it, what Enter, Shift+Enter, Tab, Delete, Insert and a drop mean, and what its ribbon offers (`Offers`) and a choice on it writes, down the front matter's nodes; every other key left to do what it does anywhere | `PieEdits`, `VennEdits`, `RadarEdits` |
| `…/<Type>/<Type>Kinds.cs` | The kinds of the diagram's own lines, and their roles. The shapes lines are made of — names, labels, numbers, styles — are `MermaidKinds`' | `PieKinds`, `VennKinds`, `RadarKinds` |
| `…/<Type>/Stages/*.cs` | `IAstStage`s: what lines mean together that the order they are written in does not already say, worked out and said in the diagram's own nodes — `PieSliceNode` — or, where it is only a word, hung underneath as a fact, as a message's `autonumber` number is; and what is wrong that only the whole block shows. The front matter goes on the block through `WithConfig` | `ResolveSlices`, `ResolveShares`; `GroupRegions`, `ResolveRegions`; `ResolveCurves`, `ResolveOptions` |
| `…/<Type>/<Type>Config.cs` | The front matter's options, from `MermaidConfig.Diagram(name)`, `Theme`, `DiagramTheme(name)` and `Shared` | `PieConfig`, `VennConfig`, `RadarConfig` |
| `…/<Type>/<Type>Nodes.cs` | What the stages say lines mean where it is more than a word, as the diagram's own nodes — internal, and printing as what was written. A diagram with nothing of the kind to say has none | `PieNodes`, `RadarNodes`, `GanttNodes` |
| `src/Nexaflow.Markdown/Layout/Mermaid/<Type>/<Type>Builder.cs` | A `ContentBuilder` made from the kit: `Build` lays the tree out at the origin, reading the lines in the order they are written and what its stages wrote, with the front matter from `DiagramConfig.Of` — see [The builders](#the-builders) | `PieBuilder`, `SankeyBuilder`, `RadarBuilder` |
| `src/Nexaflow.Markdown/Mermaid/<Type>/<Type>Piece.cs` | The names of the pieces the diagram lays, shared by its builder and its tests | `PiePiece`, `SankeyPiece`, `RadarPiece` |
| `Shipped.<Type>` (`src/Nexaflow.Markdown/Engine/Languages/Languages.cs`) | The diagram's language entry: the words it reads (`Reads`), its parser, the stages it offers the engine, its builder (`ContentLayouts.<Type>`), its edit handler, its write half and its bindings. It is in the language table (`ContentLanguages`) and among the languages a `mermaid` fence may hold (`Shipped.WrittenInMermaid`). | `Shipped.Sankey`, `Shipped.Venn`, `Shipped.Packet` |

**A language of its own is read as one, and its diagrams share it.** C4 is not a Mermaid dialect — it is C4-PlantUML's
macro set, one shape throughout, which Mermaid has borrowed a slice of. So the language is read once, apart from any one
diagram: `C4Parser` says only what a line *is*, and one stage, `ResolveMacros`, says what each macro means — its card, its
ends and its number, its box, what each argument is to what is drawn — with `C4Macro`, `C4Elements`, `C4Said` and
`C4Counter` saying what a macro says, what its name makes it, what the whole block is switched to show, and how the
numbering counts. A diagram of C4's is then only the drawing of a picture — `C4Builder` a graph,
`C4SequenceBuilder` a timeline — and the two cannot disagree about what `ContainerDb(…, $tags="x")` means, because neither of them decides it.

**A type written in another language may still be the same diagram.** A C4 sequence is a sequence diagram said in
C4-PlantUML's words, so `C4SequenceParser` reads its own block, claims the macros with `C4Parser`'s pieces and reads every
other line with `SequenceParser`'s, its stages
are a sequence diagram's with C4's added, and `C4SequenceBuilder` draws with the sequence diagram's own drawing
(`SequenceDrawing`), handing it a dialect of its own (`C4Dialect`) whose reader takes the macro lines onto the very
same timeline — giving them first refusal on each line, and leaving the rest to the sequence diagram's reader. One picture,
one drawing, two ways of writing it.

**A type Mermaid reads as another calls that one's reading and its drawing.** A swimlane is a flowchart laid out in lanes, and Mermaid
reads the two with one parser and draws them with one renderer; so `SwimlaneParser` runs its own read and reads each line with the
flowchart's pieces (`FlowchartParser.Heading`, `Ended` and `Statement`), `Shipped.Swimlane` offers the flowchart's stages,
`SwimlaneBuilder` draws with the flowchart's own drawing (`FlowchartDrawing`) and says only that its outermost subgraphs are
lanes, and only what the lanes themselves ask for is its own (`SwimlaneConfig`, which its entry hangs on a swimlane's block with
the chart's own inside it). Its tests are its own — the parser contract over `swimlane-beta` blocks, and a builder's over what it
draws.

**A type Mermaid draws may be a language of its own here.** A packet is nothing but its fields, and its label is a string as
Mermaid's newer grammars write one — in either quote, a backslash keeping what follows, running across a line ending — so it
is read by a parser of its own (`PacketParser`), reusing `MermaidParser`'s pieces for the frame every block shares, worked
over by the stages its language entry offers the engine (`Shipped.Packet`), and drawn by `PacketBuilder` from the kit's
sheet, words and ink. A `mermaid` block headed `packet` is
handed to it as to any language written in Mermaid's syntax that reads the word its header starts with. A treemap and a tree view are the same:
each its own parser driving the read (`TreemapParser`, `TreeViewParser`) with the shared pieces under it, the stages its
language entry offers, and its own builder (`TreemapBuilder`, `TreeViewBuilder`). Each takes bindings as every diagram does.
An event model reads Mermaid's syntax too, and a `mermaid` fence hands it over the same way, but it uses none of this kit:
its parser, stage, builder and edit handler (`EventModelingParser`, `ResolveTimeline`, `EventModelingBuilder`,
`EventModelingEdits`) are built on the engine's contracts alone, in folders of their own.

The sheet (`DiagramSheet`) draws everything round the diagram: the title (a `title` line, a header's title, or the
front matter's), what could not be read set beneath it, and the card. The element the block is shown and written in is the
host's — read-only where the host takes no edits (`MarkdownSurface.IsReadOnly`, which a viewer leaves set and an editor
clears), leaving a diagram there looked at, selected and followed where it leads.
Every diagram is a language of its own, answering to the words its header is written with. A `mermaid` block is the
language that only reads the header: it holds the whole block as written in the diagram's language
(`MermaidFenceParser`), and draws nothing of its own (`MermaidFenceBuilder`) — so a `mermaid` block and a block fenced
with the diagram's own word are the same diagram. A header naming no diagram is that parser's parse error, and the
block is shown as written with a wave under the word and the reason beneath.

## The kit

The kit's files sit directly in `src/Nexaflow.Markdown/Mermaid/`, for reading, and `src/Nexaflow.Markdown/Layout/Mermaid/`,
for drawing; a diagram's own code sits in a folder of its own under each, and its edit handler in one under
`src/Nexaflow.Markdown/Engine/Mermaid/`.

### Reading

| To | Use |
|---|---|
| read a statement written across several lines — a note written until its `end note`, the members between a class's braces | the diagram's own parser, from the line opening it to the line ending it, each line between read on its own and the whole made one line of the tree — as `StateParser` reads a note and `ClassParser` a class's members |
| end a statement where the diagram's own lexer ends one — at a `;`, past a closed string, before a keyword starting the next — so several may stand on one row | `MermaidParser.StatementLine(source, start, from, said, end, lines)`: the line ends mid-row where more is written after the statement, and the next is read from there; `MermaidParser.Directive` reads on past a `}%%` the same way, so a header after a directive on its row is still the header |
| read a line: its keyword, words, space and tokens, and a `%%` comment closing it | `MermaidLine.Of`, `Keyword`, `Word`, `Token`, `Space`; `Spaced`, `Past`, `Sees`, `Next` to look ahead — `Keyword` and `Word` take what carries a word on, for one punctuation may close (`complex-->clear`); `ExactKeyword` where the diagram's lexer matches its words case and all, so `End` is a name and only `end` a keyword; `HashComment` where a `#` opens a comment too, and `EntityLength` to tell one from an entity code (`#59;`) |
| read a title | `MermaidLine.Title` — every builder sets it over the diagram |
| read a name, bare or in quotes, or names with a separator between — each item more than its name where `item` says, a name still to write before `ends` | `Name`, `Names` — `Name(role, ends)` where a rule of the diagram's own says where a bare name stops |
| read a label in brackets — `[…]`, `(…)`, `{{…}}` — quoted or bare | `Label(open, close, role, quotesInWords)` — `quotesInWords` where a quote may stand in a bare label's words, as a mindmap's may, a label opening with one being a string only where a quote closes it hard against its bracket |
| read a number after a separator, still to come or written — to the end, `until` a character or a `stop` token ends it | `Room`, then `Amount` with `MermaidNumber.Positive` or `Where` — or with an `end` where the diagram has said where the number stops |
| read what an option is set to — a word from a few, `true` or `false` | `Setting` |
| read or write a date in a day.js format, a length of time, or a date in a d3 axis format | `MermaidDate.Read`/`Write`, `MermaidDuration.Read`/`After`, `MermaidTimeFormat.Write` |
| say what is wrong with a piece as a whole — braces never closed | `Close(kind, role, trouble)` |
| read `key: value` properties — a style's, metadata closed by a brace, or options written one after another with only space between them | `Properties(known, ends, what, spaced)`, and `MermaidStyle.With` in the model |
| read words to where they end — the rest of the line, `until` a character or a `stop` token | `Words` |
| hold the line, or the rest of it, as written with the reason | `Shown`, `Held` |
| try one reading and go back | `Save`, `Restore`, `Since`; `Undo` to go back and say why, which is what a reading that did not work out returns |
| end a line: the semicolon and the space one may end with, and what is wrong where anything else is written there | `MermaidLine.Closed` |
| read the tree the builder draws from | `Reading.Root` — the engine parsed it and ran its stages before the builder was made |
| read the tree back in a stage or a builder | `MermaidParts`: `Stated`, `Indented`, `Fact`, `Inner`, `Hole`, `Words`, `Named`, `SaidNames`, `Number` |
| hang what the front matter asks for on the block, for a diagram with nothing else to say of it | `WithConfig<TConfig>` in `Stages`, and `DiagramConfig.Of(Reading, default)` in the builder |
| say where a line that goes into the group opened above it has none above it — a timeline's events before any period, a Cynefin diagram's items before any domain | `MermaidGrouping.Unopened`; which group each other line is in is the order the builder reads them in |
| say what each line is inside where groups nest and close with a word of their own — a block diagram's composites, a flowchart's subgraphs, a C4 diagram's boundaries | `MermaidNesting.Nest`, which gathers each group with the lines written in it into a `MermaidKinds.Group`, so the builder reads what is inside what by walking down the tree — several opening kinds where one word closes them all, as a sequence diagram's `box` and its frames both end with `end`, and several closing kinds where a block is written in two languages at once, as a C4 sequence's `}` closes a boundary where its `end` closes a frame; a name that names a group rather than anything drawn in one — an ER relationship or a flowchart link joining a subgraph, a transition reaching a composite state — says which as a `GroupReferenceNode`, the groups counted in the order they are opened |
| tell a colour written where a line may start with one from the start of what follows it — `box Aqua Group` | `MermaidColour.At`, which reads a name CSS knows, a `#` and its digits, or a colour written as its parts |
| end an outline diagram's statement as Mermaid's mindmap and kanban lexers do — a bare title running across line endings to its own closing bracket, a `%%` in a title or a bare id being part of it | `MermaidOutline.OpenedAt`, `Runs` and `CommentAt` |
| read a node as an id and a label in the brackets that say its shape | `MermaidOutline.Node` with `MermaidShapes.Brackets` — `spaced: false` where a diagram writes several nodes to a line, `ends` where a rule of the diagram's own says where the id stops — then `MermaidShapes.Of` for the shape that was written, or `MermaidShapes.Named` for one `@{ shape: … }` names |
| read a link between two nodes, and what its characters draw | `MermaidLinks.Ending` to tell whether a link is the last thing on a row, which joins the next row's node where a diagram's lexer takes the space after a link; `MermaidLinks.At` — whether one is written there at all, and whether it is the whole of one or the opening of a labelled one — then `MermaidLinks.Of` for its heads, its line and how many ranks it reaches |
| read the `classDef`, `class` and `style` lines, and work out what everything is styled with | `MermaidStyling`, given the diagram's own roles: `Defined`, `Applied`, `Styled`; from a stage, `Style` for what each thing is drawn with — `making` naming the lines whose names make what they name where nothing else writes it, as a flowchart's `style` line does — hung on the name first writing it as a `StyledNode` the builder reads with `DiagramText.StyleOf` — keyed by what something stands for, through `idOf`, where that is not the name written, as a state diagram's `[*]` is the dot its scope starts or stops at (a diagram still with a model: `Styles` there) |
| draw only part of a graph-shaped diagram, as a `config: nexaflow:` block asks | the builder hands its folding (`DiagramFolding`) its nodes and links with `Fold` (`DiagramChart`) before placing anything, then asks `Draws`, and draws chips with `Chipped` and leftovers with `Spilled` |
| read words to where a rule of the diagram's own says they end, rather than to a character | `MermaidLine.Words(role, end)` |
| lay a style over the classes something is given | `MermaidStyle.Over` |
| read the front matter | `MermaidConfig.Diagram`, `Theme`, `DiagramTheme`, `Swatches` (from `first`), `Size`, `Number`, `Flag`, `List` (in brackets, or the lines under the key) |
| escape what is typed where it cannot go as it is | `MermaidWriting.Escape` — quotes, bare names, labels in brackets; `MermaidWriting.Only` where a name cannot be quoted at all and what it cannot hold is dropped |
| read a value in quotes that may hold a quote of its own, written twice | `MermaidLine.Quoted` with `doubled` — a CSV field |
| read what a value in quotes says, entity codes and all — Mermaid's `#quot;` and HTML's `&nbsp;` | `MermaidText.Bare`, `Decode` |

### Drawing

| To | Use |
|---|---|
| set words: written (typed into), worked out (pressed), or a hole | `Written` / `Worked` on the builder's words (`DiagramText`) → `DiagramWords`, placed with `Set` |
| colour anything | `Ink` (`DiagramInk`): `Written`, `Series`, `Over`, `Faded` — a colour nobody wrote is the theme's |
| colour what a diagram of things joined by lines draws, where nothing is written for it | `Ink.Node` and `NodeEdge` for the things joined, `Link` for the lines, `Note` and `NoteEdge` for a note, `Group`, `GroupEdge` and `Band` for a box holding others, `Quiet` and `QuietEdge` for a shape that only points the way, `Ink.Ruled` for the rules dividing a box into bands. Every one of a kind is drawn alike — a subgraph is never told apart from the next by its colour — so a diagram reads the same whichever of them it is |
| draw a legend | `DiagramLegend` of `DiagramKey` rows; `Square` for its swatches' size |
| draw a closed shape through points, straight or rounded as Mermaid rounds it | `DiagramCurve.Closed` |
| draw an open curve between two points, bowed through a third | `DiagramCurve.Bowed` |
| set the title in the front matter's colour and size | hand `Sheet.Laid` its `titleInk` and `titleSize` |
| draw a node in the shape Mermaid's brackets or `@{ shape: … }` say | `DiagramShapes.For` — the drawn shape a `MermaidShape` comes to; `DiagramShapes.Worded` says whether it holds its words, Mermaid's markers being drawn without them at a size of their own |
| say what a piece stands in where other pieces are drawn over it | `build.Occupies` of its shape less `DiagramShapes.United` of theirs — a group of them would stand wrong, a line's band being wound the other way round from a rectangle |
| write what is said on a connector over the middle of it | `DiagramConnector.Room` for the room it takes, worked out before anything is drawn so what is under it does not stand there, then `DiagramConnector.Says` to draw it on a patch of the card's colour |
| draw a node: a shape with words in it | `DiagramShapes.Draw` — its words in the middle, or several placed where the diagram puts them, less what else is drawn over it; `Around` sizes a shape for its words, `Edge` is where a line meets it, `Clear` is where a shape of your own stands with words over it |
| set a box's name in a band of its own across the top of it — a subgraph, a namespace, a composite | `DiagramShapes.Draw` with `band`: the band runs down past the words placed at the top by as much air again as is over them, with a rule under it in the outline's ink |
| set words that wrap to a width, breaking where a `<br>` or a `\n` says to, each line typed into as the characters it holds | `Words.Wrapped` — a line to each break, standing for the pieces between (`PartRun`), and a line wider than the width broken by the type engine into lines set in the middle of one another, one run a press still lands in letter by letter (`LayoutWords.IndexAt`). `Words.Written` sets a break as the lines it makes, pressed rather than typed into |
| fit the room the block is given — reshape to it first, and draw smaller only what is still too wide | `Sheet.Space` is the room. Reshape by the diagram's own means: `DiagramLayers.Lay` with `room` wraps the parts nothing joins onto further rows; `Sheet.LaidNarrower` lays the diagram again at a narrower measure — how wide its words are set — until it fits or can go no narrower; a row of things runs on in rows under it. Then hand what it came to to `Sheet.Reduced`, which draws it smaller as a whole, about its top left and never larger, as the layout paints, presses and caret it (`LayoutPaint.Scale`). Only the diagram knows how far it can reshape, so only the diagram asks — the layout never decides, and the reader's zoom is not touched. Its test turns on `FitsTheRoom` once it does |
| lay a tree out tidily — children beside their parent, the root's either side | `DiagramTree.Lay` |
| lay nodes joined by lines out in ranks — a flowchart, a state chart | `DiagramLayers.Lay` of `DiagramCell`s and `DiagramJoin`s: ranks by how far the links reach, an order that keeps few lines crossing (sweeps by the average and the middle of what each place joins, neighbours swapped where that takes a crossing away, the fewest crossings found kept), each place set across its rank by `DiagramAlignment` — Brandes and Köpf's, so a long line runs straight and a run of cells beside it still stands in a line — boxes laid out in their own space and run their own way — set across a rank by the middle of what a box holds rather than the middle of the box, so a heading does not push what is inside it off the line its neighbours keep to, and grown once the lines are known, because where a line runs is settled after the boxes are sized and a line leaving a diamond by its point reaches well outside the cells it joins — and a route for every line — turning in the air between two ranks rather than between the middles of what it joins, running alongside a rank it passes rather than across what is in it, and bowed aside from any other line joining the same pair |
| lay the same out in lanes — a swimlane | `DiagramLanes` of `DiagramLane`s, given to `DiagramLayers.Lay`: each cell keeps to the band its `DiagramCell.Lane` names, a lane's cells come one to a rank, and a link handed between two lanes goes across rather than on. A lane is not a cell — it is the band its cells are laid out in, and comes back its `Bounds` and the `Strip` at the near end where its name goes |
| set a shape's words turned — a lane's name read up its band | `DiagramShapes.Draw` with `degrees`, which stands the words in the room the turn leaves them |
| draw a link written one of Mermaid's ways | `DiagramConnector.Headed` for what each end draws, `DiagramConnector.Stroked` for its line, `DiagramInk.Dashes` for a `stroke-dasharray`. Curved, the line passes through its route with each handle held to its own run and the runs at either end straight, so a corner is filleted and the line goes into a head along the head's own axis |
| gather what a diagram reaches and move it inside the box it takes | `DiagramRoom` — `Reach`, then `At` and `Size`; `DiagramRoom.Round` for a diagram of cells joined by lines, which reaches the layout, every cell and every line with what is written over it |
| draw a card — a person, a cylinder, a queue or a box, with room left for what is written in it | `DiagramCard`: `Outline` and `Inside` answered together so they agree, `Deeper` and `Wider` for what the outline takes beyond the words, and `Above` for how much of that is over them, which is what lets a row of cards line up on their boxes rather than on the tops of their outlines |
| grade what a diagram draws by what each thing is — C4's abstraction levels | `DiagramTone` of a bank of inks: `Band` for one of them, `Card` for the fill, outline and legible ink a card is painted with, and `Shaded` for making a bank from the theme's accent. Which bank is the diagram's — `C4Grading` is C4's |
| draw the frame UML puts round a run of a diagram — a sequence diagram's `alt` and `loop` | `DiagramFrame`: `Tabbed` for how big the tab in its corner has to be, `Tab` for the tab itself with its far corner cut away, `Word` and `Beside` for what goes in it and along from it, and `Round` for what the frame stands in — its border and its tab, leaving what is drawn inside it its own |
| draw a box of compartments — a class, a requirement, an entity | `DiagramBox.Measure` of `DiagramCompartment`s of `DiagramRow`s: how deep each band is, how wide the box has to be, where each row's columns go (`Placed`) and where the rules between the bands run (`Rules`). A band's rows are set across the middle of it or from the left, and its columns line up down the band or follow one another along each row |
| set the lines of a wrapped label, against a side | `DiagramWords.Stack`, `Placed` for a shape's own words, `Taken` for how much room they take |
| set words that may hold an entity code or a binding — drawn as what it says, and so pressed rather than typed into | `Words.Wrapped` and `Words.Written`: what each piece of the words is — its own characters, a code, a break, a binding — was found by `WithWordPieces` when the block was read and is held on the diagram (`MermaidWords`), so the builder sets the pieces and never looks at the characters |
| put a band over each run of things sharing a group | `DiagramBand.Runs` |
| set words turned — an axis title read up the page | `DiagramWords.Set(…, degrees)`; a press, a caret and a wash come back through the turn (`LayoutPiece.Turned`) |
| read how far a line is indented, for a diagram nested by indentation | `MermaidParts.Indent` |
| read a diagram written as an outline of nodes — an id, a title in brackets, `::icon(…)` and `:::class` | `MermaidOutline.Node`, `Decoration`, `Escaping`, `Opening` |
| name an icon, however the diagram writes one | read it as a `MermaidKinds.Icon` round what was written — `MermaidOutline.Decoration` does for `::icon(…)`, and `Properties` for an `icon:` key; the pipeline's `WithIcons` says which icon it is — a shipped pack's, a Fluent UI icon or an emoji (`MermaidIcons`, a `RenderedIconNode` holding its `IconRef`; `new WithIcons(defaultPack)` where the diagram names a pack a bare name is in) — and the builder draws it with `Words.Iconed`, saying itself what is drawn where the app has no such icon |
| nest an outline's lines by their indentation — each under the nearest line indented less | `MermaidOutline.Nested` |
| gather an outline nested by how deep each line stands, any number of items at the top — a treemap's sections, a tree view's folders — so an item in the tree is the item with everything under it | `MermaidOutline.Gather` from a stage, given how deep each line stands (its indentation, or where a box drawing's branch is) and the kind each item is gathered as; a line that is no item goes with the item after it. The stage then puts a node of the diagram's own in each item's place (`ResolveItems`, `ResolveNodes`) |
| draw an edge, a message, a relation | `DiagramConnector.Draw` with a `DiagramStroke` (`Dashed`, `Dotted`) and `DiagramHead`s — including the half heads a sequence diagram draws on the side its characters put them (`HalfTop`, `HalfBottom`, `StickTop`, `StickBottom`); `Middle` places its words, `Band` is what a shape under it leaves out of its own, `Trimmed` brings a join's ends in from the middles of the cells to their edges, and `Covered` is what a set of lines leaves no room under |
| draw an axis and number it | `DiagramAxis.Draw` and `Room` with `DiagramTick`s — `line` and `tick` length as the config asks; `DiagramScale` for round-number ticks, `DiagramTime` for dates on round boundaries or every so many of a unit |
| round a panel between two axes — the room their numbers and titles take, the panel left inside it, the titles along it | `DiagramPanel.Room` for the axes' own room and `DiagramEdges` added for a key, a title band or a caption; `Round` for the panel, held to an `aspect` and shrunk to what was drawn; `Titles` for the turned upright title and the flat one under its numbers |
| draw gridlines across a panel | `DiagramGrid.Draw`, or `DiagramGrid.Lines` into a shape of your own where a diagram draws more than one set of them |
| say what a press on a piece means | `build.Acts` of a `LayoutActions` — a verb and its argument (`LayoutAsk`), never a delegate: a press that means something means that rather than a place for the caret. `build.Links(href)` is the shorthand for the commonest verb. Held in a table beside the pieces rather than a slot on each, since almost nothing drawn answers to a press; dispatched by the surface (`NexaTextSurface`), which follows a link itself and hands `expand`, `collapse` and `select` to the engine (`ContentEngine`) for the diagram pressed in |
| offer a reader a choice of what something is drawn as | a `MiniRibbonChoice` from `Ribbon` on the diagram's `IContentLanguage`: a `MiniRibbonOption` for each, `Current` naming the one the content says now — `Shape` where an option is drawn as what it would make, `Shade` where the option is itself a colour — and the callback choosing one runs, given the edit as the content stands. `DiagramRibbon` draws it: a few side by side, and a bank of colours or more than a row holds dropped down from one button — `FlowchartEdits.Shapes` and `Colours` for a node's shape and fill, `PieEdits.Ribbon` for a pie's legend, hole and stroke |
| draw an option as the shape it would make | at the size the shape is drawn in a chart, shrunk to the button — `DiagramShapes.Around` for the proportions it takes round a word, since what a shape is made of is measured in characters and a shape built into a box of sixteen is all corner radius; a shape `Around` gives a size of its own kept in proportion to an ordinary node, so a junction is a dot beside a circle; and `DiagramShapes.DrawnSolid` filled in rather than outlined, a solid mark being told from a hollow one the same size by nothing else. A shape that is no shape — a flowchart's `text` — is drawn as letters. `FlowchartChoiceTests` rasterises all of them and refuses two that come out the same picture |
| reach something the diagram draws but writes nowhere as words — a node's shape, its fill | only the ribbon: nothing drawn stands for those characters, so no caret lands in them and no key reaches them. Write them where the source already says them, which for a thing said more than once is wherever it is said **last** — a flowchart's shape is the brackets round its label, or the `shape:` of an `id@{ … }` line after them, and a line of its own goes in after them all where nothing said it |
| hang a node off one with too many children, offering the rest | `Spilled` on the folding for the cells and lines, added to what `DiagramLayers.Lay` is given, then `Draw` after the nodes. Layout only: it stands for no part of the source, and its press is the same `expand` verb a chip declares |
| say what a run of words says — entity codes read back, a binding replaced by what it stands for | `Words.Written`/`Shown`, which ask the tree: the grammar handed the run to `ContentWords` when it read it, so each `{{…}}` is a part of its own and a builder never looks at a character to find one. What a binding stands for is hung under it by the `WithBindings` stage before the builder sees the tree |
| draw lines the host supplies — a binding on a line of its own | nothing: `MermaidParser.Bind` reads what it comes to into the block as lines of its own (`Roles.Supplied`) before any stage runs, so a parser, its stages and its builder read them as they read the rest and never learn a line was supplied. The engine keeps them read-only and picks them out whole |
| draw another language inside a label — a tune on a node, a formula on a class | `Words.Inset` for the label, which is a `LayoutInset` where the grammar read a `Kinds.Nested` node there; `Set` it where the words would have gone. The engine parsed the inner content with its own language before the builder was made; `Inset` asks it to lay that out, positioned where it was written, and the two trees are grafted into one layout — `ContentNested` and `ContentEngine` |
| show a block with nothing to draw | `Sheet.AsWritten` |

**Only what draws is pressed.** A press lands on a leaf of the layout tree; a piece holding other pieces is pressed
through the leaves it draws. That is why `DiagramShapes.Draw` draws its outline as a `Shape` leaf beside its words — standing
in its outline less where the words are, so a press on them means them — and
why a region's circles and its words are layers of their own. **A piece that holds other pieces stands for the whole stretch they
were written in**: a swimlane's lane stands for its whole `subgraph … end`, not the line that opened it, so what is drawn in the lane
stands for a stretch of what the lane itself stands for. Where shapes overlap, a press means the one seen: a shape
stands only in what the shapes drawn over it leave uncovered (a Venn circle less its unions' lenses, a radar curve less
the curves after it). A piece standing for a stretch nothing is written in yet stands for nothing — only its hole does.

### Editing

What a reader does to a diagram is its edit handler's (`<Type>Edits`, an `IOnEdit` named in `DiagramEdits.For`, and an
`IContentLanguage` and `IOnMove` where it offers or moves anything), and what it writes is its language's write half: the
handler names what was meant, and the write half spells it.

| To | Use |
|---|---|
| let a reader write in words where they are drawn | `Words.Written` — a caret stop, typed into as the characters written, a hole where nothing is written yet (`Holds`) |
| set what is worked out from what is written — a share, a bit number, a total | `Words.Worked(says, part)`, pressed as `part` and never a caret stop; `Worked(says, null)` for what stands for nothing at all. A value that follows from the rest is never written in where it is drawn: change what it follows from instead |
| set a value written one way and drawn another — a number as `valueFormat` sets it | `Words.Formatted(part, says)`: drawn as `says`, and once the caret is in it — pressed, or come into by a key — shown as written and typed into, for as long as the caret stays (`TreemapBuilder`). What it said before the step being typed into it began is the builder's `ShownBefore`, read from the undo history, so a drawing sized by it can stay laid out as it was until the caret leaves (`TreemapBuilder.Kept`) |
| end the writing in a thing with Enter, leaving it picked out | a `ContentChange` whose `Chooses` (`WholeRanges`) names its whole stretch: chosen as a press on it chooses it, with no caret (`TreemapEdits.Finished`) |
| draw an icon nothing names — a folder's beside a folder, a file's beside a file | `Words.Icon(IconRef, part)`, standing for `part`; an icon a line names is `Words.Iconed`, resolved by `WithIcons` |
| draw an icon of a pack shipped with the app — the Material Icon Theme's | nothing more: an `IconRef.Iconify(pack, name)`, which `MermaidIcons` reads `pack:name` as, is drawn by `Words.Icon` as the pack's own outlines and colours (`DrawnIcon`, made once per size on each thread from `IconPacks`), `size` tall and standing for `part`. Another pack is another Iconify JSON file in `Nexaflow.Icons/Packs`, its licence beside it |
| work a diagram like an outline — Enter puts an item in after the one the caret is in, Tab and Shift+Tab take it a level in and out, Page Up and Page Down move it among its siblings, Backspace in an empty label takes it out | `EditKind.Settling` with `"\n"`, `Tabbing`, `TabbingBack`, `Raising`, `Lowering` and `Erasing` in the handler, answered through `OutlineWriting`, and the key taken (`ContentChange.Stay`) where it can do nothing rather than written into a label (`TreemapEdits`, `TreeViewEdits`) |
| write a change to an outline's structure — an item put in, taken out, moved beside or under another, a level in or out | `OutlineWriting.Of(root, kind, lead, spelling)`: `Inserted`, `Removed`, `Moved` with an `OutlineSide`, `Deeper`, `Shallower`, `Raised`, `Lowered`. An item goes with everything under it and keeps every character after its lead; every lead is spelled again from where its item now stands — indentation as deep as the outline's own, or what the diagram spells from an `OutlinePlace` (a tree view's box drawing, `TreeViewWriting`) — and only what changed is written over |
| take a drop as in front of, after or inside the thing it lands on | read which by where on the piece it lands, beside the builder that drew it (`TreeViewPlaces.SideAt`: the top quarter of a row in front, the bottom quarter after, the middle inside) |
| let a thing be chosen whole | open the piece drawn for it with the statement's part, its words inside it; a press on it away from its words chooses it (`ContentEngine.ChoseWhole`) |
| wash a thing picked out, and nothing drawn round it | the wash is the outermost piece standing for what is picked out, its `Bounds`, and every `Occupies` region inside it (`LayoutQuery.Wash`) — so what is drawn round a thing but is not it (a packet's bit numbers, an axis) goes in a piece of its own standing for nothing, outside the piece standing for the thing |
| offer what can be done to the thing under a right-click | `IContentLanguage.Ribbon(ContentAsk)`: the mini ribbon's controls, each with the language's own callback, which is handed the `ContentEdit` as the content stands when it is used — `edit.Part` what the pointer was over — and answers the change. Nothing goes through the layout tree. What is done to the thing is a `MiniRibbonButton` drawn as its icon — `Shape = RibbonMarks.Drawn(ask.Medium, ask.Style, IconRef.Fluent(name))`, its name in the tooltip, `Warns` where it takes something away — on the ribbon's second row, pressing it done with the ribbon; a gallery of things to add is a `MiniRibbonChoice` with no `Current` (markdown's Insert), never "one beside this" |
| offer a choice among options | `MiniRibbonChoice` of `MiniRibbonOption`s, each drawn as its `Shape`, `Letters` or `Shade`, `Current` the one in force |
| take a value, typed or picked from the usual ones — any length | `MiniRibbonEntry`: its `Name` before the box, the values `Listed`, the `Current` one in its box, `Accepts` saying what may be entered and `Entered` writing it, the ribbon taken away once it is (`PacketEdits.Ribbon`) |
| write a change to the structure — a thing put in, taken out, longer, moved | the language's write half (`PacketWriting`, `PieEdits.Configured`): `ContentWrite`s over the parts that change, keeping what is written round them — and everything the rules make follow from it (a packet's fields numbered on from bit 0) |
| write words a reader means into a place that spells them its own way | `ContentWrite.Words(part, start, length, words)`, spelled by the parser's `ITranspile.Rewrite` — only what was meant, never the place's existing characters again |
| Delete and Insert on things picked out whole | `EditKind.Erasing` / `Deleting` / `Inserting` with the selection covering their parts (`PieEdits.Erased`, `PacketEdits.Edit`) |
| move a thing by dragging it onto another | `IOnMove.Lift` answering `ContentLift.Selection` — what is picked out, carried as the engine carries it — and `IOnMove.Move(ContentMove)`: `Carrying()` for what is carried, `Part` for what it is let go on, `Holds` that both are this language's |
| take hold of a thing and drag it, nothing picked out first — a field by its box, the end of a field to make it longer | the builder draws what is taken hold of as a piece of its own standing for the thing (`PacketPiece.End`, with `Covers` and `Occupies` its strip, and the region of what it lies over leaving it out); `IOnMove.Lift` answers a `ContentCarry` of the language's own for a press on it — the chosen things with it, where it is one of them — and `Move` reads `move.Carry`, `move.Piece` and `move.At`, reading which place on the drawing that is back off the layout beside the builder that drew it (`PacketPlaces.BitAt`). A carry's `Pointer` is what the pointer shows over where it is taken from and while it is carried (`Cursors.SizeWE` for an end moving across) |
| drag a thing in a diagram laid out by what it says rather than where it is written — tiles placed by size | `IOnMove.DropTarget(ContentMove)` naming the part a carry of the language's own would go into: the engine outlines it on the drawing as it stands and lays nothing out again until it is let go, so nothing moves under the pointer (`TreemapEdits`) |
| offer the clipboard | `IContentLanguage.Clipboard(ContentAsk)` returning which `ClipboardOffers` mean what they say there — the engine offers and does them; a paste into words is the handler's `EditKind.Pasting`, written as `ContentWrite.Words` |
| say whole what is cut short to fit | nothing: words set cut short (`IShapedText.CutShort`) say all they hold when pointed at (`NexaTextSurface.Saying`) |
| say something while a piece is pointed at — what the source names for it, or what a shape had no room to draw | `build.Tip(says)` on the open piece: the layout's tips, kept beside its pieces by index as what they answer to is, are all the pointer reads, never the source. Pointed at, a piece or anything drawn in it says its tip before any words cut short (`LayoutPiece.Tip`, `TreemapBuilder.Untold`) |
| ink words set in a node's box | `Ink.Written(colour) ?? Style.Text` over `Ink.Node`; `Ink.Over(fill)` only over a solid fill — a wedge, a bar, a fill the front matter writes |
| test it | in a real editor (`MarkdownEditorHarness`): `editor.Shown.BuildRibbon(point)` for what a right-click offers — its `Controls`, and a control clicked by its automation id, `Diagram_Ribbon_<id>`, an option or a listed value `Diagram_Ribbon_<id>.<option>`; `BeginPointerSelect`/`ExtendPointerSelect` for a press and a drag; `Select`/`TakeCaret` and `MarkdownEditorHarness.Clipboard` for the clipboard |

## The builders

Every diagram is laid on the renderer-free layout tree (`LayoutTree`, in `src/Nexaflow.Markdown/Layout/`), by a builder of
its own in `src/Nexaflow.Markdown/Layout/Mermaid/<Type>/`, made from the kit beside it, with every outline, ink and run of words
asked of the medium the block is laid out in (`ILayoutMedium`) rather than made. The app's medium is `AvaloniaMedium`, and
`AvaloniaPainter` paints the tree (`src/Nexaflow.Visuals.Avalonia.Text/Painting/`); no builder knows either.

**A builder uses the kit; nothing drives the builder.** Each is a `ContentBuilder` that makes the pieces it draws with — its
ink (`DiagramInk`), its words (`DiagramText`: `Written`, `Worked`, `Wrapped`, `Iconed`), the sheet it is drawn on
(`DiagramSheet`), and where the diagram folds, its folding (`DiagramFolding`) — and in `Build` starts the sheet for
the room it is given, draws its diagram at the origin into a tree of its own, and hands the sheet the drawing to set under its title,
on its card, with what could not be read beneath (`Laid`). The sheet fits the drawing (`Space`, `LaidNarrower`, `Reduced`), takes
what goes under it (`Beneath`), and shows the block as written where the diagram asks (`AsWritten`). So what one diagram does is in
that diagram's builder, and a change to it is a change to it alone.

**Two diagrams drawn alike share a drawing, not a base.** A drawing class in the folder of the diagram it draws holds the drawing,
handed the kit's pieces and whatever the diagrams sharing it draw differently, and each builder composes it:

| Drawing | Drawn by | What differs |
|---|---|---|
| `FlowchartDrawing` | `FlowchartBuilder`, `SwimlaneBuilder` | whether the outermost subgraphs are lanes, and the chart's config inside the lanes' |
| `SequenceDrawing` | `SequenceBuilder`, `C4SequenceBuilder` | its `Dialect`: how the lines are read, and how cards and the key are painted — C4's macros and grading |
| `ClassDrawing` | `ClassBuilder`, `NomnomlBuilder` | how the lines are read into classes, relations and spaces — nomnoml's tree |

## Adding a diagram

0. **Decide what a reader does to it, before any of it is written.** Which of what it draws are words written in, and which
   are worked out from the rest and never a place for the caret — a derived value, written in, only breaks the diagram. What a
   reader changes about its structure — puts a thing in, takes one out, makes one longer, moves one — and through what: the
   right-click, a drag, Delete and Insert on a thing picked out. What a thing picked out washes, and what is drawn round it that
   it does not. What is cut short to fit and how it is said whole. Which of the clipboard's ways mean what they say where. Every
   answer is a row of [the editing kit](#editing); one with no row is a piece the kit lacks, and is added to it.
1. **Read Mermaid's syntax page for it** (`https://mermaid.ai/open-source/syntax/<type>.html`) and support all of it.
2. **The parser and its kinds**, `<Type>Parser`: `Parse` driving the read over the kit's pieces, every statement read
   through `MermaidLine` and ending where Mermaid's own grammar ends it — read that grammar, not only the syntax page, for
   a string that runs across a line ending — with `Holds`, and `Rewrite` its write half. Its tests derive from
   `ContentParserContract`, list every construct, and what nobody means to write, in `Blocks`, the documentation's
   examples in `DocumentedBlocks`, and name the stages its language entry offers in `Stages`.
3. **The language entry**, `Shipped.<Type>`: the words it reads, its parser, the stages it offers the engine, its builder,
   its edit handler, its write half and its bindings — in the language table, and among the languages a `mermaid` fence
   may hold.
4. **The stages it offers**: the config, hung on the block by `WithConfig`; `WithHoles` with the parser's `Holds` while
   somebody writes; and **stages writing the rest** of what the builder needs — a share, a place in the order, whether
   something is listed — so the builder only lays out.
5. **The builder**, `<Type>Builder`, named in `ContentLayouts` and its language entry: layers by how the diagram looks,
   each piece standing for the part it was drawn from, its pieces named in `<Type>Piece` beside the parser. Its tests derive from
   `MermaidBuilderContract` and list what it draws in `Drawn`.
6. **Writing in place**: the diagram's edit handler, `<Type>Edits`, named in its language entry — its `Escaping`, what any
   key means in it that is its own, and everything decided in step 0, made from [the editing kit](#editing) — with editing
   tests like `PieEditingTests`, `VennEditingTests` and `PacketEditingTests`.
7. **The rest of the product**: a section in `MarkdownSamples`, the help page's example and its figure
   (`MermaidFigureWriter`), the row in [MarkdownSupport.md](MarkdownSupport.md), and the product tree node with its
   snaplinks.

### When the kit lacks something

Add it to the kit — a file directly in the `Mermaid` folder, with its own tests — and use it from the diagram that
needed it. What only one diagram will ever draw (a pie's wedges, the Venn layout) stays in that diagram's folder. A mark
the layout tree cannot draw goes into the tree and the medium (`src/Nexaflow.Markdown/Layout/`), not into a builder.

## What holds it

| Test | Holds |
|---|---|
| `ContentParserContract` (Tests.Markdown) | Read by the language's parser and worked over by the stages its test names as the language entry offers them: every block and every prefix prints as written, after every stage, half-typed blocks with their holes included; the parser only copies; every piece says where it was read; the documented blocks have nothing wrong |

| `MermaidBuilderContract` (Tests.Visuals) | Read through the engine by the language its fence word names — so every stage the language offers is held to keeping the characters it was handed — every block draws read, written in, wide and narrow, and while every character is typed; everything drawn stands inside the source; words a caret goes into are the characters written; the Markdown renderer shows it on the shared tree. It hands a diagram's own tests `Pieces`, `Written`, `Middle` and `Fill` to ask what it drew |
| `MermaidEditing` (Tests.Visuals) | What writing in a diagram is tested through: the block in a real editor, `PressPast` some words it draws, `Write` a keystroke |

| `MermaidDiagramRulesTests` (Tests.Features.Architecture) | A diagram's own reading and drawing go through the kit — its reading reads a statement through `MermaidLine` and never a `Regex`, a builder asks `DiagramInk` for an ink and `DiagramText` for what it says, and neither reaches for a control |
