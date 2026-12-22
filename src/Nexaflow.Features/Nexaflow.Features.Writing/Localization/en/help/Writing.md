# Writing

A Writing page is one document of flowing text: a [Markdown](help:Markdown) document, a [rich-text](help:Rtf) document,
an [OpenDocument text](help:Odt), a [Word](help:Docx) document, or a text file opened as writing. It
is drawn as a page you read and write in place, and the parts that depend on the kind of document — the views it has, the
outline, what the footer counts — come from that kind.

---

## Reading, then editing

- **It opens read-only.** Nothing you press or drag changes the file until you choose to edit it.
- **Edit** — press it to start editing. While you edit, other programs can't write the file, so nothing they do is lost
  under what you save. If another program is writing it already, editing waits until it is done, and you're told why.
  [Show me](locate:Writing_Edit)
- **Stop editing** — press **Edit** again. If you have changes you haven't saved, you're asked first; saying yes puts the
  file back as it is on disk.
- **Word documents are only for reading.** A [Word](help:Docx) document has no **Edit** button.
- **New documents and drafts** — a document that isn't on disk yet, or one made for you such as a summary, opens ready to
  write in.

## When the file changes on disk

While you're reading, the page watches the file. When another program changes it, a banner says so and the page reads it
again, keeping you where you were.

If the file changes while you're writing in a document that can't be held against other programs — one inside an archive,
on a network location, or a draft — what you wrote stays, and the banner offers **Reload** to read the file as it is now.
Reload asks before your changes are lost. [Show me](locate:Writing_Reload)

## Saving

- **Save** — `Ctrl`+`S` writes the file beside itself and puts it in place, so a save that fails leaves the file as it
  was. The file keeps the line endings and encoding it had.
- **Save as** — `Ctrl`+`Shift`+`S` writes it to a file you pick, as one of the types the document offers. The tab
  follows the new file.
- An unsaved document shows `*` in its tab title and **Unsaved changes** in the footer.

## Asking the assistant

The assistant reads and writes the document a line of its source at a time — a paragraph at a time for a rich-text
document, whose formatting it never sees or types. What it writes starts editing, just as pressing **Edit** does, and goes
into the same document you write in: you see it as it is written, `Ctrl`+`Z` takes it back, and nothing reaches the file
until it is saved. While another program is writing the file, it writes nothing, and says why.

## Opening a text file as writing

A `.txt` file opens as text by default. Choose **As Writing** in the file's actions to open it on a Writing page instead:
its lines drawn as one page of writing, with the words, lines and size of the file in the footer.
