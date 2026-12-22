# The content pipeline

Every piece of content Nexaflow draws — a markdown document, a formula, a diagram, a tune, a barcode — is source text
in some language, and one engine draws all of it. There is no markdown renderer with diagrams bolted on: markdown is
one language among them — the one a document is written in — and whatever shows content names the language it is written in.

This document is the specification. It states rules, what each rule is for, and what enforces it. Where the code does
not yet meet a rule, that is recorded in [markdown-ast-alignment.md](markdown-ast-alignment.md) with what aligning it
buys — not softened, and not written into this document as though it were the design.

```
source
  │
PARSE       the language's parser     → AST      lossless: Print(Parse(s)) == s, and it only ever copies
  │
NEST        the engine                → AST      every piece written in another language parsed by that
  │                                              language and put in the piece's body, all the way down
STAGES      the language's stages     → AST      IAstStage actors, each handing back the same characters
  │
BUILD       the language's builder    → Laid     a layout tree, every piece saying what it was drawn from
  │
PAINT       NexaTextSurface           → pixels   painting what the engine says is shown; the pointer's pixels into the content's units
```

## Ownership

Each step belongs to one thing, and **only the engine runs them**. The prohibitions are the architecture; the
permissions are unremarkable.

| | Owns | Must never |
|---|---|---|
| A **language** (`ContentLanguage`) | a description: its parser, its stages, its builder, and what editing means in it | run any of them, hold state, or name another language |
| A **parser** | the syntax, in both directions — the only thing that knows how the language is spelled | work out what anything means; synthesise, normalise or repair a character |
| A **stage** | semantics: what the AST means, hung on the AST | change a character; know about another language |
| A **builder** | turning the AST into a layout tree | read source, print the AST, decide anything from an offset, name the language table |
| The **engine** | orchestration: running the pipeline, the lifetime of a render, every cache, all editing state | draw |
| The **element** | painting the layout tree and turning gestures into edits of the source | lay anything out itself |

**Where each lives.** Everything above the element names no UI toolkit and lives in `Nexaflow.Markdown`: the trees, the
languages and their parsers, stages and builders, and under `Engine/` the engine itself — `ContentEngine`, the language
table and each language's edits and ribbon models, the stages the engine adds, find, the view's numbers (the room content
is laid in, where the page stands, which lines, marks and carets stand near the screen), what a copy holds, and the walk
that writes a document out — with each view's editing state (`ContentEditor`, `ContentFind`) and what is written read by
characters, words and lines (`ContentTextUnits`, asked of the parser through `IWrittenSource`) in `Editing/`. What draws it is `Nexaflow.Visuals.Avalonia.Text`: the surface
(`NexaTextSurface`), turning Avalonia's keys, pointer, properties, scrolling, commands and the screen reader's text pattern into
the engine's calls; the element, which paints; the margins; the clipboard's formats; and the medium and painter (`Painting/`).
Its medium sets words as Windows sets them — a face's lines stood as DirectWrite stands them, a character the face lacks set in
the face the system falls back to, whatever was set before it — so the same source and room give the same tree on any machine.
Another toolkit's surface would be a second painter over the same engine, and `EngineAssemblyRulesTests` holds the engine to
reaching no toolkit.

The painter (`AvaloniaPainter`) draws with Skia, each thing as Avalonia's own Skia drawing would draw it — the same paints, pens,
samplings and clips. An Avalonia drawing context is handed a recording of the paint (an `SKPicture`), played onto its canvas
when it is drawn; a kept picture is a recording played inside it, kept per ink and per way of drawing letters; a sheet for the
printer is painted straight onto the XPS page's canvas. An ink is what Skia paints with (`InkPaint`: a colour, a gradient, or a
shader made of a picture, a repeated cell or a mask's levels), a gradient's or a picture's transform carrying it about the origin
of where it is drawn, as `ILayoutMedium` says. A fade fades what a piece holds as one. Letters are drawn from text blobs of the
face's own Skia typeface — `SystemFaces` and `AvaloniaFonts` say which typeface each face they open is (`SkiaFace.Remember`) — with
the font settings Avalonia's text options give (`PaintedLetters`); smoothed in grey, they are drawn with Word's levels of grey
rather than Skia's lighter curve, so a page reads as heavy as Word's screen shows it.

## 1. The two trees

The AST and the layout tree are different structures with different shapes, and confusing them is the most expensive
mistake available here.

- The **AST** says *what we are talking about*. `src/Nexaflow.Markdown/` — `Ast/` holds the tree and what every
  language shares; each language has a folder of its parser, kinds, stages and model.
- The **layout tree** says *what will be on the screen*. `src/Nexaflow.Markdown/Layout/`, free of any renderer: a mark is
  made by the medium the tree is laid out in (`ILayoutMedium`), which in the app paints onto an Avalonia `DrawingContext`
  (`src/Nexaflow.Visuals.Avalonia.Text/Painting/`).

A pie chart shows the difference. Its AST holds data: a list of names, values and percentages. Its layout tree holds a
pie graph containing slices, and a legend containing rows and columns. Nodes in both point back at the same AST nodes,
from different places in a different hierarchy.

**R1 — A builder must not mirror the AST's shape into the layout tree.** Reshaping is the builder's whole job. "Every
AST node got a layout node" is not a sign of a correct builder; it is a sign of one that has not done its work.

**R2 — A layout piece says which AST part it was drawn from, or says nothing.** The layout tree holds visuals the AST
has no concept of — rules, axes, decorations, connectors — which stand for nothing anybody typed, carry no meaning of
their own, and are not selectable. A piece must be allowed to point nowhere; nothing may require otherwise.

**R3 — A layout is made at a standard size, in the content's own units.** Text is measured at `AvaloniaMedium.Density` and
the element scales the finished tree as it paints (`Zoom`). The same source and the same room give the same tree on any
display, which is what makes a layout something a test can measure.

**R4 — The only size a builder is told is the room it has.** Where a line breaks is a layout decision; how big the
content is set is a fact about the content. A builder that reads the display, the DPI or a scale factor breaks R3.

## 2. The AST

**The AST owns its text, and every piece of it says where that text was read from** (`ContentNode.Offset`): where in
the origin holding it it was read (below). A long reading is read a unit at a time and each unit's tree counts from the
unit's own start (§11); content read whole is one unit, so there, with no origin inside it, an offset is where in the
content. A parser says it for every
piece it reads; a stage that cuts, joins or rewrites pieces says it for the pieces it makes, from the ones it was handed;
and what a stage hangs is derived and stands for no characters at all. Where a part sits in the document is worked out
when somebody asks (`ContentReading`, `ContentPart`), from where its unit starts (`ContentUnits`) and where its reading's
characters stand in those of the reading holding it (`ContentSpace`).

**A piece may stand for characters without holding them** (`ContentNode.Leaf(kind, characters, start, length)`): what a
long reading has not read yet, and, where a reading is read a unit at a time, every body its parser read — a body another
reading reads, code read as written, a block's characters held as written (`ContentUnit.Standing`) — so a long reading does
not hold its document a second time. It is as wide as its characters, prints as them, and reads them only when something
asks — from the version it was read from, so a unit kept through later changes still reads exactly what it read. What it
is asked for it keeps (`ContentNode.Text`); what reads a long body once to make something else of it, as code is cut into
lines, reads it without the piece keeping it (`ContentNode.TextAsRead`).

An offset means **where it was read from**, and nothing else. It is not a print position, not a hint, and not
something an edit updates: an edit names the characters it changes, the engine writes them, and the content is read
again (§8). What it buys is that a stage may regroup, reorder and share the pieces it was handed and the source still
comes out as it was written — and that whether a character was copied or made up is a question with an answer.

**An origin is where offsets count from** (`ContentNode.IsOrigin`). A piece may say it is one: the offsets of every piece
inside it, down to the next origin, count from where it starts, and its own offset counts from the origin holding it — or,
where it says none, it follows the piece before it by width, as any piece saying nothing does. A unit's tree is the first
origin, and a tree marking no other counts from its unit's start throughout, as above. So a language says piece by piece
how far a move reaches. Inside an origin a stage regroups and reorders against offsets as it would anywhere, and a table's
or a diagram's cells keep places only the space they stand in explains. A reading moved along — every paragraph below a
keystroke — moves only the origins it is made of: an origin saying no offset is the same object wherever it stands, and one
saying an offset is that one number made again, nothing inside it rebuilt (`ContentNode.FurtherOn`). What stands between
origins — the line ends between a text's blocks — says no offset either, so it too is the very piece it was: a move makes
again only what names a place. Whatever is keyed on
it — a stage's output kept, a block's laying — is found again. Where a part stands in the document is worked out from the
origins above it (`ContentPart`); nothing reads a piece's offset alone as where in the document it is.

**A piece's children are a list built for the edit** (`ContentList`). A list no longer than a run (thirty-two) is one array,
as it was handed over; a longer one is held as runs — a balanced tree of arrays of thirty-two (`ContentRuns`) — so a list
made from another by a change (`With`, `Spliced`, `Concat`, `Slice`) shares every run the change did not reach. A keystroke
among a hundred thousand blocks makes again the run holding the block and the few nodes over it. Readers see none of this:
a list is read by place and walked as it always was. What a run holds is summed once and kept with it (`ContentFlow`): how
many characters it prints as, where the last piece in it naming a place ends, and whether moving it along moves anything.
So a piece's width, where any child of a long list begins (`ContentPart`), which child a place in the source falls in
(`PartsPlacedFrom`), and which children a move reaches (`MovedAlong`) are asked of the runs on the way. They are never asked
of every child. What follows a change splices what it made into the children it made before (`SyntaxChange.Followed`).
Children no change names are told apart from the children that stood there a run at a time, and a run both lists share is
passed over whole. A parser that splices the children it reads again therefore leaves every stage after it splicing too.

**R5 — `Print(Parse(s)) == s` for every input, malformed included.** Nothing a reader can type is outside the AST.

**R6 — A parser only ever copies, and says where from.** Every leaf standing for characters says where it was read
from, and what the source holds there is what it prints as; nothing is synthesised, normalised or inserted.

R6's second half is what makes the first half checkable. A round trip cannot tell a piece that knows its own place
from one that does not, because a tree printed in the order it was built comes out the same either way — so every
language's corpus is put to an oracle that asks each piece where it was read from and holds the answer against the
source, and then reverses the parts of every piece and prints it again (`AstOracle`).

R5 alone is weak: a parser returning the whole input as one leaf passes it, and so does one that quietly repairs what
it read. R6 is what stops recovery from inventing. The temptation on meeting `[CEG` is to close the bracket, and a
parser that does round-trips everything except the half-finished input an editor holds all day. Input a parser cannot
make sense of is held as written, carrying the reason.

**`Kind` and `Role` are open strings.** A shared tree cannot hold an enum of every language's kinds and needs none;
`Kinds` and `Roles` carry only what is genuinely shared.

**Every parser makes the same node.** A parser's `ContentNode` is what every tree shares: what a piece is, its
characters or its parts, and so where it stands in the source.

**R7 — A node type of a language's own is a private contract between that language's stages and that language's
builder.** A stage may put a node of its own type in a node's place (`PieSliceNode : ContentNode`), standing for
exactly the same characters and carrying, typed, whatever was worked out about them. Such a type has exactly one writer
— that language's stages — and exactly one reader — that language's builder. It is `internal` to the assembly its
stages live in, seen only by the builders and the stages' tests. Nothing shared, no other language, not the engine and
not the element may read it.

A node of its own is for something the stages *work out*. A builder reading what was written in the order it was
written needs none. A rewrite keeps a node's type (`ContentNode.Reshaped`), so a later stage, or the engine putting
nested content back, never loses what an earlier one said.

**What stands for no characters at all is a derived part** (`Roles.Derived`): no width, printed as nothing, hung under
the node it is about — a hole, what a macro means, which picture a name resolved to (`ContentNode.Held`, untyped
because what a name resolves to is often something this assembly cannot name).

**What a binding supplied is derived too** (`Roles.Supplied`): a binding standing where content would be
(`Kinds.BoundContent`, a line that is only `{{Path}}`) is held as written, and what it comes to is read into its place
by the language before the stages run — lines of the block's own that nobody wrote here. It is kept apart from
`Derived` because it is read-only in a way worked-out content is not: it is picked out whole, and there is nowhere in
it to put the caret (`ContentPart.Supplied`).

**A derived part stands for no characters, and that is what it costs.** It prints as nothing, no offset finds it, and
it and everything under it begin where the piece they were hung under begins and are no characters long
(`ContentPart`). So nothing derived can be picked out, hit-tested or typed into. A reading of what content *amounts to*
is therefore hung beside what was written rather than put in its place, and whoever draws it resolves each thing it
names back to the written parts, which are what a caret, a selection and an edit all address.

**A language whose subject is not a tree keeps a derived reading of it.** A flowchart is a graph, and a graph does not
fit a tree: one node is named from several places and each mention is its own characters. So the written tree stays as
written, in source order, and beside it a derived reading holds the nodes of the chart, each once, and the connections
between them, each naming its two ends (`FlowchartKinds.Graph`, `ResolveChart`). An entry says which of its mentions
holds the words drawn, so whoever draws it finds the characters without searching for them; and where a node leads is
on the node as a `Kinds.Link` holding a `Roles.Destination`, which is the shape prose writes a link in, so whoever
follows one needs to know nothing about charts.

**R8 — An AST the builder has laid out is finished.** Nothing rewrites it. Editing works from where its parts stand in
the source, writes the source, and the engine reads it again.

## 3. The parser

**R9 — The parser owns the syntax in both directions.** It is the only component that knows how the language is
spelled, so it is the only component that may read source *or* produce source. Reading and writing are two halves of
one job: `Parse` turns characters into an AST, and the write half turns a change to the AST into the characters that
change means.

Nothing outside the parser may compose syntax. An editing handler names an intent — flatten this note, set this
slice's value, make this run bold — and the parser spells it. Escaping, delimiters, quoting and entity codes are the
parser's and appear nowhere else. The write half is `ITranspile`, which a parser implements to be asked about a change
before it is written. `MermaidParser` spells a quote as its entity code and a line break as `<br>` between quotes, a
line break as a space in a title, only a number in a value; `FlowchartParser` spells the same, and a line break inside
a quoted value as the characters that hold one there, and drops from a name whatever a name cannot hold — a space,
unless the name is a subgraph's own, which is written in words. Where the part cannot hold what was asked for, nothing
is written — and a language whose parser implements nothing has nothing written into it, because a key that does
nothing is better than characters spliced into a syntax nothing vouched for.

A diagram written in Mermaid's syntax is a language of its own and owns its parser: a flowchart is read by
`FlowchartParser` rather than by the shared `MermaidParser`, calling its pieces for the frame every block in Mermaid's
syntax shares and reading its own statements, because a flowchart's statement does not end where a line does — a quoted
value spans lines and is one run of words. Its language entry (`Shipped.Flowchart`) names that parser, and its tests read
with it.

**A parser is not a stage.** A parser reads: it says what the characters are as written, and holds nothing of what they
mean and nothing between one reading and the next. It marks an id only where the syntax says one goes; anything that
could be any string — a heading's title, the words in a `[label]` — it holds as the words it was written as. What any of
it means is a stage's to work out (§4).

