# OpenDocument text

An OpenDocument text — an `.odt` document, an `.ott` template or a flat `.fodt` file, as LibreOffice and OpenOffice write
them — opens on a [Writing](help:Writing) page, laid out as the pages it is printed on, and you can write in it there.

---

## Opening files
- Double-click an `.odt`, `.ott` or `.fodt` in the [File System](help:FileSystem) page, or pick **As OpenDocument** from the file's actions.
- One document per tab, named after the file, so several can sit side by side in [their own tabs](locate:TabItem_Writing).
- A document inside an archive or a disk image opens like one on disk — see [Archives](help:Compressed).
- A file that is not an OpenDocument text is not drawn; you're told why instead.

## What is shown
- Each page at its own size and margins, one under another, with its header and footer — page numbers and the page count filled in for that page.
- A page break, a paragraph that starts on a page of another layout, and a page that fills, each start a new page.
- Paragraphs set in their styles: fonts, sizes, bold, italic, underline, strike-through, capitals and small capitals,
  superscript and subscript, colours, highlights, alignment, indents, spacing, line heights, borders, backgrounds,
  tab stops with their leaders, and dropped capitals.
- Headings, numbered as the document's outline numbers them, listed in the outline beside the page.
- Lists with their own bullets and numbers — `a)`, `iv.`, `2.3.` — each level indented as its list style says.
- Tables with their column widths, borders and backgrounds, cells merged across or down, heading rows repeated on every page the table runs onto, and a row too tall for what is left of its page carried on at the top of the next.
- Sections set in columns, and pages set in columns.
- Pictures in frames, text boxes and drawn shapes, in the line or anchored beside the text with the text running round them —
    shapes turned and placed as the document turns them, and Windows metafile pictures (`.wmf`, `.emf`) drawn too.
  - Charts, formulas and other embedded objects, drawn from the picture LibreOffice saves standing for each.
- A picture behind a page, a paragraph, a cell or a frame, tiled, stretched or set once as its style says.
- A form's controls — fields, check boxes, radio buttons, lists and buttons — drawn filled in as the form was saved.
- Shapes filled with gradients and casting shadows, words turned on their side, and words struck through with a character.
- Overlines, and underlines in a colour of their own, doubled, dashed or waved.
- Words hyphenated at the end of a line where the document turns hyphenation on, in English, French and German — and at any soft hyphen or hyphen a word is written with.
- Table cells and form fields that hold a number, a date or a time, written as the document's number format writes it.
- A Word form's drop-downs showing the entry chosen, and its check boxes ticked or not; placeholders kept as blank room, as they print.
- Footnotes at the foot of the page that cites them, and endnotes after the end of the text.
- Comments beside the page, level with the words they are about, with who wrote them and when.
- Tracked changes: what was put in underlined in blue, what was taken out struck through in red — or the text as the changes leave it, where the document is set to show it so.
- Links, which open where they lead when pressed.

## Writing in it
- Press **Edit** to write in the document, as on any Writing page. [Show me](locate:Writing_Edit)
- What you type takes the look of the words around it. `Enter` starts a new paragraph set like the one you were in —
  in a list, a new item; `Shift`+`Enter` starts a new line in the same paragraph; `Tab` writes a tab.
- `Backspace` at the start of a paragraph joins it to the one before it, and `Delete` at its end to the one after.
- `Ctrl`+`B` and `Ctrl`+`I` make the words picked out — or the word at the caret — bold or italic, and back again.
- Pasting from a word processor or a web page keeps the look of what you paste: its paragraphs, headings, lists and tables.
- Everything you don't touch stays exactly as the file had it: its styles, settings, pictures and anything else are saved unchanged.
- A table's cells are written in one at a time: a change that would run from one cell into another is not made.
- **Save** packs the document again as an OpenDocument, so LibreOffice, OpenOffice and Word open it as you left it.
- **Save as** writes it as any of the three: a document, a template, or one flat `.fodt` file. Saved flat, its pictures
    are written into the file; saved from a flat file as a document or template, they are packed with it again.
  - A document protected by a password is not opened: its contents are encrypted, and the page says so rather than showing them as noise.

## Searching
- Search from [the AI bar](locate:AiInputBox) with `?`. The matches light up on the page and their places show in the strip beside it.
- The search reads the words the document draws, never its XML, so searching for a style's name finds only that word where it is written.
- Searching a folder looks inside OpenDocument texts too, by the same words.

## The footer
- The footer counts the document's words and paragraphs, and gives the size of the file.
