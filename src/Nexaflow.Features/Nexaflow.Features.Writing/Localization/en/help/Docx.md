# Word documents

A Word document — a `.docx` file, or a `.dotx` template — opens on a [Writing](help:Writing) page laid out on its pages as Word
lays it out, and you can write in it there. A document or template carrying macros (`.docm`, `.dotm`) is not opened.

---

## Opening files
- Double-click a Word document in the [File System](help:FileSystem) page, or pick **As Word document** from the file's actions.
- One document per tab, named after the file, so several can sit side by side in [their own tabs](locate:TabItem_Writing).
- A document inside an archive or a disk image opens like one on disk — see [Archives](help:Compressed).
- A file that holds no Word document is not drawn; you're told why instead.

## What is shown
- Each page as Word sets it: its size and margins, its sections and columns, its headers and footers, page numbers and the
  other fields Word fills in, and its line numbers.
- Paragraphs and their styles — alignment, indents, spacing, tab stops, borders and shading — and the fonts, sizes, colours,
  highlighting and effects of the words in them.
- Words hyphenated at a line's end where the document asks Word to, by the rules of their language, and at any optional hyphen
  written in them.
- Right-to-left writing — Hebrew, Arabic and the like — read from the right, with numbers and left-to-right words among it in
  their own order; a right-to-left paragraph or table is set from its right edge.
- Readings written over East Asian words (ruby), set across the words they read.
- Lists, numbered and bulleted, as the document numbers them.
- Tables, including cells merged across or down, tables inside cells, and their borders and shading; a table floating among
  the text stands where the document places it, the text going round it, and runs on onto the next page where it reaches
  past its page's foot. A picture laid out in a table's cell is placed against the cell.
- Footnotes and endnotes.
- Pictures — PNG, JPEG, GIF, bitmaps and Windows metafiles — placed on their line or floating where the document puts them,
  with the text kept off them as it says.
- Paragraphs set in a frame, standing where the frame places them with the text going round them, and drop capitals.
- Shapes, text boxes and WordArt, whichever way the document was written: in a Word of today or in an older one.
- Charts, drawn from the numbers they hold.
- SmartArt diagrams, laid out from what they say.
- Equations.
- Tracked changes, marked as Word marks them.

## What isn't shown yet

- A shape or line sized as a share of the page — a horizontal rule across the text, say — is not drawn at that size.
- A picture kept only as EMF+ draws nothing; one Word also keeps as an ordinary metafile is shown.
- Text brought in whole from another file (an HTML or RTF chunk) is not shown.
- Text written top to bottom — a vertical East Asian page or table cell — is set across the page instead.
- Comments are not shown beside the text.
- Form controls are not drawn.
- Fonts embedded in the document are not used; the nearest font on this machine stands in.
- Macros are never run.

## Writing in it
- Press **Edit** to write in the document, as on any Writing page. [Show me](locate:Writing_Edit)
- What you type takes the look of the words around it. `Enter` starts a new paragraph set like the one you were in;
  `Backspace` at a paragraph's start joins it to the one before; `Tab` types a tab.
- `Ctrl`+`B` makes the words picked out bold, and back again.
- Deleting what is picked out across paragraphs joins them.
- Everything you don't touch stays exactly as the file had it: its styles, headers, footers, pictures, charts and anything
  else the page doesn't let you change are saved unchanged.
- **Save** packs the document back up as a Word document, so Word opens it as you left it. A document with macros is saved as
  one, and a template as a template.

## The assistant
- The assistant reads the document a paragraph at a time, as it reads, never its markup, and writes a paragraph as you
  would.

## The footer
- The footer counts the document's words and paragraphs, and gives the size of the file.