**A language may keep something of a whole reading beside its units** (`ContentLanguage.Syntax`, `IReadingSyntax`),
carried through every change as the units are. Code keeps its syntax tree (`CodeSyntax`): its parser reads it as written,
a unit at a time and stopping after a line end, and tree-sitter parses all of the reading, so a string or a comment
running across units is one thing to it. A change records its edit with the reading's rows and columns; the tree is parsed
again only when something asks what a stretch is coloured as, from the last tree with every edit since applied to a copy,
in the background — and for a reading past 128 KB only once typing pauses. A stage colours each unit from it
(`CodeHighlights`, see [§8](#8-the-engine)), the query limited to the unit's range and an embedded language parsed whole
from what holds it; what the parse changed (`GetChangedRanges`) colours again every unit it reaches. Until a unit's
colours land, it is coloured as it was last found, moved along by every change since. Units are cut at line ends because
code is laid line by line, and a line that wraps wraps onto rows of its own; what the code means never turns on where a
unit stops.

**Code and text are read as lines, and grouped as their language nests them.** The parser reads a unit into its lines
(`LineStretches`, `LineShape`): each an origin naming no place of its own, holding what is written on it as one piece standing
for its characters where they are held, and its line end. Read again after a change, it reads only the lines the change
reached and says which (`ContentParse.Change`), every other line the very line it was; lines are found by the reading's own
line index, so nothing is copied to read them, whether the unit is read whole (`ContentLanguage.ReadsInPlace`) or a stretch at
a time. A stage then groups them (`LineGroups`): code's highlighter by the blocks its grammar folds (`CodeHighlights`) — a
class, a method, each a group (`LineKinds.Block`) holding its lines and the blocks inside it — and text, or code no grammar
reads, by how many (`LinesGrouped`); lines no block holds go in runs of at most thirty-two (`LineKinds.Run`). A group names no
place of its own either. Told what the parse read again, a stage follows it rather than working the unit over: the lines read
again go where the first line they replace stood, in its group, a run grown past twice its length is cut again, and every
other group is the group it was (`LineGroups.Followed`) — so a keystroke makes the group it was typed in and the groups holding
it, and nothing else. Until the grammar's colours land, the lines read again are coloured as the reading was last found
coloured, and where they stand is kept as touched. When colours land, the stage colours again only what was touched and what
every parse since found otherwise (`CodeSyntax.ChangedSince`: the last sixty-four parses, each carried through the edits of
those after it), a line coloured as it was staying the very line, and groups again only inside the innermost group holding
the change whose own block the grammar still folds and that no fold reaches across. A unit whose parses since are not all
known is coloured and grouped again whole (`LineGroupsTests`, `CodeLineGroupsTests`).

Each line is laid as a tree of its own, its picture kept once painted, and put down by a mount (`LayoutMount`), so a line kept
costs one piece whatever it holds; each group is laid as a tree of its own holding its lines and groups. A line's laying is kept
by the line and a group's by the group, in the document's `StageMemory` (`LinedBuilder.KeptGroup`): a group that is the very
group it was laid from, in the same settings, with no fold reaching it, is put down again where it now stands — without a
look at its lines where it lies wholly out of the reader's reach and laid none, or wholly in it and laid them all, and line by
line, and group by group inside it, only where the reach's edge crosses it. So a keystroke lays the groups it was typed in and
mounts the rest (`CodeKeptLayingTests`). A unit not laid is said as tall as its line ends say, each a piece of its own, so no
character is read to say it (`LinedSetting.HeightOf`). Where the content is laid where
the reader is, a unit lays only the lines the reader reaches (`LayoutHost.Reach`): the screen and a screen either side of
it, and the lines holding the caret, each end of what is picked out and wherever the reader went — every other line leaving
the room it takes, so the unit stands as tall as all of it. What it laid it says (`Laid.Reached`); a unit stands laid only
for a reach that laying covers, and is laid again, every line already laid set down as it was, when the reader comes to
more of it — so landing anywhere in a unit thousands of lines long lays a screenful of them. The screen moving within such a
unit counts as coming to more of it once the screen itself reaches past what was laid (`ContentEngine.Short`), so a scroll
lays again only near the edge of what is laid, a screen either side giving it room. A caret sent somewhere not laid — the
end of a long document — goes there as it is, and is laid there and brought onto the page (`ContentEngine.Snap`). A place
brought onto the page — found, gone to, laid to — is left where it stands if it is on the screen already, and otherwise stood
half way down it, so what comes before and after it is there to read it by (`ContentEngine.BringOnto`); a caret kept on the
screen as it moves is brought only as far as it needs. A builder that cannot lay part
of what it reads lays all of it, as every builder but those laying line by line does. Where a builder keeps blocks by
where they come among a unit's parts (`WithUnchanged`, `LaidBlocks`), a block is hashed only where it is to be matched by
what it says: a block handed back as the very block it was is
taken as itself, one the change says was written in is laid afresh without being hashed, and the blocks of a reading leaving are
listed by their hashes only when a block asks to be matched; the hash goes with what was laid for it (`LaidBlock.Shape`), so
nothing beside the reading is kept for a block.

**Text shown as typed** — a page's source beside the page, under `ContentLanguages.AsTyped` — is plain text (`Shipped.Text`). Its
reading is its lines, each one piece of what is written on it and its line end, read as code's are and grouped by how many
(`TextParser`, `LinesGrouped`): the pieces whatever looks into text — a spelling, a name — finds there.
Text and code are laid line by line on one base (`LinedBuilder`): the language says what its stretch and its lines are laid as,
what each piece is inked in and which runs a line is set as — a token each for code, the whole line for text — and the base lays,
keeps and wraps them. Where the host asks for it (`LayoutHost.WrapsLines`, set by `NexaTextSurface.WrapsLines`), a line too long
for the room carries on in rows beneath, broken after the last space that fits and a word wider than a row broken where the row
ends, the spaces a row ends on hanging past it and no row ended after nothing but the line's indent, and the rows after the
first carrying on under that indent — unless it takes half the room or more (`LineRows`). A run a row break cuts is laid as
pieces standing for their share of it (`PartSlice`), and a line is set down again only in the room it was laid in. A unit not
laid is said as tall as the rows its characters break onto with each set at the face's advance (`LinedSetting.HeightOf`),
counted where they are held — the same rule laying applies to each character measured, so for a monospaced face what is said is
what is laid. A page sets a fence of text or code in the box it sets a bare fence in, laid in the room inside it
(`ContentLanguage.BoxedAsWritten`, `MarkdownBuilder.Fenced`); pictures draw themselves. Content inside what the engine shows keeps
its lines unless its language wraps them (`ContentLanguage.WrapsLines`, `ContentShowing.WrapsLines`): text's wrap to fit inside
the box, and code's are kept whole. A box narrower than the lines it keeps whole keeps to its room and slides sideways inside it
(`LayoutSlide`, §8): what it holds is set slid along and cut to the box (`LayoutPaint.Clip`, which a piece's reach is cut to as
well), with a bar under it saying how much shows and where along. Content laid for paper slides nothing, so there a box's lines
wrap instead and all of them show (`ContentEngine.Slides`). A page that is itself code or text with its lines kept whole slides
the same way at the top (`NexaTextSurface.HorizontalScrollBarVisibility`): it is laid in the page's width and asks for as much as
its widest line laid reaches (`ContentEngine.SlidingRoom`), and Shift with the wheel slides it.

**A tab reaches to the next tab stop**, the stops `LayoutStyle.TabWidth` characters apart from the line's start
(`LinedSetting.TabAcross`): a piece of its own standing for its one character, which a caret stands either side of and never inside,
and counted the same way wherever a line is broken into rows or a unit's height is said. Where the style shows whitespace
(`LayoutStyle.ShowsWhitespace`), each space, tab and line end has a faint mark drawn over it in `TextSwatch.Whitespace` — a piece
standing for nothing written and taking no room, so a caret, a selection, a copy and a search meet the text as they would without it.
Both are the style's, so a line kept under other settings is laid again (`KeptLaying`), and only content laid line by line has
either: prose, formulas and diagrams set their own space.

**Text ending in a line end has a line after it.** The line a closing line feed opens is laid as an empty line is — a tree of its
own holding an empty run where what is written ends (`LinedBuilder.ClosingLine`) — so a caret at the very end stands on that row, a
line tall, and the line is numbered beside the page; it is kept with the line it follows, and set down again while that line reads as it did. The stretch then offers no place after its own end: that place would be as tall
as every line in it, and a page brought to it would stand at its top.

**Code folds whole lines, the same way a document folds its sections.** What can be folded is the code reading's own syntax: the
background pass that parses a version reads its folds from the tree it just made (`CodeHighlighter.FoldsIn`), and a later version
carries them through the edits since (`CodeSyntax.Folds`), so nothing is parsed on the thread that lays content out. What is folded
is the view's (`ContentEditor.Folds`, `ContentFolds`), held by anchors: a fold keeps the line its start is on and hides every line
after it up to the one its end is on, standing in the engine's folded sections as those lines (`ContentEngine.CodeFold`), so a line
a fold hides is answered hidden as a block under a folded heading is, is not laid and takes no room, the line it starts on carries a
mark (`LinedSetting.FoldKind`), and a unit not laid is estimated without the lines folded in it. A caret, a found match or a jump
sent onto a hidden line opens what hid it. Beside the lines a `FoldMargin` draws a handle on each line a fold starts on, and a press
folds or opens it through the view.

Alt with a drag, or Alt with Shift and the arrows, picks out a block of columns in content laid line by line: the same columns of
every line from one to another (`ColumnSelection.Between`), carried as what is picked out (`ColumnRanges`, one stretch a line, with
the corners it was stretched between) so every edit knows to write on each. Columns are counted as the line is set, a tab reaching
its next stop, so a block picks out what stands in a column on the page however each line's indent was written. Typing, Backspace,
Delete and a paste write on every line as one change (`ColumnSelection.Written`, `Erased`); a line too short to reach the block is
filled out with spaces only where something is written there, and a paste with as many lines as the block puts one on each. Typing
on joins the step being written on every line at once, as it does at one caret (`EditHistory`). Each line of the block draws its
own caret, and a copy is its lines, marked on the clipboard as a block (`MarkdownClipboard.ColumnFormat`). Code past the colouring
ceiling (`CodeSyntax.ColoursUpTo`) is laid as written, uncoloured and unfolded, which the surface says (`ColoursWithheld`) for a
page to show.

**What stands beside the page is drawn from the lines, not into the content.** A builder that lays content line by line says
where each line it laid stands (`Laid.Lines`); the engine says which of them stand between two heights on the page, and
their numbers, from the document's line index (`ContentEngine.LinesBetween`), laid whole or a unit at a time; and the
surface says the ones on its visible page, in its own frame (`NexaTextSurface.LinesShown`). Margins — line numbers,
breakpoints, a fold's handles — stand in a stack on each side of the page, outward from it in the order listed
(`NexaTextSurface.LeadingMargins`, `TrailingMargins`), each a control of its own (`ContentMargin`) drawn again whenever the
surface scrolls or lays out. Nothing a margin draws is content: no caret stands in it and no selection or search reaches
it, and a margin that picks lines out asks the surface to, so what is picked out is the content's.

## 4. Stages

```csharp
public interface IAstStage { string Name { get; } ContentNode Run(ContentNode tree); }
```

A stage gives the AST semantic understanding. It regroups pieces whose characters sit side by side, inserts parent
nodes, merges neighbours, splits one piece into several, replaces a node with one of its language's own type, or hangs
derived parts underneath. What belongs together but was written apart is gathered under a parent of the language's own
rather than flattened into one node.

**R10 — `stage.Run(t).Print() == t.Print()`.** The characters coming out are the characters that went in. It is a
stage's one rule: whatever keeps it — regrouping, splitting a piece, merging pieces, rewriting the tree whole — is a
stage's to do.
`AstPipeline` checks this between stages in a Debug build and names the stage that broke it.
`AstRewrite.Regrouping` keeps a node's own derived parts from being swept into a group made of its children, where
they would no longer be true.

**R11 — A stage sees only its own language's nodes.** It works over the characters of any piece in another language as
characters; the piece's own AST goes back into the body once the stages are done.

**Which stages a language runs is chosen per showing.** A language's `Stages` delegate is handed the AST and the
`ContentShowing` — what it is drawn in, whether somebody is writing in it, the stretch shown as typed, where it starts
in the document holding it, and what the host said (pictures, links, what diagrams are bound against). So a diagram's
stages follow the diagram its header names, and a block being written in gets the stage that puts holes where
something is still to be written. Prefer choosing a different set of stages over a stage that checks a condition
inside itself.

**Stage granularity is a judgement, not a rule.** Each stage walks the AST itself, so folding related interpretation
into one stage costs fewer walks, while a stage shared between languages or diagrams costs less to maintain and to
get right. Balance the two on the measured impact of the case in front of you. Neither "one stage per concern" nor
"as few stages as possible" is the rule.

**A slow stage is two halves** (`ISlowStage`) — a spelling checked, say. `Find` is made in the background from the
characters alone; `Apply` hangs what was found on the AST at once. Run by anything but the engine it has found
nothing, and hands the AST back as it was.

## 5. The builder

A builder is made by the engine and by nothing else, always the same way — what was read, what is being written, what
it is drawn in, whether it is read-only, what it is laid out in, and what hosts it (`LayoutHost`) — and gives back a
`Laid` from `Build`. It exposes nothing else.
`Nexaflow.Analyzers.Content` holds that as build errors (see [testing.md](testing.md)); `MermaidDiagramRulesTests`
holds that no builder names the table of languages.

**R12 — A builder never touches the source.** It works in AST parts and layout pieces. It never reads characters,
never prints the AST, and never works out which characters a part came from. Structure it needs belongs in a stage.

**R13 — A builder never decides anything from an offset.** Not where a part starts, not how long it is, not how two
parts compare. If a decision depends on where something sits in the source, the fact it actually needs is semantic and
belongs in a stage, which can say it in the language's own node.

**The room is the builder's to use.** `Within` says how much of the room it is handed it lays out within: a plot keeps
to a panel a reader can take in, a symbol is drawn at the size its modules say, and a score takes four fifths of a page
and sits in the middle of it.

**Where a box badly overstates the drawing, the builder says the shape** (`LayoutBuilder.Occupies`) — a pie's wedges
share a square, so a press must mean the wedge it landed in.

## 6. Content in another language

The parser reading the outer content says only that a piece is written in another language and which: a derived
`Kinds.Language` part holding the word — a fence by the word after it, a formula by being one (nobody writes a
language after `$$`), a diagram label by the word after its own fence. The piece's `Roles.Body` holds its characters.

The body is a `Kinds.Nested` piece standing for the characters as written and, where they had one, the line ending that
closed them — which belongs to the line the closing delimiter stands on and is not the other language's
(`ContentNested.Own`). The **engine** reads those characters with that language when a builder asks for them (R14), and
keeps what it read as a reading of its own (`ContentBody`): the body's own characters, cut into units by its own
language where they are long, holding the readings of whatever is written inside them in turn — a fence in a document, a
label in a diagram in that fence. Nothing about depth is special. A reading is attached to the piece holding it, on the
unit of the reading it was read in (`ContentUnit.Bodies`), so it is found from its holder rather than by what it says,
and every change carries it (§11). `ContentNested` answers the questions about the pieces themselves: which language a
node holds, the holders from a part upwards, the stretch a body's own characters stand in, and the parts of a tree that
are its own language's (`OwnParts` — what a builder reports trouble from, since a nested language answers for its own).

**What a body holds need not be one stretch of the document.** A fence written in a quote has the quote's `>` in front of
every line, and one in a list item the item's indentation: those marks are the container's, held in the body as trivia
between the lines that are the language's own. The language is handed its own characters and nothing else — a
`ContentSpace`, which is a view of the holder's characters rather than a copy, one run of them for a fence in prose and a
run per line for one in a quote — and what it reads is given the marks back where they stand (`ContentNested.Spliced`) —
a piece standing over one cut round it — so every part of it still names the characters it was written as. The runs are
indexed by how many of the language's characters and how many of the holder's each spreads over, so a place among the
language's own characters is a place in the holder's, and back, down one path (`ContentSpace.OwnAt`, `HolderAt`); a place
in the document is that, composed through every reading on the way down.

**R14 — A builder knows nothing about what it nests.** Meeting a piece in another language it calls
`Nested(part, room, standing)` — the one thing a builder may ask the engine for. The engine works that piece's AST over
with its own language's stages, lays it out with its own language's builder, at the room and standing the asking
builder chose, and hands back a `LayoutInset`: a layout tree and its size. The asking builder places it wherever its
own layout makes sense, based on where the part sits in the AST it is walking. It never learns what the language was.

So anything can be nested inside anything the engine knows about — **but only where the builder looks for nested
content.** A builder is not obliged to support nesting everywhere, and should not pretend to. For a pie chart, nested
content in the title is worth supporting, and in the legend text; in a value it is not. Supporting a site is a
deliberate decision: the builder asks `Nested` there, and places what comes back.

The room a fence gets in a narrow table cell, the size a formula is set at in a sentence, and where either goes all
stay with the builder drawing the thing that holds them.

## 7. Nothing ever fails to draw

**R15 — The pipeline always produces a layout.** A builder is handed half-typed content all day, and "the content
vanished" is never the way to say so. The seam asks `Laid.Draws` rather than whether a tree exists, because a tree can
hold nothing visible. `ContentLanguageDrawingTests` sweeps every language against content written right and written
wrong.

**The good answer is a diagnosis.** The parser, a stage or the builder notices what is wrong and says something the
reader can act on. The most a builder can say about something it cannot draw is which part it was given and why —
`AsSource(parts, reason)`, or `LayoutDiagnostic.Of(part, reason)` for something wrong in what it did draw. Showing content
as written is one helper's (`SourceShown`): it prints the AST back, puts a piece standing for each blamed part over
its characters, and writes each reason beneath.

**The stopgap is the engine's.** The engine wraps parsing, the stages and building in a catch. If anything throws, it
builds an error AST holding the source and the error, and lays that out with an error builder. This exists so that no
throw anywhere in the pipeline can reach the element, and it is a backstop, never a design: a language that relies on
it to report ordinary bad input is wrong, because the reader gets an exception's words instead of an explanation.

**A failure costs the part that failed.** Nested content is caught where it is nested, not where the throw is noticed.
Reading content in another language happens while the builder that asked for it is part-way through laying its own, so a
throw let out would be blamed on the only tree that builder has — all of it — and one bad fence would show a whole
document as written. The catch belongs at the block, which then shows as written with why inside a document that still
draws as a document.

So there are three answers, all a `Laid`:

1. **The reading makes no sense** — it is not the language: shown as written, the error marked.
2. **Something is missing** — not yet written: a hole where it goes, while the content is being written only.
3. **A rule of the language is broken** — it read, but means something that cannot be: drawn with a wave under the
   part where the content is being written and that part is drawn as words the reader types into; otherwise shown as
   written, the part marked.

**Which answer a language gives turns on one question: is this content typed into where it is drawn?** A diagram that
draws nothing asks to be shown as written, blaming what it could make nothing of. A formula keeps its typesetting
while it is written, and something it read but cannot draw is a warning in place. A tune is typed into where it is drawn — its title and
the words under its staff as text, its notes as notes — so something it read but cannot draw is marked in place. A
structure, a 2D code, a plot and a word cloud are never typed into where they are drawn, so anything wrong shows them
as written. A barcode's
value is typed into where it is printed, so a value that will not encode keeps a faint symbol with a wave under it
while it is written.

Where a language lays nothing out, what goes there is the characters typed, in a box ruled in the colour of trouble,
with the reason under them — still where it was written and still somewhere the caret can go.

## 8. The engine

`ContentEngine` is the orchestrator. It runs the pipeline, owns the lifetime of a render, holds every cache, and
manages editing — the caret, the selection, what can be taken back, the context menu, the buttons in a block's corner.
Nothing else holds state, and nothing else caches.

It lays content out in four steps, and nothing else does:

1. **Parse** the content with its language — the one the engine was made with (`ContentEngine.WrittenIn`).
2. **Nest.** Wherever a builder meets a piece written in another language (`Kinds.Language`), it asks the engine, which
   reads the piece's own characters with that language — or finds the reading it kept for that piece — and works it over
   and lays it the same way, down to whatever that holds in turn (§6).
3. **Stages.** Run the language's stages.
4. **Build.** Make the builder the language names — from the worked-over reading, what is being written, what it is
   drawn in, whether it is only looked at, what it is laid out in, and what hosts it (`LayoutHost`) — and lay it out
   at the room it was given.

`ContentEngine.Read` does the first three steps and lays nothing out, for whatever wants to know what content says
rather than to draw it.

**One engine per showing of some content**, because what it keeps is that content's: what the content read to, read
again from each change as it is written, the readings of what is written inside it in other languages, attached to their
holders (a keystroke in a paragraph does not read the diagram under it again), the blocks that read as they did last
time, and what the reader has opened in each diagram. A surface keeps its
engine for as long as it shows content, so none of that is lost when a change of colours or of who may write makes its
element again. It is made with the name of the language the content is written in — `markdown` for a document
(`ContentLanguages.MarkdownLanguage`), read as its blocks, each in the language it names — and a null or blank name throws: nothing
is read in a language nobody named. Named another, it reads the content again in that one.

**What a reading's blocks come to across its units is the engine's outline** (`ContentOutline`), the same question in
every language and so answered once, as Word's outline view answers it. A language's stages promote a piece into it by
hanging an outline part on it (`Kinds.Outline`, `OutlineMark`: how high it ranks, what its words call it, what it says) —
markdown a heading (`WithOutline`). A stage that promotes says so by what it is (`IOutlineStage`), so a language promoting
nothing has an outline of blocks alone, counted without looking inside any of them — a PDF page is never walked for headings. The engine gathers each
unit's entries as the unit is worked over (`OutlineUnit`, a function of the unit's parts alone, so a unit kept keeps
them), into an index kept in step with every unit read — laid or not, since a unit not laid is worked over in the
background for what it says (§11), and one not worked over yet stands for its characters alone — that sums their
characters and the blocks they show and gathers the highest rank in each. From it:

- **sections** — a heading stands over the blocks up to the next ranked as high or higher, wherever in the document that
  is, so where a section ends, how many blocks it holds and which sections hold a place are each one path down the index;
  a heading inside a block (in a quote, a list item) is named but heads nothing;
- **names** — numbered over the whole document in order, GitHub's way, a name already taken numbered `-1`, `-2`; every
  entry remembers the names it tried, so units changed set off only the entries after them that tried a name now taken or
  freed, and typing in a heading renames only the headings sharing its name. Nothing about a name is in the tree, so a
  heading renumbered stages nothing again;
- **deep links** — a `ContentPath` is only an address; the engine follows it (`ContentEngine.Located`): a heading step is
  the heading answering to that name, the steps after it are looked for in its section, and a link lands as far as it
  still goes. A title path (`Guide > Setup`, what a snaplink records) is matched on the whole chain of headings holding
  one (`ContentEngine.Titled`), each title read as the markdown it was written as. A heading a list already holds — an
  outline panel's row — is handed back as itself (`OutlineHeading`, `NexaTextSurface.Show`), never as a path.

**What the reader has folded away of a document is the engine's too**, kept by the name each heading answers to, so a
section stays folded through every edit. A heading of the document's own offers to fold its section in its corner
(`MarkdownEdits.Corner`, told the section it heads as `ContentAsk.Section`); the document's builder lays nothing a folded
section holds — which blocks those are is the outline's answer, handed to it by its host (`LayoutHost.Folds`), never
worked out from where they are written — and puts a marker under its heading saying how many wait there, a press on which
opens it as a diagram's chip opens a node. Whatever has to show a place inside a folded section opens it first
(`ContentEngine.Unfolded`). Nothing nested is folded by the document's sections: a diagram in it has openings of its own.

**How far the reader has slid a box sideways is the engine's too**, kept against the reading of the body the box holds
(`ContentBody.Continuity`), so a box stays slid where it was through every edit, and handed to the builder laying it as folds
are (`LayoutHost.SlideOf`, `LayoutHost.Slid`), which lays it slid and says so on the box (`LayoutActions.Slide`: what shows,
where its bar and the bar's thumb stand). A block keeps its laying only while every box in it stands where it was laid
(`KeptLaying.Slides`). Since what is slid is laid slid, a press, the caret, picking out and finding all work from the tree as it
stands and know nothing of sliding. A sideways turn of the wheel slides the box under it (`ContentSlide`), holding the bar's
thumb and dragging slides it as far as the thumb goes, and pressing the bar either side of the thumb slides it a boxful; a
place brought onto the page — the caret as it moves, a match gone to — that a box has slid out of view is slid into it first
(`ContentEngine.SlideOnto`).

**Which way the reader writes in is the engine's too.** A language written in more than one way names them
(`ContentLanguage.Modes`) — Word its body, and its pages' headers and footers — and the engine keeps the one the reader went into, the
first until they go into another, handing it to the builder as folds are (`LayoutHost.Mode`): none where the content is only read, so paper
draws all of it as it is. A builder draws what is not written in as it means to — Word half as strong — and fences it off
(`LayoutBuilder.Fence`): drawn and pressed as it is, and answering what it says two presses mean, but with no place in it for a caret, so
nothing in it is picked out or written in; a tree it puts down offers none either. Two presses on it go into its way of writing
(`LayoutVerbs.Enter`), which the engine does — laying the content again, its laying kept only in the way it was laid (`LaidUnit.Mode`) — and
the caret goes down where they landed.

**What the host says that the source does not** — where pictures are found, how links look, what diagrams are bound
against — is the engine's `Inputs` (`ContentInputs`), and what a language's stages read. Setting them, or `Forget`,
says that nothing laid before is to be set down again as it was.

**What is slow is never waited on** (`ContentEngine.Slow`). An `ISlowStage` is the engine's to run, never a language's. The
content is laid without what it finds first — or with what the stage can say meanwhile (`Meanwhile`) — the engine starts
the work and keeps what it comes to by the language, the stage, the characters and what else the stage says it turns on
(`Basis`: for code, the version of the reading and where the unit stands in it), a few hundred deep, and says so when it
lands (`Reread`). Work a stage says takes turns with something (`TakesTurnsWith`: for code, the reading, each version of
which is parsed from the last) is done a piece at a time, the newest asked for first, so a reading typed in asks again with
every keystroke without holding a thread per keystroke, and the version shown is found before the versions it replaced,
which then answer at once that they are not worth finding. Whatever shows the content moves to its own thread and lays
again what waited on it (`RelayLanded`): each unit that asked, worked over or laid again where it is next laid — and each
unit what it found reaches, where it says it reaches further (`ISlowFindingReaches`) — and nothing else; work that came to
nothing, or landed only for units read again since, lays nothing. A unit whose laying no longer stands keeps the height it
was laid at until it is laid again (`StagedUnit.LaidStale`), and is laid again only where it is wanted, so what is laid
follows the screen: work landing for a unit the reader has scrolled away from waits until the reader comes back.

**Paper is a showing of its own.** Whatever a surface shows prints through one printable, the engine's (`ContentPrint`, which
`NexaTextSurface.Printable` makes from the version shown and what the surface shows it with), in whatever language it is written.
Nothing is laid when it is made. It is laid once the printer says what sheet it prints on, by an engine of its own made for paper —
read-only, nothing slid, in the printer's medium — kept for as long as the printable is, so a sheet of another size works nothing over
again and only lays it again. What is laid is cut into sheets from its layout tree (`PaperPages`): a piece its builder says is a page of
its own (`LayoutBuilder.PageOn`) is a sheet of its own, drawn whole and as large as the sheet holds it, centred; what flows is cut where
nothing is cut through, each sheet a stretch of the one long laid page inside the margins, with its number under it. Content whose
reading is pages (`ContentLanguage.Paging`, a PDF's) is laid a page at a time instead (`PagedSheets`). Its language says how many pages
there are and where each is written, from what it keeps of the whole reading — the one the engine showing that version worked out, where
one did (`ContentEngine.KeptSyntax`) — so nothing is read to count them; each sheet the printer asks for reads its page alone, works it
over and lays it by the language's builder, and is let go of for the next, so a long document holds one page at a time. A page drawn
before something its host was bringing had arrived (`ContentLanguage.Unsettled`) waits for it (`ContentInputs.SettledAsync`) and is laid
again, for as long as something arrives. Paper keeps the last pages asked for (`ContentPrint.PagesKept`): one for a printer taking its sheets
in order, more where the same pages are asked for again. The same sheets serve anything but a printer — a picture of a page is its sheet
painted at a size, and what a page draws is the page worked over and laid nowhere (`ContentPrint.WorkedOver`) — on a thread of the
document's own (`PaperThread`), one request at a time, since an engine lays on one thread: so a page pictured, printed or read for what it
draws is worked over and laid by the one engine path, and never by the window's thread.

## 9. Editing

Everything the reader does reaches the engine as one `ContentInput` (`ContentEngine.Input`): a key, text typed, a
press, a drag, a release, a sideways turn of the wheel. A window's keys and a test's are the same input by then, so what one does the other does. The
element only turns the pointer's pixels into the content's units and says when a move has gone far enough to be a drag.
No key is the surface's: the clipboard's and the page's go to the engine like every other, and where a page key means
nothing to the content the engine asks back for a page, which is as tall as whatever shows it.

**Who answers a key: two walks, and nothing is tracked.** From the piece the caret stands against, up the layout tree
to the first piece drawn from a part of an AST (through anything standing for one — `IStandsFor`); from that part, up
its own AST to the root, whose `BlockNode.Language` names the language (`ContentLanguages.WrittenIn`). Every AST is its
own and only the layout is one tree, so nothing has to be remembered to know which language a key is in.

The engine hands that language's `Editing.OnEdit` a `ContentEdit` — what was done (`EditKind`: typing, pasting,
settling, breaking on Shift+Enter, erasing, deleting, tabbing either way, inserting, choosing on a ribbon, dropping
what is picked out), the text, the piece, the part and the root — and the handler answers with a `ContentChange`: the
stretches to write over, where the caret goes, and what is shown as written. The engine makes it and lays the content
out again (`ContentEngine.Edited`). A null answer leaves the key to do what it does anywhere; a key taking back
characters still stops at the edges of content in another language, and takes the whole construct once nothing is left
inside.

**A handler names what the reader meant; the parser spells it.** Where a change is about meaning rather than
characters — a paste into a label — the handler names the part and the words (`ContentWrite.Words`) and the parser
makes them safe for that part (§3). A handler that concatenates syntax is doing the parser's job in the wrong place.

**Whatever the edit came to, the whole content is read again from its source.** An edit to the AST is provisional — the
stages do not re-derive themselves underneath it — so it prints, and what it prints is parsed and laid again. An edit
against a part knows what it touched, so trouble afterwards is blamed on the keystroke that caused it.

Offsets are the document's, because a language is laid at the offset its source starts at. Space and Enter both arrive
as settling, so a formula settles what is half-written where a document starts its next paragraph. Markdown writes
typed markup behind a backslash, continues a list on Enter and joins two paragraphs on backspace (`MarkdownEdits`);
LaTeX spells a command as itself and settles it on Space or Enter (`LatexEdits`); every diagram has a handler of its
own (`<Type>Edits`, named by its language entry), which escapes what a place cannot hold as it is typed and leaves every other key to do what it
does anywhere.

**A right-click asks the same language.** The engine walks from the piece under the pointer as it does for a key and
asks that language for its mini ribbon there (`ContentEngine.Asked`, answered by `Editing.Ribbon` with the piece, its part
and the root). What comes back is controls, each with the language's own callback (`MiniRibbonControl`): a button pressed
(`MiniRibbonButton`), a choice among options, the one in force marked (`MiniRibbonChoice`), and a value typed or picked
from a list of the usual ones (`MiniRibbonEntry`). Nothing of it is in the layout tree, which says only what a press on a
piece means. `DiagramRibbon` only draws them — what sets something on one row, what is done at once on the other, every
list dropped down from a button — and hands back the control's callback with the value it was used with; the engine runs
it against the content as it stands then and applies what it answers (`ContentEngine.Used`). The clipboard's ways — cut and copy what is picked out,
paste at the caret — are the engine's to offer and to do, since only it knows what is picked out and the clipboard is the
host's; the language says only which of them apply where the right-click landed (`Editing.Clipboard`). One with no edit handler
writes nothing but characters and allows them all; one with a handler says place by place, because a copy is almost always
right but a cut may take away what holds its content together and a paste may land where only some of it can go.

Markdown's own offer is Insert: every language that names a block to start from (`ContentLanguage.DisplayName` — read
as it is shown, in the window's language, while the invariant `Name` keys the offer — `Icon`, a Fluent UI System Icons
name, and `DefaultBlock`, gathered by `ContentLanguages.Insertable`) is an option of one choice, its icon dropped down from the
ribbon's one Insert button; choosing one writes its block after the block the
ribbon was opened over, the caret on its last line (`MarkdownEdits`). The surface adds nothing to the ribbon of its
own. Paste is the engine's: it asks whatever shows the content for what is on the clipboard, since a clipboard is the
application's, and hands the words to the language the caret is in as a pasting edit. What a copy holds is the engine's
too — only it knows what is picked out and what language that was written in, so a whole block copied carries the picture
it draws where its language says one is worth keeping, whether it was Ctrl+C or the block's own corner that asked.
While whole pieces are chosen — a slice, a node — there is no caret (`ContentEngine.ChoseWhole`).

**A move is its own seam.** Carrying what is picked out and letting it go somewhere else is the engine's gesture — the
press, the drag, the content laid out as it would read after the drop, and letting go settling exactly what was on
screen (`ContentEngine.Moving`, `BuildPreview`, `Release`). What it comes to by default is the characters carried,
emptied from where they were and written in at the drop, which is right for everything whose source is what a reader
sees. A language says otherwise through **`IOnMove`** (`IContentLanguage.OnMove`), which decides both ends, since the
layout knows neither — where a press began and where a drop landed are only pieces and the parts they were drawn from.
Every press is put to it (`Lift`, told the piece, the part and the point), and it answers explicitly: what is picked out,
carried as the engine carries it (`ContentLift.Selection`), or a carry of its own (`ContentCarry`) that this press alone
picks up, with nothing picked out first — a packet's field by its box, or the end of one — and whose `Pointer` is what the
pointer shows over where it would be taken from, asked only as the pointer arrives on another piece. Wherever the carry goes it is told what is carried and
where it is being let go (`ContentMove`: the stretches or its own carry, the piece, the part and the point) rather than left
to work either out from the selection — because the case that needs it is the one where what is carried stands for a place
in a structure: a slice of a pie, a column of a matrix, a field's end. A carry of its own is let go only in its own content,
and is asked at every point it crosses, the content laid out again only where the answer changes. It answers with a
`ContentChange` like every other edit, so there is still one path from a gesture to the source. Text arriving from outside is an edit rather than a move, and
stays one (`EditKind.Dropping`, `ContentEngine.Brought`).

**The rest is shared and comes with the element.** Shift chooses from where the choosing started and Ctrl adds or takes
back what is pressed (`NexaTextSurface.BeginPointerSelect`); up and down go to the nearest line with somewhere to stand,
at the place nearest the column (`LayoutQuery.StepVertical`); Ctrl+Left and Ctrl+Right go to the next start of a word, a run
of punctuation or a line, and Ctrl+Backspace and Ctrl+Delete take that much out, each a step of its own (`ContentWordEdges`);
Shift+Delete and Shift+Insert cut and paste; undo takes back a stretch of writing, each step the change it
wrote and the change that takes it back (`EditHistory`); the pointer is a bar only over what can be written in
(`LayoutQuery.Writable`). A block's corner offers what its language says (`Editing.Corner`): code no
picture of itself, prose no corner at all. A language that implements any of these itself is off-spec. Ctrl+B and Ctrl+I are
the other way round: strong and emphasised are a language's to say (`EditKind.Emboldening`, `EditKind.Emphasising`), so
markdown wraps what is picked out in its marks and code and plain text, which have no way to say either, write nothing.

## 10. The element and the surface

`NexaTextSurface` is the one control a page hosts, as many times as it shows content: it holds the bars that scroll the engine's
view, the focus, and what a search turned up, and answers what the engine asks of a control — a copy to be put on the clipboard,
what is on one, a picture of a block, a page. It makes its engine the first time it is told the language its content is written in
(`NexaTextSurface.WrittenIn`), handing it everything it was told before that, and keeps it: a page talks to the surface, never to an
engine. Reached before then, or shown in a window without a language, it throws — and `NXUI002` holds every view to naming one.
Inside it a drawing child of its own, with nothing a page can reach, paints what the engine holds and hands it the pointer.

**The view of the page is the engine's.** The engine decides what to read and lay from what is on screen, holds the reader still
while what stands above them comes to its height, and brings a place onto the page — so where the view stands is its to keep too,
in the content's own units (`ContentEngine.View`). Content that scrolls itself is drawn on an element only as large as the view,
measured from where the view stood when it was painted; the bars, the wheel, Page Up and Down, a caret moving and a line gone to
all move the engine's view, and the element only draws it. This is not a nicety: drawing takes its places in single precision,
so a line millions of pixels down a long document, handed over where it stands on the page, comes out somewhere else — or, past
about ten million, not at all. Measured from the view, nothing drawn is ever more than a screen or two from nought. A move within
what was painted round the view slides the picture, a screen at most, and paints nothing. Content shown whole inside something that
scrolls it — a reply in a conversation — has no view of its own, and is drawn where it stands.

The engine keeps the content as it is being written — the document, the caret, the selection, what was written so it can be taken
back, and the laid tree — and makes every edit to it. The document is one immutable version per edit (`ContentDocument`): an edit is
a `ContentChange` made to a version, and the version it makes knows the change both ways, so what is kept to take an edit back and
what whoever shows the content is told both read what changed rather than comparing two documents. It knows where every line
starts (`LineOf`, `OffsetOf`), so going to a line, and saying which line a place is on, asks the document rather than reading it
(`MarkdownFind.Line`, `NexaTextSurface.GoTo`): a line far down a long document is found as quickly as the first, and laid there. It also lays out the buttons in the corner of the block
the pointer is over, since only it knows both where the block came out and what its language offers
(`ContentEngine.Corner`), and a press on one is a press like any other. The element paints all that and says where the
reader is.

**The document is the page's, and holds itself.** A page hands the surface an `EditedDocument` (`NexaTextSurface.Document`):
a plain object, with no control in it, holding the version the document is at, what was written so it can be taken back, and
whether it differs from what was last saved. The surface's engine writes in it and the page reads from it — `IsDirty`, `Changed`
with the change itself, and the characters only when it saves them (`WriteTo`). Nothing hands the text back to the page as it is
written. A page that only shows text binds it through `AsEditedDocument`, a document of its own for each text; a page loading or
writing on the reader's behalf calls `Load` or `Write` on the document, and the engine takes the change up, carrying the caret
through it; another view of the same document — the raw half beside a rendered one — is a second surface holding the same
object, so what is written in either is taken up by both and taken back from either, with one history between them, and the
text is held once. Being a plain object, the document, its history and whether it was saved stay where they
are when what draws them does not.

**A file the size of the disk costs its table of blocks.** A document can stand over a file rather than hold it
(`ContentDocument.Of(ContentFile)`): a `ContentFile` is scanned into blocks of about 64 KB, each cut where a character starts,
keeping for each where it lies and how many characters and line breaks it decodes to — so the document's rope is made of leaves
that name blocks, and nothing is read to make it. Reading decodes only the blocks read and keeps the last few dozen; an edit
cuts a leaf into a stretch of the same block, and what is written is held beside it. The file is opened to be read and shared
with writers — a log goes on growing under it, and `Scan` takes up what was added. An `Editable` one is kept as it was
scanned on its first edit (`KeepForEdit`), once it is known to still be that: its bytes copied into memory where memory
allows, at most 256 MB, so other programs may go on writing the file and the document reads none of what they write, and
held against other writers otherwise. Where a `ContentFile` reads its bytes is a `ContentFileBytes` — the file through a
handle, or the copy — with the same bytes at the same offsets, so the block table serves either. A save holds the file only
while it writes it (`FileHold.ForSave`), refusing to write over another program's change unless told to, and over a file
another program is writing at all. A `ReadOnly` one, a log, is never kept.
Encodings whose characters can be found the start of from their bytes alone — UTF-8, UTF-16, UTF-32 and the single-byte ones
(`ContentFile.Reads`) — are read this way; a file in any other is read whole.

A long edit never becomes a string either. What a long stretch held as a rope is written over is kept to be written back as a
stretch of the version it came from (`ContentWrite.Held`), sharing its leaves, and a stretch written that is held so goes into the
rope as those leaves — so taking out half a file and taking it back costs the paths cut, and its length is known without reading it
(`ContentWrite.WrittenLength`). The history counts only the characters it holds in memory (`ContentRope.HeldCharacters`). A
document nothing has been written in takes up what another program added to its file (`EditedDocument.Grow`, told as `Grown`),
with nothing to take back; growing at its start lets the steps go, since every offset they name has moved. Saving
(`ContentFile.Save`) writes the whole document to a file beside the one it replaces and puts it in its place, then holds the same
characters over the file just written (`EditedDocument.Rebase`, told as `Rebased`): a version made from the last by a change
writing nothing, so every view, mark, anchor and step carries straight across without comparing the two.

**Text and code are read where the reader is.** A language whose every line start is somewhere its windowed parse can start
(`ContentLanguage.ReadsFromLineStarts`) need not read everything before what it shows: its reading holds what it has not come to as
stretches skipped (`ContentUnit.Skipped`), each only a width, and reads into one where the screen, the caret, what is picked out or a
jump reaches (`ContentUnits.ReadInto`) — from a line with something written on it, as every unit starts. A stretch skipped stands as
tall as its lines, counted from the document without reading them (`ContentLanguage.LineHeight`); once a few hundred units are read,
those farthest from the screen are let go of again (`ContentEngine.LetFarGo`); and a change into a stretch skipped reads nothing. So a
file the size of the disk costs what is near the reader, a jump to its end reads its end, and the background has nothing to read.

**A file longer than one document is shown through a window** (`ContentFileWindow`): a document over at most half a billion
characters of it, which moves as the reader does (`MoveTo`, `Reach`). Before and after the window lie stretches — the file's own,
only where they lie in it, or what was written while the window was over them, as the document it came to — and moving the window
is one change to its document (told as `Moved`): what leaves it cut away and kept, what comes into it written in as the leaves it
was held in, so views, marks and anchors carry through it and nothing written is lost. There is one history, in the file's offsets:
every step keeps where the window started when it was written (`EditHistory.Origin`) and is shifted by however far the window has
moved since, and taking back or writing again a step outside the window first moves the window to it (`EditedDocument.ReachUndo`,
which the engine asks before it takes a step back). Saving writes every stretch in order — the file's own a block at a time —
beside the file, and the window then stands over the file just written with every step kept.

**So is a view of it.** Where the caret is, what is picked out and which lines are on the page are a `ContentEditor`, as
plain an object as the document, which a page holds beside it and hands the surface (`NexaTextSurface.Editor`) — or the
surface makes one of its own. The engine showing it is its view (`IContentEditorView`): what the page asks — put the caret
there, pick that out, write this over it, bring line forty half way down — goes to the engine and is made as a key is made,
and the engine says back where it now stands (`ContentEditor.Stood`), so the editor stands wherever the engine does and says
so once (`CaretMoved`, `SelectionChanged`, `Scrolled`). With nothing showing it the editor makes what it is asked itself, and
a line asked for waits for something to show it, so a view-model drives it, and is tested, with no control at all.

**What is written is the parser's to say.** Nothing but the parser holding a source reads its characters: the editor, its folds,
the margins' line numbers and fold marks, the marks laid over the screen, go to line, a copy, find and the screen reader's text
pattern all ask it (`IWrittenSource`, which `SourceParser` is) — how long it is, its lines, a stretch of it, where a word ends,
the places a query finds and where they went after a change. The view hands it out (`ContentEditor.Written`, the engine's
parser); with nothing showing it, the editor asks a parser of the document read as plain text (`SourceParser.Plain`). A find
holds only places and the version they were found in (`IWrittenSource.VersionWritten`) and asks the parser to find them again
or carry them, so the characters a change wrote over are compared only by the parser. The file a long page stands over is read by
what holds it (`ShownFile`, `ContentFileWindow`, `FileFind`), which is that file's source. A place
held in the document — a fold's ends, a mark, a bookmark — is a `ContentAnchor` (`EditedDocument.Anchor`), carried through
every change and every step taken back before the change is said, by the one rule every place is carried by
(`ContentChange.Carried`): what is written in front of it pushes it along, and a stretch written over that holds it leaves it
at the start of what took its place, or at its end where it leans after. The document keeps its anchors in blocks of a few
dozen, each with a shift of its own, so a write moves the ones it touches one by one and every block after it by one sum.

**What a host draws over the content is marks, never ink in it.** A view holds layers of marks (`ContentEditor.Marks`,
`ContentMarkLayer`): what a search found (`FoundMarks`, a layer every view has), each level a log line is at, the lines a filter
leaves out (`LineMarks`). A mark is a wash or a line round characters, a wash or a veil across every row of a line, or a bar under
them, and names the theme token it is inked in, resolved when it is drawn — never a colour, except a bar under a colour the
document itself writes. A layer is asked only about the stretch painted round the screen (`ContentEngine.MarksNear`), and
nothing before a screen is known, so marking every line of a long file costs a screen's worth. The lines of that stretch are
sliced once for every layer (`ContentMarkRequest.Lines`), and what more than one layer works out from a line — a log line parsed —
is worked out once for them all (`LineReading`, `ContentMarkRequest.Read`). A layer is carried through every change before the
change is drawn, so a mark stays over what it named; and it says when it changes, which is a repaint and nothing else. The line
the caret is on can be washed too (`NexaTextSurface.HighlightsCaretLine`). Nothing marked changes what is laid: recolouring the
characters themselves is the language's, from its stages.

**Every page searches through one search** (`ContentFind`), which the page drives and only adapts to its own words. Over the
lines of a file a page shows (`FileFind`, through `ShownFile`, so a window onto a file too long for a document is searched as the
whole file) it reads a line at a time off the page, finds the lines a query (`LineQuery`) finds, marks the query's matches on the
lines drawn and no others, steps from the line looked at or from the caret, narrows to lines chosen, and runs again once writing
pauses, the reader kept on the match they were on. Over a document held whole (`PlaceFind`) it finds a place at a time — by a
query the parser asks of each line, found again after an edit only on the lines it touched, or by a finder reading what a page
draws — and is found again when the page says the document has come to read. The Text and log viewers, the code editor, the Markdown page and
the surface all drive it.

What happened is the engine's to say, and the surface says it again to the page as routed events: `SourceChanged` (what
changed, and whether it was written, taken back, put there or loaded), `Selected` (what is picked out — words, a note, a box in
a flowchart, each with the language it is written in and the name the drawing knows it by), `DoubleClicked` (the same,
said of two presses rather than one), `PreRender` (laid out, not yet shown) and `LinkNavigate` (a link out of the
content, handled where the page took it).

**What a press comes to is the page's.** The content says what was pressed and how often; it cannot know that opening
a module costs a tab while following a link costs nothing, so it decides neither. A link is the one exception, and
only because a link says in its own syntax that it leads somewhere: one press follows it. Anything else — one press
picks a thing out, two say so again — is reported and left alone, which is why a page that wants a node pressed once
to select and twice to open needs no say from the renderer at all.

**A whole document is one element** — the prose, the diagrams and the tunes are pieces of one layout tree, so a drag
runs from a word into a chart with nothing forwarding gestures between controls.

**A run of text is one piece with a place between any two of its letters** (`LayoutWords`): it answers which letter a
press landed on, where the caret stands and what a selection covers, from the text it was set with. A run says whether
what is drawn is what was written, which is what makes a caret possible in it, and whether pressing it shows what was
written — a number set to two places, a title without its quotes. A run saying something *about* the source without
showing it — the share a slice takes — is neither, and stepping never stops in it.

**A block keeps the picture it was painted as** (`LayoutKept`), so a keystroke paints the block typed in and a caret
blinking paints nothing. Only the blocks near the screen are painted (`ContentEngine.OnScreen`), and a tree put down whole
that stands nowhere near it — a unit, a line of code — is not gone into. A picture is held only while something draws it:
what the page is drawn as holds the pictures on it, and the picture of a block scrolled far away is let go without anything
going looking for it.

## 11. Speed

**A change is read again from where it was written.** Every reading is units (`ContentUnits`): one unit for content
read whole, units of about 32 KB (`StretchLength`) for one as long as a unit or more (`WindowedFrom`) — so what a keystroke
works over and lays is never much more than a unit, however long the reading — at every depth, since a body is windowed by
its own length. The units are indexed by width (`ContentIndex`), so where one starts is the widths
before it, and text written before a unit moves it without anything in it being rewritten. A change names what it wrote
(`ContentChange`), and the reading is read again from the unit it fell in — from the unit before, where it fell on its
unit's first line, since a block's first line can change what the block before it is — on until a unit stops where an
old one started, moved along, in the state that one began in: from there every old unit reads as it did and is kept
(`ContentUnits.Edited`). An edit that reshapes everything after it — a closing brace, a fence left open — simply reads on
as far as it reaches. `WindowedReadingTests` holds every sample, read a unit at a time and written in, to the same
document read whole.

**Written inside a body, nothing of the reading holding it is read again** where the holder's language says the body
still ends where it did (`IBodyBounds`; markdown says so for its fences): the unit holding it stands for more or fewer
characters, and the change is written into the body's reading, which reads again only its own units the change reached —
and so on down. Where a unit holding a body is read again, the body's reading is carried to the holder that comes back in
the same language at the same place, the change mapped through: kept as it was where the change missed it, written into
where it did not. Each version of a body is another object, but the same body to whatever shows it
(`ContentBody.Continuity`), from the version first read through every one carried on from it. A document holding readings nested three deep, written in at every unit boundary and every line of
every level, reads (`WindowedReadingTests`) and lays out (`WindowedLayoutTests`) as the document it became does read
whole.

**Only what the reader is near is laid.** Every unit read stands on the page at a height: the one it was laid at, where a
laying of it stands — kept while the unit is read, on screen or not — and otherwise the height its language says it comes
to without laying it (`ContentLanguage.UnitHeight`; code says it exactly, a line height a line), or its characters at the
height a character of what is laid comes to; what is not read yet stands the same way. So the page is as long as the whole
document from the start. Each laying out lays the units the screen and a screen either side of it reach, the caret's and
the one either side of it, each end of what is picked out and wherever the reader went (`ContentEngine.Uncover`: a place
found, a deep link, a line gone to), at the places the heights put them, and goes on while that moved what the screen
reaches. A jump to the end of a document lays its end and nothing before it. **What the reader is looking at stays
still**: the first unit laid on screen holds the page, and where laying changes the height of anything above it — an
estimate becoming a height — the engine says how far it moved (`Shifted`) and the surface scrolls by as much, unless the
page is on its way to a place brought onto it (`ScreenMoving`). The background reads what is not read yet and works every
unit read over on its own, with nothing a host said, for what it says to the rest of the document (`UnitFacts`: its
outline entries and what it defines), so the outline, the names headings answer to and what a link names reach the whole
document, not what happens to be laid.

**Working over and laying are a unit at a time** (`ContentEngine.Stage`, `Composed`). Each unit laid is worked over by its
language's stages from its own tree — offsets its own, the showing standing where the unit starts — and laid on its own from
a reading of it placed there; both are kept, the working over while the unit's tree, the style, whether it is written in,
the stretch shown as written within it and the inputs stand, and the laying while the room, whether it is only read and the
folds reaching into it do. What is kept of a reading's laying — its units worked over, where each stood and which stood
laid, a character's height — is kept on the reading's window (`ContentWindow`), the same window from one version of the
content to the next; every method that lays stays in the engine and takes the window, and it lays in whatever medium the
engine is handed (`ILayoutMedium`), naming no UI toolkit. What is laid is a document piece holding a mount for each unit
laid (`LayoutMount`), each where the heights above it put it and shifted to where its unit now starts, its parts restated
only when asked, and the gap at each seam between two laid units said by the language from the blocks either side
(`ContentLanguage.Seam`, from what each unit laid says it began and ended with: `Laid.Ends`); the units not laid leave room
for their estimate. Content read whole is one unit, laid as it always was.

A tree that puts trees down puts its caret places together from each mounted tree's own, worked out once and kept with that
tree (`MountedList`): a tree made only of mounts, with what its top offers, and a tree with pieces of its own among them —
a block holding a fence's lines — with its own pieces' places, one after another by where in the source each stands
(`LayoutTree.Among`), the whole gathered afresh only where something of its own stands inside what a mounted tree stands
for. The first place below a height, and the last above one (`StopBelow`, `StopAbove`), are asked of where a tree's places
stand (`PlaceSpans.FirstBelow`, `LastAbove`), going down only into a tree whose piece reaches that far, so the screen's edges
cost the trees down to them and never a list of every place. A mount and the top of
the tree it puts down are no pieces any question of the layout meets, but the top is drawn as it was laid — where it
stands, how it is painted and the picture it keeps — and where a caret may rest at its edges is its tree's: painting, and
gathering places, walk what a piece holds as drawn (`LayoutPiece.DrawnChildren`), meeting each mounted tree's top, where
every other walk goes straight through it. A block that puts trees down keeps no picture of its own; the trees it puts down
keep theirs, so only those near the screen are painted, however much the block holds.

**A body read a stretch at a time is laid a unit at a time too** (`ContentEngine.BodyLaid`). Its parser is the holder's: the
parser holding the source the body is written in makes it, keeps it against the body through every version of it
(`ContentBody.Continuity`), and tells it what it now reads (`SourceParser.BodyParser`), as it says where the body's own
characters stand and hands them out as a document of their own (`BodySpace`, `BodyCharacters`) — the engine reads a body only
from that. The engine keeps a window over it, kept against the body the same way and read from whichever parser holds the
source now, laid by the same methods as the content's: its
units worked over in its own characters and placed in the document through its space, a container's marks put back unit
by unit (`ContentNested.Spliced`), and put together into a tree as tall as all of it — exact for code, estimated for prose
— that its holder copies in: that tree's top, which stands for the whole body as the top of a body laid whole does, and a
mount for each unit laid, so none of what the units hold is copied. Where the content is laid where the reader is, only the
units the screen and a screen either side reach are laid, going by where the body stood on the page when last put down
(found from its units' mounts), with the caret's, each end of what is picked out and wherever the reader went; laid whole,
every unit is. When more of a body is to be laid, the block holding it is laid again and the rest of its unit set down as
it was (`Unlay`), up through every body holding it; a slower reading landing for a unit of a body lays it so too.
`Uncover` and the still point reach into a body as they reach into the content: a place inside one is laid only where the
body's unit holding it is, and the first unit laid on screen of the innermost body the screen is over holds the page still.
What one unit says reaches the others through the engine, never by one unit reading another:

- **what it defines** — each unit's stages say it into link targets of their own (`LinkTargets(document)`), gathered from
  every unit read into the document's in order, again only where a unit now says something else; every name and kind a
  unit's stages ask about is remembered with its answer, so a definition that comes to mean something else works over
  again only the units that asked about it;
- **what its blocks come to** — gathered into the outline (§8) from the unit's own worked-over parts; a unit kept keeps
  what it said, and only the names the change reaches are numbered again;
- **which diagram is which** — counted unit by unit from the units' read trees, so what the reader opened in each stays
  with it.

The document read as blocks is its units: what asks for the block at a place asks the unit holding it, worked over then
where nothing has laid it. What spares a unit laid again is reuse inside it, keyed on identity and on what the parser says
it read again, never on a guess about what an edit touched:

- **A block written as it was is read as it was.** Every block of a markdown reading is an origin its pieces count from,
  saying no place of its own, and so is what stands between blocks, so a block stands for itself wherever it now stands. The
  reader keeps, for each block a reading could start at, what stands in front of it on its line (`MarkdownRead`). Read again
  after a change (`MarkdownReading.Again`) — by the parse the engine keeps per document (`MarkdownParser.Parsing`) or a unit
  told what it was read as — it starts at the nearest such block before the line the change starts on, joins on to what it
  read before once it stands past the change where a block it read starts the same way, and says which blocks it read again.
  A block it reads again written exactly as last time beside the same definitions is the very block it handed out then,
  finished (`MarkdownBlocks`), and the change names only the pieces that now say something else — so a keystroke reads and
  walks only the block it was typed in. `MarkdownRereadingTests` and `RereadingTests` hold such a reading to the same
  document read from nothing.
- **A block that reads as it did is laid as it was.** `WithUnchanged` says which of a unit's blocks are one a unit it
  replaced had — handed over as those units leave (`Leaving`) — the same characters *and* everything worked out about
  them, so a paragraph whose link was defined again elsewhere is not the same. What the builder laid for such a block
  (`LaidBlocks`, by where the block comes among the unit's parts) is set down again, only what its pieces stand for moved
  along by the amount the edit moved everything after it. A block shown as written is never kept. What a block means on the day it is read — a Gantt
  chart's today — is part of its reading, so it is laid again when it is read again. `LaidBlocksTests` holds every
  sample, typed into and taken back, to the same source laid from nothing.
- **A stage's work on a piece read as it was is kept where the stage asks** (`StageMemory`). The engine holds one for each document
  and hands it to the stages with the showing (`ContentShowing.Memory`) and to the edit handling with the edit (`ContentEdit.Memory`),
  and decides nothing with it. A stage keeps what it made of a piece by that piece, the same object, and what else that turns on — a
  count carried in from the pieces before it, the facts the document's other parts say — and finds it again when the parser hands back
  the same piece (§2, origins); the edit handling forgets what an edit reaches beyond the piece it writes in. What a stage keeps goes
  with the piece it was made from, and a stage that asks to keep nothing costs nothing.
- **What changed is told, where what made the tree can say** (`SyntaxChange`). A parser that read again only what a change
  reached says which runs of which node's children it made again, by the way down to them, and what the change is in its
  language's own words (`ChildChange.Kind` — the docx parser's `DocxChange.Characters`, only characters between tags
  written). Each stage is told it with the tree (`IAstStage.Run(tree, change)`) and follows it from what it made of the tree
  before (`StageMemory.Staged`): it works over only what the change reached and says in turn what it changed, or hands on
  none where it cannot say — a count carried on otherwise, a note numbered again — and every stage after it works its tree
  over whole. The builder is told it with the reading (`ContentReading.Change`). An OpenDocument's stages follow it down to the
  text's blocks and work each block it reached over whole (`OdtFollowing`). RTF is formatting as a state rather than a structure, so
  its reader keeps, for each block it reads, what a reading starting there starts from — wherever nothing but the groups round the
  text is open — and each block is an origin its pieces count from: read again, it starts at the nearest such block before the
  change, joins on to what it read before once it stands past the change where a block it read starts in the same state, and says
  which blocks it read again (`RtfReading.Again`). Markdown's stages follow it block by block: what the document defines
  (`WithTargets`), the links by name and abbreviations read by it (`WithReferences`), the headings (`WithOutline`) and the pictures
  found (`WithImages`) are worked out again only for the blocks it reached, and every name or picture a block kept asked about is
  asked again — so whoever keeps what the stages made knows still what it turns on — and where one is answered otherwise, the tree is
  worked over whole. `DocxRereadingTests`, `OdtRereadingTests`, `RtfRereadingTests` and `MarkdownRereadingTests` hold what a parse
  says against what it read, and `DocxKeptStagesTests`, `OdtKeptStagesTests` and `MarkdownRereadingTests` every stage's following
  against its tree worked over from nothing.
- **A Word document lays only what a change reached and what the reader reaches, and pours its pages again only from where
  it landed.** A table is laid
  as its rows (`DocxTableLaid`): a row written in is laid again in the columns the table has, every other row kept, and the
  paging puts the rows down one by one. A block kept is put down as it was laid, and what it names is found in the reading
  as it now is only on a page a reader reaches (`DocxPlaced`, `DocxBlockAt`). The pouring is kept (`DocxPoured`): the pages
  before the one holding what stands just before the first thing poured otherwise are taken as they were, and the pages after
  it from the first page that starts as one of them did, after everything poured otherwise. The body's blocks are flowed
  again only where the reading's change lands (`DocxBuilder.SectionsFollowed`): each section's blocks are spliced through
  the change and the blocks after it moved along (`DocxBlockAt.MovedBy`), each standing in the body as the laying finds it
  (`DocxBodyAt`); a change touching a paragraph that ends a section flows the body whole, and laid again for a reader who moved,
  nothing written, the sections and the pouring are the very ones laid before. A block nothing laid before is laid only once the
  pouring comes to it (`DocxFlowBlock.LaidBy`), and the pouring stops before the first block of a page starting past what the reader
  reaches, every place the reader names behind it, never short of what the kept pouring poured (`DocxPaging.Enough`); poured on from
  where it stopped once the reader comes past it, the blocks it has not come to leave room for about as many pages as they come to,
  counted with the pages for a page count (`DocxBuilder.PagesUnpoured`). The pages are put down sixteen at a
  time (`PageRuns`), each run a tree of its own, mounted at its first page's top: a run holding the same pages at the same
  heights, in the same paper, with none of them put together this time, is mounted again as it was. `DocxKeptLayingTests` holds a
  document typed in to the same document laid from nothing, and `DocxKeptLayingCorpusTests` real documents
  (`NEXAFLOW_DOCX_TYPED`).
- **Slow work is never waited on** — see [§8](#8-the-engine).

## 12. Adding a language

1. A parser producing `ContentNode`s under R5 and R6, with kinds of its own, naming the language of anything written
   in another one — and spelling, for the write half, whatever an editing handler will ask it to write.
2. The stages it needs, each keeping the characters it was handed (R10), each saying what it worked out in the
   language's own nodes where that is what it is for (R7).
3. A builder that walks a `ContentReading` and lays out a layout tree of its own shape (R1), every piece carrying the
   part it was drawn from or nothing (R2), using no offsets (R13), asking `Nested` at the sites where it chooses to
   support nested content (R14).
4. A `ContentLanguage` describing the three, in the `ContentLanguages` table — and, where a key means something other
   than its characters, an `IOnEdit` offered through its `Editing` (`EditedBy`).

The caret, selection, choosing, undo, the clipboard, search and painting come with the element.

**A language is the unit, aggressively so.** Languages that share a parser, stages or a kit of drawing are still a
language each. Every Mermaid diagram is one, answering to the words its header is written with, and told apart by its
builder. So "where does the special case for diagram X go?" has one answer: X is a language.

`mermaid` is a language too, and the smallest: its parser reads no further than the header and holds the whole block as
written in the language the header names (`MermaidFenceParser`), and its builder hands back what that lays out as its
own, so nothing of it is drawn, found or picked out. A header naming no diagram is its parse error, marked on the
keyword.

The ones that ship are `Languages/Shipped`; `ContentLanguages` is the one table of them. A document is the engine's own to read
(`ContentLanguages.MarkdownLanguage`), so nothing in the table answers to `markdown`, and a block fenced as markdown inside a
document is shown as it was written.

## The languages

### Markdown

**A document is a list of blocks, and each block is its own content.** `MarkdownParser` reads in two passes: where each
block starts and which it is, and which language every fence and formula is written in — CommonMark's block algorithm
with every extension the reading enables (`MarkdownScanner`); then each block in turn (`MarkdownBlocks`) — what it holds, by the reader for its kind
(`MarkdownInline`, `MarkdownList`, `MarkdownTable`, the block reader again for a quote's body), with every piece
finished as it is read: what pieces side by side make together (`MarkdownGroups` — a definition list's pairs, an
alert's marker, the display formula a paragraph of nothing but `$$ … $$` is) and the line ending closing a block's last
line (`MarkdownClosingLines`). A kind nothing reads is shown exactly as typed. A reader also records what the
characters do not say — a column's alignment, the squares a cell covers, which alphabet a list counts in and whether it
is loose — as derived parts.

A block's reading is a function of its characters and what stands in front of its first line, and nothing else
(`RereadingTests`): `MarkdownBlocks` keeps each block's reading by `(lead, written)`, so a keystroke reads one block and
moves the rest along (`FurtherOn`). Nothing document-wide is resolved by the parser — what a name means is the stages'
(`WithTargets`, `WithReferences`) and the outline's (`WithOutline`, `ContentOutline`). `Checked` is the last guard: a
reading that does not print back as what it was read from
is shown as written, and the corpus tests fail on every one.

**A block's lines inside its containers (`MarkdownLines`).** A block's content is a list of line ranges in the document,
each with what its containers put in front of it — a quote's `>`, an item's indentation — **recorded, not stripped**. What
a reader reads is the ranges; what falls between them is trivia, at the offsets it already has. A tab only partly taken by
a container stays the block's, as CommonMark's virtual columns say, so its character is never split. Code is held the same
way: a fence's or indented code's body is its lines, the marks in front of each and the code's own indentation trivia
between them — so a fence written in a quote is handed to its language as the lines written in it (§6).

**Blocks (`MarkdownScanner`).** CommonMark's block algorithm: one pass over lines with a stack of open blocks. Each line
first continues the open containers it can, then tries every block start, then goes to the innermost open leaf or lazily
continues a paragraph. A block, once closed, is never opened again. **Each block kind is a rule in a table**
(`MarkdownBlockRules`) — how it starts, how it continues, what closing it does — so an extension is a rule added to the
table. Closing is where a paragraph can turn out to be something else: a setext heading, link definitions, a pipe table's
head, a definition list's term. Reading inside a container is the same scan, started inside it: the readers are handed the
block and its lead, and the scan opens the containers the lead names and reads on from there. Because a closed block is
final, `Windowed` stops at the first line past its soft length where a top-level block starts with nothing else open.

| Rule | Kind | Specification |
|---|---|---|
| quote, list, item, heading (ATX, setext), fence, indented code, HTML (7 kinds), rule, paragraph, link definition | block | CommonMark |
| front matter (first line only) | block | Markdig's YAML specification |
| `$$` block | block (a fence whose language is implied) | Markdig's maths specification |
| alert (`> [!NOTE]`) | quote variant | Markdig's alert specification |
| pipe table, grid table | block | Markdig's table specifications |
| definition list, figure, footer | block | Markdig's definition-list and figure/footer specifications |
| task box, lettered and roman lists | item facts | Markdig's task-list and list-extra specifications |

**Words (`MarkdownTokenizer`, `MarkdownDelimiters`).** CommonMark's inline algorithm, one pass left to right over a leaf's
lines, each from past what its containers put at its head, so the marks between two lines are trivia and the words read as
they would standing alone. The tokens are what the characters at one place say, whichever way the matching goes: code
spans by backtick run, autolinks and bare addresses, raw HTML, entities (HTML's named references, `MarkdownEntities`),
escapes, breaks; runs of `*` `_`, the extras `~` `^` `=` `+` and the citation's `""`, each with what it can open and close;
brackets; `$…$`. Which characters start something is one table (`MarkdownTokenizer.Starts`), and it is also what a change
written into prose is escaped by (`MarkdownParser.Rewrite`), so what goes in behind a backslash is what would be read as
markup. The matching is CommonMark's — a stack of runs and one of brackets, a `]` closed by an inline destination or a
reference label, emphasis matched inside a link as it is made and over the whole run at its end — with the extensions'
counts for the extras. A label's name, destination and title are spelled as a definition spells them
(`MarkdownLinkSyntax`), and a label is compared case-folded as Unicode folds it (`MarkdownLabels`).

**Links are made in two places, from one list.** `[words](where)`, an address in angle brackets and one written bare are
links whatever the document defines, and the reader makes them as it reads. `[words][name]`, `[name][]` and `[name]` wait
on a definition that can be written anywhere in the document, which a block read alone cannot see: a run holding such a
bracket keeps the list it was matched from — its tokens, its runs, its brackets and the names they wait on — as a derived
part (`MarkdownKinds.Delimiters`), and reads as CommonMark reads it where nothing is defined. `WithReferences` matches that
same list again with the document's labels known: a bracket whose label is defined makes its link, carrying its
definition's address and title, the brackets before it can no longer open one, and the delimiters are matched again round
the links made. One implementation (`MarkdownDelimiters`) is what the reader and the stage both run, so a link by name is
read exactly as CommonMark reads it — `*[a*][ref]` included. A run with no list, or whose labels nothing defines, is left
as the reader handed it.

**A fence is a delimiter, another language, and a delimiter**, and so is a formula: `$$ … $$` is the same shape with the
language implied, and `$x$` is that shape small, framed by words instead of by lines.

| Stage | What it works out |
|---|---|
| `WithOutline` | every heading promoted into the outline: its rank, what its words call it GitHub's way, and what it says — the outline numbering the names and answering the sections (`ContentOutline`) |
| `WithImages` | the picture an `![alt](where)` names, where this showing can find one: the bytes its page reads (`IContentPictures`), decoded by the surface |
| `WithLinks` | how this showing wants each link to look |
| `WithUnchanged` | which blocks read exactly as they did last time |
| `ShowBlocksAsWritten` | the block somebody is changing the markup of, as the characters it is written with |

**The builder sets the size of what it holds.** A formula on a line of its own is drawn half as big again as the words
round it and one in a sentence at the sentence's size, so the markdown builder hands that style with the room when it
asks for the formula. A run holding another language is measured by its inset, never broken, and sat centred on the
middle of the words. An unreadable display formula keeps its typesetting with a wave under what it could not read; an
inline one that could not be set is shown as written, dollars and all, with the sentence reading on round it.

**Words are gathered into runs, broken into lines, and joined back up**, so `a **bold** word` comes out as three pieces
rather than eleven. **A picture is one mark** in a piece standing for the characters it was written as, fitted down to
600 either way and never up; one nothing was found for draws its alt text.

**Writing a document out in another format walks its layout, not its reading.** The reading is what a document *means*;
the layout tree is what it *looks like*, and the two are not one to one: stages and builders add what nobody wrote — an
alert's colour and the word it calls itself, a list's numbers as drawn, a box ticked — and content in another language is
whatever that language drew. So the walk (`LayoutExport`, the engine's, laying out through the medium it is handed) lays a document out
read-only and walks it into a format-neutral document (`ExportDocument`, in `Nexaflow.Markdown/Export`): what each piece
*is* comes from the part it was laid from — a heading's rank and anchor, a list's counting and looseness, a cell's
alignment and span, a link's address — and what it *looks like* from the pieces laid from it. Content in another language
is its source and, where the occasion keeps pictures, the picture its piece paints (`AvaloniaPainter.Painted`, the painting *Save
as a picture* uses), so a SMILES structure in a cell is that cell's picture. A writer per format spells it
(`Nexaflow.IO.Documents`: `TextDocumentWriter`, `HtmlDocumentWriter`) and takes what it can use: HTML for a page that runs
scripts writes a Mermaid diagram as its source for mermaid.js and a formula for a typesetter, and otherwise the picture or
the code; Word, when it is wanted, knows no diagrams and takes pictures. Copying writes the stretch copied this way with
no pictures, so a diagram goes as its code; the published site writes every help page this way. The help's search text
and its list of sections are a question about words, not looks, and read the reading (`MarkdownParser.Worked`).

**Finding a place asks the source**, where the words are whole: a search reads the source and `LayoutQuery.RangeRects`
turns its offsets into places on the page, through every nested language, since each is laid at the offset its body
starts at. What is drawn as other than what was typed — an entity, a renumbered marker — says so on its run and is
found the same way. **A saved reference says what a thing is, not where it sits**
(`heading:getting-started/list/item#2`, the second item of the list under Getting Started), is followed by the engine
against the outline (§8), and lands as far as it still goes. **A link into the document is the element's**: which
heading `#notes-1` means is settled by the order the headings were written in, so following one is never handed to the
host.

### LaTeX

Its own document: [latex-parse-tree.md](latex-parse-tree.md). Its parser hangs what each shorthand name stands for
beneath it as it reads (`TexMacros`); its stages gather a sign written as several things (`GatherSigns`), read the
values written with a command (`SpanColumns`, `ReadValues`) and then say what every name means (`ResolveCommands`:
`TexCommandNode`, `TexGridNode`, `TexCharNode`), so `LatexBuilder` sets a formula with `TexTypesetter` from meanings
alone.

### Mermaid

Mermaid is not a language here: it is a third party's bundle of diagram syntaxes, read so that what is written for it
reads here too. Every diagram is a language of its own — its parser, the stages it offers, its builder — and the engine
runs it like any other. A `mermaid` fence is a language that reads only the header and hands the block whole to whichever
language written in Mermaid's syntax reads the word it starts with (`MermaidFenceParser`). Every block in that syntax opens
the same way — front matter, comments, directives, the header, accessibility lines — so each diagram's parser reads that
frame with `MermaidParser`'s shared pieces and reads its own statements itself. The front matter nests: each line holds,
after its own ending, the lines indented under it, so `config:` holds `pie:`, which holds `legendPosition:`, and a handler
writing an option walks down to its node rather than reading lines. How a diagram is added and what the kit holds:
[mermaid-diagrams.md](mermaid-diagrams.md).

### ABC

The order of its stages is the argument:

| Stage | What it works out |
|---|---|
| `ResolveFields` | what the words of each field's value say for its letter: a key and clef, a meter and its sign, a unit length, a voice |
| `ResolveContext` | the key, meter, unit note length and voice in force on each line |
| `GroupTuplets` | a `(3` marker and the events it covers |
| `GroupBeams` | the events written together with no space between them |
| `GroupBars` | what is between two bar lines, and whether the line closing it is a repeat line |
| `ResolveNotes` | what each note sounds, how long each event lasts, and which rest a rest is |
| `AlignLyrics` | which syllable is sung on which note, and where it was written |
| `ResolveMarks` | the mark each decoration names, however it is spelled, and whether a quoted run is a chord or placed text |
| `CheckDrawable` | what is written correctly and still cannot be drawn: a decoration naming no mark |
| `ShowAsWritten` | the stretch under the caret, shown as typed |

**What is written is split as far as it goes**, so no stage takes characters apart:

- a `K:`, `M:`, `L:` or `V:` value into its words — a key (its tonic, the sharps or flats on it, the mode written
  straight after), figures (numbers and the marks between them), `key=value` settings (a quoted one whole, spaces and
  all) and words standing for themselves; every other field is held whole as the prose it is;
- a length suffix into its numbers and its slashes;
- a tuplet marker into its numbers, each in the role its place gives it, so `(3::2` has no `q` rather than an empty one;
- a `!…!` decoration into its bangs and its name — a one-character shorthand has nothing inside it and stays one leaf;
- a quoted run into its quotes, the character that places it, and its words;
- a syllable holding a `~` or a `\-` into its words, the join and the escape.

A key is a capital `A`–`G`, so `K:bass` names a clef and leaves the key alone, and a mode is its own word, so what
follows it — `K:Dm clef=bass` — is not part of it. What is left for a stage to read off characters is a mark written
once or repeated — `^^`, `,,`, `>>`, a rest's letter — where what it means is which mark and how many.

A length needs the unit note length; a tuplet's default needs the meter; a tuplet beams as one group; a beam never
crosses a bar line; an accidental lasts a bar. A measure never crosses a source line, because a line ending is a
suggested system break. **A note is four parts** — accidental, letter, octave marks, length — so each gesture rewrites
one: `A`–`G` writes a note in the octave of the one before, Page Up and Down move the octave, `+` and `-` double and
halve the length, and `#` and `_` move a semitone **from what the note sounds**, so flattening a bare `F` in G major
writes `=F`. Each stage says its answer in the tune's own nodes (`AbcFieldNode`, `AbcLineNode`, `AbcTupletNode`,
`AbcBarlineNode`, `AbcEventNode`), and a mark or words written against a note in the ones every notation shares
(`MusicMarkNode`, `MusicAnnotationNode`), so `AbcBuilder` only walks the tune.

### LilyPond

The same engraving, walked by a builder of its own: the two notations think about music differently, and share
`MusicBuilder` for what a score is drawn with. What is true of a note or a command wherever it is played is its stages'
— how long it is written and lasts (`ResolveDurations`), what it sounds (`ResolvePitches`), what a command's arguments
set (`ResolveCommands`), what a mark or a script's words are (`ResolveMarks`), how a chord's name is spelled
(`SpellChords`) — said in `LilyPondEventNode`, `LilyPondCommandNode` and the shared mark and word nodes. Where the bars
fall, how notes beam and which accidentals print depend on where a note is played, since a definition is played
wherever it is used; so `LilyPondBuilder` walks the music through to find them.

### 2D codes

`MatrixParser` reads a `qr`, `aztec`, `pdf417` or `datamatrix` body into lines of fields, one grammar for all four.
Each code's own stage (`EncodeQr`, `EncodeAztec`, `EncodeDataMatrix`, `EncodePdf417`) reads its fields, encodes them
and names the parts the symbol is made of (finders, timing lines, a bullseye, row indicators), leaving on the block
only what a picture needs (`MatrixSymbolNode`) — or the part at fault saying why. So one builder, `MatrixBuilder`, lays
out all four. No piece carries a part, because nothing drawn was typed.

### Barcodes

The same grammar, the value spelled out a piece per character by the parser, because each character printed stands for
one written; while the block is written in, `HoldValue` gives a value not yet written a hole. `EncodeBarcode` reads the
block, encodes the value and hangs what is drawn under it (`BarcodeBlockNode`): the bars (`BarcodeBarsNode`) and each
run printed with them (`BarcodeRunNode`), where every printed character that is a character of the value stands for
that character as written (`BarcodePrintedNode`) and what the format worked out stands for nothing. Only those
characters give the builder a part to put on what it lays, so the caret stops only where what is printed was typed.

### SMILES

`ConnectAtoms`, `CountHydrogens`, `Kekulize`, `DepictStructure`, each needing the one before, and each saying what it
works out in the molecule's own nodes (`MoleculeNode`, `AtomNode`). A bond between two atoms written side by side has no
characters, so a molecule's bonds name atoms by the order written. Where the atoms go is a stage's answer too
(`DepictStructure`, through `StructureLayout` and `CageLayout`): it is a fact about the molecule, not the room, so the
builder only scales it to its room and draws it.

### Word clouds

The parser decides whether a line is a setting or a word, since the settings are the lines above the words;
`ResolveCloud` says what the settings and colours come to (`WordCloudBlockNode`), marking a value a setting cannot
take, and `ResolveWords` says each word's weight, the size that sets it at and when it is packed
(`WordCloudWordNode`), on the word as written, marking a weight that will not read. A `mask:` picture is found by the
host (`WithPictures`). The layout tree is flat on purpose — every word placed absolutely, one run each — and the
packing (`WordMask`, `WordCloudBoard`) is the builder's to ask for, because it needs what only a type engine knows: the
outlines of the letters.

### Correlation plots

`scatter`, `bubble`, `heatmap` and `density2d` differ in what is drawn, not in what is written. The parser decides only
the shape of a line; the settings (`ResolveSettings`), which row names the columns (`ResolveShape`), each column
(`ResolveColumns`), what a cell reads as (`ResolveValues`), which channel a column feeds (`ResolveAesthetics`), for
`geom: corr`, the coefficients (`ResolveCorrelations`) and what a `stats:` line reports (`ResolveStatistics`) are
stages, because every one of them changes as the next line is typed; each is said in the block's own nodes
(`PlotBlockNode`, `PlotRowNode`, `PlotCellNode`). Binning, densities and fits are the builder's to ask for, because
they are worked out on the panel it lays out, and are tested against R's published numbers.

**The line between a stage and the builder is this**: a stage works out facts about the content, true wherever it is
drawn; the builder works out what depends on the room it was given, or on something only a type engine knows. So a
molecule's atom positions are a stage's answer and a plot's bins are the builder's.

### PDF

**A PDF is held as text, and the text is the only truth.** `PdfAsText` (IO.Documents) writes the file as the `pdf`
language reads it — what the pages share, then each page's objects behind a line opening it — and holds back the bytes
the text cannot say, a picture's or a font's, by a key the text names. `PdfParser` reads that into objects and pages;
`PdfPainted` is the stage that reads each page's content into what it draws (`PdfDrawing`: paths, text, pictures,
shadings and forms in page space), asking `IPdfResources` only for what the text does not carry — fonts, decoded
pictures, colours — which IO.Documents serves; and `PdfPagesBuilder` lays each page as a unit of its own, so only the
pages near the screen are laid. Every page arrangement — split, merge, paper, margins, insert, delete, a picture
replaced — is a `PdfPageEdits` change of the text, undone as any edit is, and `PdfFromText` writes the text back to a
file. Printing one is printing content (§8): its reading is pages, so it is laid a page at a time through `PdfPagesBuilder`,
which says which piece is each page, each a sheet of its own. A picture of a page — a thumbnail, the cut lines and content found
on it, page reading's, the assistant's — is the same: a sheet of the document's printable painted at a size, laid on a thread of the
document's own (§8). What a page draws, which image stands where, is the page as the engine works it over (`PdfPlacedPicture.On`):
through that thread for a page asked for by number, and the screen's own page for one pressed. What the pages are, drawing nothing —
how many, where each is written, how large each is shown, what each is drawn from — is its object index's (`PdfPageFacts`).

### OpenDocument text

**An OpenDocument is read as the XML it is written as**: a package's styles part, its content part, then its settings part, as
the Writing page hands it over — each read where it stands inside the package, as a Word document's parts are (`OdtPackage`,
which parts them again to save, writing a part nobody changed as the bytes it was read from) — or a flat document whole. The settings come last so
the parts written in stand where they did, and say how the document is shown (`OdtSettings`): whether its tracked changes are. `OdtParser` reads XML and nothing else — every element, attribute,
run of text, reference, comment and instruction a piece standing where it was read from, the character a reference spells hung
beneath it — and reads the whole document as one unit, though only as far as it is wanted: the engine asks it to stop softly
(`ContentStretch.SoftMaxLength`), and it stops before the first of the text's blocks past that many characters of them, what it has not read
held as one leaf of the document's characters, without copying them, inside the text, its part and the part's body, which stand open round it
(`Kinds.Unreached`, `ContentParse.ReadTo`). Handed that tree again (`ContentStretch.ReadingOn`), it reads on from there, a stretch of blocks at
a time, and, come to the end of the text, closes what stood open round it and reads the rest; it says what it added down the elements standing
open (`SyntaxChange`), so the stages and the pages work over only the blocks read on. A change wholly past where it stopped reads nothing — what
is not read stands for as many characters as it now holds — and one reaching into it reads the document again. A unit read only so far is its
reading's last (`ContentUnit.ReadTo`): the engine reads it on where the reader comes to more of it (`ContentUnits.ReadsOn`), never in the
background, and leaves room past it for the characters it has not read, at as tall a character as what it laid. A document's parts, each part's sections and its text's blocks are origins saying no
offset, so a block a change moves along is the very block it was; after a change the parser reads again, from the characters where they
are held (`ContentStretch.ReadBefore`), only the innermost element standing round the change — or the stretch of an element's parts the
change touched, where it reads on its own as it would where it stands — and hands back every other piece as it was, saying which it read
again by the way down to them (`SyntaxChange`). Each stage follows that down the parts, sections and text that hold the blocks
(`OdtReading.AboveBlocks`), takes every block the change left as what it made of it before, and works each block it reached over whole —
so it says the change on cut to blocks (`OdtFollowing.Told`), and a stage after it does the same. What every stage made of an origin is
kept in one record, by the piece the parser read it as (`OdtKept`, `OdtElementNode.AsRead`, `StageMemory`), each stage's with the very
piece it was handed and what else it turns on: the namespaces in force, the sheet, the notes counted before it, where every list's and the
outline's count stood before and after it. A block worked over again starts from where the counts stood before the block it stands for
and must leave them where that block left them, and the pictures a change reaches must be the pictures it took away; where that cannot be
said the stage works its tree over whole, each block it reaches still taken from its record where its record says the same. Its stages
say what the XML means, each in the language's own nodes
(`OdtElementNode`, `OdtDocumentNode`): what each name is by the namespace its prefix is bound to (`ResolveNames`); how every
paragraph, span, table, row, cell, section, note and frame is set, down its styles' parents to its family's default, each part's
automatic styles kept apart (`ResolveStyles`, `OdtStyleSheet`); which of a paragraph's spaces it draws (`ReadSpaces`); the label
each list and the outline give a paragraph and where it stands (`NumberLists`); which headings the outline holds
(`PromoteHeadings`); which pictures the host finds (`FindPictures`); and which changes are tracked (`ReadChanges`) — drawn,
insertions underlined and deletions struck through, where its settings show changes, and left as the text they make where they do not.

**Pages are the builder's.** `OdtBuilder` breaks every paragraph into lines and every table into rows, each a slice as tall as
measuring its words and its faces says, then fills pages with the slices in order — each page its layout's size and margins, mirrored
on left-hand pages where the layout says, its header and footer laid for that page, its body in its columns, the footnotes its lines
cite at its foot — and marks each page a sheet of its own for paper. The document is one unit, so its pages follow one another, and
the engine still asks for only what the reader reaches (`LayoutReach`): pages are filled only until one starts past the reach with every
place it names behind it, and never short of what the filling before filled (`Filling.Enough`) — the blocks after that, read or not, leave
room for about as many pages as they come to, at as many characters a page as the pages filled hold (`PagesUnfilled`). A slice's tree is
set only when a page it lands on is, the pages the reader does not reach stand as their paper, and what was set is said as the stretches of
source those pages were drawn from (`Laid.Reached`). A page number written in the text says the page it
lands on, since it is set as that page is laid. Each block of the text is kept as the slices it was laid as, by the very block
(`StageMemory`), with what laying it turns on — its room and its notes' room, the sheet, the settings, the pictures and changes the
document holds, the style — and handed to the pages again as copies standing where it now stands (`OdtMove`): a slice's tree is laid at
most once — a line straight into the piece its mount puts it down in — and put down by a mount that finds every part it names where that part
now stands, the slices of one block finding them the one way (`MovedParts`), and passed over where it stands nowhere near the screen. A word
is shaped once while the layings keep setting it (`KeptShapes`, let go of when two layings in a row set none of it), and a page's header and
footer are kept as the slices they were laid as for that page's number and count, so a keystroke in the body sets no header again.
Once a laying has put its pages down, a kept slice whose tree it did not make lets go of what measured
it and holds its heights alone; a later laying reaching it lays its block again from the block as it now reads. A block showing the page it lands on, or laid with trouble, is laid every time. So a keystroke lays the block it was
typed in, and the pages are filled again from heights — the pages before the first block it reached taken as they were, and those after
the last as soon as a page starts clean on a block it left (`Filling.Resumed`), each taken as a view sharing what the page is and holds
with the page as it was filled (`OdtPage.Filled`), so a run of pages none of which the reader reaches holds the very pages it did. The
filling takes over the arrays the last one said of its blocks, and the text's blocks stand where the last reading found them wherever
they stand the same. The text's blocks are its parts made only as a page or
an edit asks for one (`OdtBlocks`), and an edit finds where it writes by halves, down the parts standing over it (`OdtDrawn.Path`), so a
keystroke in a document of thousands of blocks makes parts for the few it reaches. The pages are put down sixteen at a time,
as a Word document's are (`PageRuns`), so a run of pages none of which the reader reaches is mounted again as it was.

**Frames and shapes are the builder's too.** A frame holding the same thing several ways — an object, then a picture standing for
it — is drawn as the first it can be. A shape's `draw:transform` is drawn through its matrix, each operation in the order written
(an office suite turns a shape about its corner, then moves it), ODF's counter-clockwise radians the page's clockwise degrees. A
shape neither filled nor outlined draws no mark, since a geometry mark with neither is drawn in the text's ink. A picture behind a
box (`style:background-image`) is tiled at its own size, stretched, or set once where its position says, clipped to the box — a
page's to what stands inside its margins unless its layout says `draw:background-size="full"`. A form's control is a shape too
(`draw:control`): `ResolveStyles` finds the control it names among the document's `office:forms` and hangs what it shows on the
shape's look (`OdtControl` — a field's words, a box ticked, a radio chosen, a list's choices), and the builder draws it filled in.

**Styles rank as a word processor ranks them.** Two names that set the same thing — a colour of its own, `fo:color`, and the window's,
`style:use-window-font-color` — are one property when styles inherit: the nearer one said wins (`OdtProperties.Over`). A link sets
what it holds in its own character style, or the document's Internet link style, or navy underlined where there is none; a span inside
it sets its own formatting over the link's style, and the link's style over the character style the span names (`SpanInLink`). A
shape's gradient (`draw:gradient`, named from `office:styles`) is laid as the medium's linear or radial ink — an axial one its start
colour along the middle — and its shadow is its outline moved and drawn first. Words turned in their line (`style:text-rotation-angle`,
ninety or two hundred and seventy degrees) are set as a box of their own as long as they are, the line grown to hold it.

**Hyphenation is the document engine's, for any language that sets lines.** `Nexaflow.Markdown/Hyphenation` holds Liang's patterns
for each language carried (tex-hyphen's American and British English, French and reformed German; `HyphenationLanguages` maps a
language and country to them) and the words its writers hyphenate by hand. The build compiles each language's text into an image
(`HyphenationImage`: a tree of letters numbered breadth first, the points pooled, the hand-hyphenated words sorted — flat arrays, written
by `Nexaflow.HyphenationCompiler`, which compiles the same source) and embeds it; the first time a word in that language asks, the image
is read in place where the assembly is mapped, as spans over its bytes, so a language costs nothing to load and holds no memory of its
own. `Hyphenator.For(language, country)` answers where a word may break. The ODT builder asks it when a word will not fit its line and the run says `fo:hyphenate` — after a hard
hyphen or a soft one first, whatever it says — keeping the fewest letters either side, the paragraph's ladder, and LibreOffice's
no-capitals and shortest-word rules; the break furthest along that fits with its hyphen is found by halving, and the hyphen is drawn at
the line's end, counted in its last word's width, written nowhere.

**A table is laid as LibreOffice's Writer lays one.** Each row is a slice of the flow, its cells laid at their columns' widths. A
cell holding nothing holds the empty paragraph a word processor gives it, a line in the usual paragraph's look; a row written to
repeat (`table:number-rows-repeated`) is laid once, as Writer reads a text document's table; a covered cell takes no column of its
own, the cell spanning it holding its place; a row as tall as it says cuts off what its cells hold past it; and a word wider than
its cell goes on a letter at a time. A row that does not fit what is left of its page is parted (`OdtSlice.Parting`): each cell's
lines as far as fit, the row drawn down to the page's foot, and the rest a row of its own on the next page under the table's
repeated rows — unless it is a heading row, kept together, as tall as it says, or held to its neighbours by a cell covering rows.

**Lists and fields are set as LibreOffice sets them.** A list naming the outline style is numbered by it; an item's later paragraph,
and a list's header, stands where the item's words do; a paragraph whose own automatic style says its indents is set by them over
its list's; a label's number padded with noughts where its format writes them (`OdtNumberFormat`, shared by lists and notes); and
a label followed by a tab with no stop of the list's own goes on to the paragraph's next. A placeholder keeps its room and prints
nothing; a Word form's field written as a mark shows its drop-down's chosen entry or its check box's box; and a note whose citation
is written empty is cited by its number, counted through the document as its notes' configuration writes it.

**Values are written by their data styles.** A cell or a form's control holding a value apart from its words — `office:value-type`
and its value, or a control's `form:current-value` — shows it as its data style writes it (`OdtDataStyles`: the `number:` number,
currency, percentage, date, time and boolean styles, part by part). A cell shows its `office:string-value` in place of its
paragraphs, and a typed value only where its paragraphs say nothing.

**A StarView metafile is laid like anything else.** LibreOffice keeps an `.svm` picture standing for each chart, formula or other
object it embeds. `StarViewReader` (`Layout/StarView/`) reads one into its actions — every action says how long it is, so one not drawn
is passed over whole — and `StarViewLaying` plays them into marks through the medium, keeping VCL's drawing state: line, fill and text
colours, font, text alignment, map mode, clip, and what each push keeps until its pop. `StarViewPictures.Laid` gives the tree and its
size; the surface paints it when a document names such a picture (`PictureDecoding`), twice as fine as the page and said to be that dense. Its paragraphs are
set by its own line setter, since ODF's paragraph model is its own: mixed runs, alignment and justification, tab stops of every
kind with their leaders, line heights, borders, drop capitals and frames the lines run round. What it draws is read as its words
(`IDrawnWords`), never its XML, so it is searched and copied as a reader reads it. An edit (`OdtEdits`) writes words where they are
drawn, spelled as ODF spells them (`OdtSpelling`), and leaves every tag and style as it was written — but for a table cell holding a value apart from
its words, a number or a string it shows in their place, which gives that value up and becomes a cell of the words written in it, so what is
typed is what any office suite shows. Words go only where a reader's words stand (`OdtDrawn.Writing`): in a paragraph, or in a span, a
link, a stretch of metadata or a ruby's base in one. At the edge of anything else a paragraph holds — a field, whose words its application
writes again; a note, a frame or a shape — they are written beside it, and further in, nowhere. An empty paragraph written shut,
`<text:p …/>`, holds one place, where its tag shuts: the builder lays its caret there, and an edit there opens the tag to write in it.

### Word documents (DOCX)

**A Word document is held as text too: its package's parts, each behind a line naming it.** `DocxPackage` (IO.Documents)
reads the file's text parts as the `docx` language reads them, each behind a `<?docx-part ?>` line saying which part it is and
how its bytes were written (`DocxPackageText`). Nothing of the package is laid out anywhere: a package is a folder to the file
system, so each part is read where it stands (`PackageTextPart`) — copied out to this disk on its own the first time it is
reached, and read from there a block at a time as something reaches it (`ContentFile`), so a long document costs what is read
of it — and a picture is found by its name inside the package (`IContentPictures`). Saving writes the package whole through
the file system, a stretch at a time: each part as the text now says it, a part nobody changed as the bytes it was read from —
which costs next to nothing to tell, since it still shares every leaf it was read into — and every other entry as it was.
`DocxParser` reads the text into a copying tree of elements, so the WordprocessingML is the document and every edit is a
change to it — what is typed is written into a run's `w:t`, spelled as Word spells it, and nothing nobody typed is touched.
The package holds its main document last (`DocxPackage.Rank`), so the parser reads every other part whole and the main
document's body only as far as it is wanted: as one unit, it stops before the first of the body's blocks past the stretch the
engine asks for (`DocxReading.StoppingInTheBody`), holds what it has not read as one leaf of the package's characters among the
body's blocks (`Kinds.Unreached`, `ContentParse.ReadTo`), and reads the body's own section, its end and the document's where they
stand, found from the package's end — so the last section's pages are set out before the body is read. Handed that tree again it
reads on a stretch of blocks at a time (`DocxReading.OnFromWhereItStopped`), saying what it added down the part, the document and
the body. A change wholly within what it has not read reads nothing, one before or after it is read again as any change is, and
one reaching into it reads the document from its start again (`DocxParser.InPlace`). A package that does not end with its main
document's body is read whole.

What an element means is the stages': `DocxNaming` names each by its vocabulary, takes the branch of each choice the markup
offers (`mc:AlternateContent`) that this reader understands and passes the others over; `DocxReadPackage` reads what the
whole package says (relationships, styles, numbering, the theme, the settings); `DocxFormatting` works out every run's and
paragraph's look from its own properties and the styles under them, and settles which border each edge two cells share is drawn with, and by which
of them (`DocxTableEdges`), so a row knows before it is laid how thick the rule along its top is; `DocxFields` what each field shows; `DocxMath` each
formula, into the formula layout every language sets formulas with; `DocxDrawings` what each drawing draws — DrawingML, or
VML read into the same model (`VmlReader`), a VML shape's geometry worked out from the path and formulas Word writes for its
shape type (`VmlGeometry`); and `DocxDiagrams` each SmartArt diagram, laid out from its data and its layout definition. A
value the schema does not allow is read as Word reads it. Each stage keeps what it made of a block (§11), so a block read as
it was costs it nothing.

`DocxBuilder` lays the document on pages, as Word does: section by section, a block at a time (`DocxBlockLaying`), with a
line setter of its own (`DocxLineSetter`), because Word's spacing, tab stops and line breaking are not markdown's — each line laid out
as written and then set in the order it is read, right-to-left words from the right, by the bidirectional algorithm's reordering
(`BidiReordering`, which reading a PDF's right-to-left text back runs the other way); floating
drawings are placed on the page their anchor's line lands on (`DocxFloating`), and WordArt's text is bent to the guides its
shape draws (`DrawingTextWarp`). Text is kept off a floating drawing as it says (`DocxKeepOff`): beside its box, along its outline
or into its open parts, or above and below it only; on both sides, on one, or on the wider. A page keeps what its drawings keep
text off: its header's and footer's from the start, and each drawing a block anchors once the block comes to it. A paragraph
anchoring one has that drawing's room taken before its own lines are set. Only a paragraph that meets what a page keeps text off is
set again where it stands (`DocxBlockLaying.LinesAround`). The line setter then asks for the room each line has (`IDocxLineRoom`):
it fills each stretch in turn, and moves a line with no stretch wide enough down past what narrows it. Each line says where it
starts (`DocxResume`), so a paragraph running onto the next page is set from there in that page's room; every other paragraph is
put down as it was laid. A table's row is never set round a float: it is moved down past what it would meet (`DocxWrapping.Past`).
Paragraphs set in a frame (`w:framePr`) are set apart (`DocxFraming`): those one after another framed alike stand in one frame, its
settings laid over their style's one by one (`DocxFrame.Over`) — what it names nothing of standing against the column and where the
text has come to. It is as wide and as tall as it says, or as its words come to, placed against the page, its margins or the text,
and keeps the text round it off as a float does — one set in line with the text (`yAlign="inline"`) standing where the text has
come to and taking its height among it, as a paragraph does; a header's or footer's frames keep the body's text off from the start of every
page. A frame with no width of its own is as wide as its widest line set in the column's width, whatever it is placed against. A drop
cap is a frame set beside the first lines of the paragraph after it, or in the margin before them. A block that cannot
be set is shown as written (§7) and costs only itself. Word's own saved
drawing of a diagram is never drawn: it is what a diagram laid out from its data is held against.

A picture kept as a Windows metafile — Word's and RTF's previews of what they embed, an equation, a chart pasted in — is played
here as Windows plays it, and laid like anything else (`Layout/Metafiles/`). `MetafilePictures.Laid` reads an enhanced metafile
(`EmfPlayer`) or one of the older kind, placeable or not (`WmfPlayer`), onto one GDI device (`GdiDevice`): its map mode, window and
viewport, world transform, the pens, brushes and fonts it selects, its paths and clip, and what each save keeps until its restore —
everything built in the metafile's own units and carried to the picture's by one matrix. A cosmetic pen is a pixel of the screen
wide, as GDI draws on the device it plays onto rather than the one the metafile was written for. Each character is set where its
advances put it, and a symbol font's bytes are drawn from where it keeps them. Raster operations into one rectangle are worked out
together, bit by bit, as GDI's truth tables say (`GdiRaster`), so a mask and its picture leave the page showing where they leave it.
EMF+ (`EmfPlusPlayer`) draws instead of the GDI records standing for it, until it hands the device back, as GDI+ plays it. The
surface paints the tree when a document holds such a picture (`PictureDecoding`), twice as fine as the page; no system plays one.

A list's label looks as its paragraph's mark does, with its level's own look laid over it, and is highlighted or shaded as the mark is. It
raises its line by how far it reaches above the baseline, never by how far it hangs below — Word's lines are as deep as their text — and a
label drawing nothing raises nothing. Small capitals draw a letter written in lower case as a capital four fifths as large, to the half
point (`DocxTypesetting.SmallCapital`). Both were measured from Word's own pages.

A line falls where the lines above it leave it, to any fraction of a pixel, and is drawn on whole pixels — which ones is Word's rule, read off
its window. `DocxStanding` says how a line's baseline stands in it: the reach above the baseline, the reach below and the spacing under the
words are each rounded on their own, the baseline stands what is below it up from the line's rounded foot, and no higher than the words need
nor more than a pixel lower. A face's line gap is all above its letters (`DocxTypesetting.LineGap`); a line of an exact height has its
baseline four fifths of the way down. `DocxParagraphPlace` says where a paragraph's lines go: its room starts on a whole pixel and its
lines are counted from there, with the space before it part of its first line and the space after it part of its last. A drawing placed
against a paragraph stands from above the space before it. Fitted round what floats, a paragraph's first line has that space with it — it needs
room for both, and moved down past a float it stands the space below its foot — and what a line only anchors adds no height to it. Paging goes on measuring
exact places, so only what is drawn is rounded. Between two paragraphs stands the larger of the one's space after and the other's before —
both, where the document's settings say `w:doNotUseHTMLParagraphAutoSpacing`. A break ending a paragraph's words leaves its mark on a line of
its own after them.

A table's row is laid before it is known where on the page it falls, and drawn once it is: what its cells hold is laid once and kept, and only
where the lines and rules stand is worked out for the part of a pixel the row starts at (`DocxRowLaid.Drawing`, `DocxRowDrawer`). A row is as tall as
what it holds, or the height it asks for at least between its cells' margins, and the rule along its top besides; a height it asks for exactly takes
margins and rule in, and the last row has the rule along the table's foot too. A row may set its cells' borders, margins and shade otherwise than its
table does (`w:tblPrEx`). Its rules are drawn in whole pixels, never fewer than one, and its cells' paragraphs are counted from
the pixel its top rule starts on. A rule down an edge has half of it, and the pixel over, before the edge. In a document set for a version before 2013
the margins of a table's first and last cells hang outside the text, so it starts that much sooner and has that much more room; set for a later one it
starts half its border in. A table standing in a cell, set against the right or the centre, or floating where an alignment puts it, does not hang.

What follows a right, centre or decimal tab is set against its stop as soon as the next tab, the line's next stretch of room or its end is come
to, so each tab starts from where the words before it really end, and a word is too long for the line only where it would be once set. What is
centred too near the line's end is moved back until it ends there. A position tab (`w:ptab`) reaches its place between the margins, or the indents
where it says so, whatever stops the paragraph has, and adds no height to its line. A row exactly so tall and a text box its words do not grow
show what stands within them and cut the rest.

A document is written in its body or in its pages' headers and footers, as Word's is (`DocxModes`): the pages put whichever is not written in
down half as strong and fenced off (`DocxPieceKinds.Faint`) — its headers, footers and what floats in them, or its body with its notes, line
numbers and floats — and two presses anywhere in the band it stands in go into it. A run of pages is kept only in the way of writing it was
put together in.

Every run, drawing and chart is set in the face Word draws it in on this machine (`DocxStandIns`). The medium holds only a face
that answers to the name (`ILayoutMedium.Holds`) — a family the platform knows, a face's own family or PostScript name, or a font
a program keeps beside the installed ones, Office's cloud fonts among them (`SystemFaces`) — never one it matched a like name to,
which would depend on what was drawn before. A family it does not hold is stood in for as Word's own pages show: another name the
font table gives it (`DocxFontTable`), the family left when a PostScript or Acrobat style is cut from the name (`Helvetica-Bold`,
`Arial,Bold`), Word's own list (Times, Helvetica, Courier and their kin), and otherwise Cambria where the table calls the face roman
or does not list it, Calibri for any other.

## The oracles

A construct list says what is supported (`AbcConstructs` and its peers in `Nexaflow.Tests.Fixtures`), and a corpus says
whether it holds up on input nobody here wrote: ten thousand tunes (`NEXAFLOW_ABC_CORPUS`), SmilesDB against RDKit
(`NEXAFLOW_SMILES_CORPUS`), LaTeX against its own renderings. A corpus is read as bytes and never re-encoded — mojibake
included, because R6 has to survive it.

`AbcPictureSweepTests`, run only when `NEXAFLOW_ABC_CORPUS` is set, holds our page against the engraving each tune
ships with, and the number means something only because of how it is measured: every page is also scored against a
*different* tune's picture, since two pages of music share most of their ink by being music; ours is given the
reference's width and drawn at the staff size measured off the reference's own empty stave; both are cropped to their
ink; detail is compared at the scale where two engravers still agree; and results are bucketed by how much music there
is, because short pages all look alike.

Markdown is held to the specifications it reads — CommonMark's and each extension's, copied in as test data
(`Tests.Markdown/Prose/Corpus/Specs`) — through the HTML it is written out as: every example is laid out, walked and
written, and compared with the HTML its specification gives after the normalising CommonMark's own test runner does
(`MarkdownHtmlSpecTests`). What is written otherwise is in a ledger beside the test, each under why — a ratchet that only
shrinks. Over the corpus — the specifications' examples, the samples, the help pages and the docs, and every block of those
stopped part-way, which is what an editor holds all day — every reading prints back as it was written with every piece
saying where it came from, nothing is shown as written for want of a reading, and a document read a stretch at a time says
what it says read whole (`MarkdownCorpusTests`).

A Word document is held to the page Word draws of it. `DocxCorpusFidelityTests` (`NEXAFLOW_DOCX_CORPUS`) lays every document
of a corpus as the Writing page lays it — written in, in its body, its headers and footers drawn faint as Word's screen draws them, rather than
laid for paper — and compares its first page with the page Word draws of it on screen — Print Layout at
100 % on a display at 100 % scaling, its letters smoothed as that screen smooths them, ours painted the same way: how much of the
ink the two pages share, and where each page's ink starts. What a release is held to is written beside it (`docx-word-bar.txt`): the
targets, the baselines no sweep may fall below, raised as the work reaches higher, and the gates every document passes — its
first page nearly Word's — or is let through by a ledger (`docx-word-ledger.txt`), each under why — a ratchet that only shrinks.

Refactoring guards are opt-in and run beside any change to how content is reached: `LayoutSnapshotTests`
(`NEXAFLOW_LAYOUT_SNAPSHOTS`) holds every piece of every sample to a recorded layout, and `DiagramSnapshotTests`
(`NEXAFLOW_DIAGRAM_SNAPSHOTS`) every diagram to a recorded picture.

## Where the code is not yet the spec

Where the code stands against each rule, what aligning it buys, and the order the work is taken in:
[markdown-ast-alignment.md](markdown-ast-alignment.md). Nothing there licenses a divergence this document does not
already name.
