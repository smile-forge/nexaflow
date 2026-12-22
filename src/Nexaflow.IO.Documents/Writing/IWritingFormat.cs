using System;
using System.Collections.Generic;
using System.Text;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.IO.Documents.Writing;

/// <summary>
/// A kind of document the Writing page opens: what makes it that kind — the language its file is written in, what its bytes are read in,
/// what it is packed in, which views and formatting it offers, what the assistant counts through it in, what its footer says — and nothing
/// of opening, holding, watching or saving the file, which the page does the same way for every kind.
/// <para>
/// Implemented by a sub-feature of Writing (<c>[Subfeature("writing", id)]</c>), each in an assembly of its own that the page never names,
/// loaded the first time a document of its kind is opened. Toolkit-free and shell-free: what a format says, the page draws.
/// </para>
/// </summary>
public interface IWritingFormat
{
    /// <summary>Its id — the same as its sub-feature's, <c>markdown</c>, <c>rtf</c> — and what a Writing page's <c>format</c> parameter names.</summary>
    string Id { get; }

    /// <summary>What the reader calls it, in their language.</summary>
    string DisplayName { get; }

    /// <summary>The extensions it opens, each with its dot, in lower case.</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>What Save as offers to write the document at <paramref name="path"/> as, the type it is usually kept as first.</summary>
    IReadOnlyList<WritingFileType> SaveTypesFor(string path);

    /// <summary>
    /// The name of the language the document at <paramref name="path"/> is written in, as the surface reads, draws and edits it by
    /// (<see cref="ContentLanguages.For"/>) — <see cref="ContentLanguages.MarkdownLanguage"/> for a markdown document.
    /// </summary>
    string WrittenIn(string path);

    /// <summary>What its bytes are read and written in, or null where that is found from the file — its mark, else its bytes — as a text file's is.</summary>
    Encoding? Encoding { get; }

    /// <summary>What a file of it is packed in, where some are — a Markdown Package — or null.</summary>
    IWritingPackage? Package => null;

    /// <summary>What carries the files a document shows or links to when it is saved somewhere else, or null where it names none.</summary>
    IWritingAttachments? Attachments => null;

    /// <summary>
    /// What writes a document as another of its file types reads it, where its file types hold the same document written two ways — OpenDocument's
    /// package and its flat file — or null where every one of them holds it alike.
    /// </summary>
    IWritingRespelling? Respelling => null;

    /// <summary>The views it can be shown in. The page offers a switch between them only where there is more than one.</summary>
    WritingViews Views { get; }

    /// <summary>Whether it has headings to list as an outline beside it. The page has no outline panel for a format that has none.</summary>
    bool HasOutline { get; }

    /// <summary>What the assistant counts through a document of it in: lines of its source, or the paragraphs it draws.</summary>
    WritingUnit Unit { get; }

    /// <summary>
    /// A document of it as the assistant reads, finds and edits it, a <see cref="Unit"/> at a time: lines of its source for a format written as
    /// it is typed; the paragraphs it draws, written as a reader writes them, for one written as formatting.
    /// </summary>
    IDocumentUnits UnitsOf(string source) => new LineUnits(source);

    /// <summary>
    /// Whether its source is what its writer types, so the whole of it may be written at once, as text, by the assistant. Not for a format whose
    /// source is formatting nobody sees, which a document written whole as words would throw away.
    /// </summary>
    bool WritesAsTyped { get; }

    /// <summary>
    /// Whether a document of it may be written in on the page. One that may not opens to be read: the page offers no editing of it, and the
    /// assistant only what reads it. It can still be saved as another file.
    /// </summary>
    bool CanBeEdited => true;

    /// <summary>How a document of it holds the ends of its lines: as the file writes them, or each as one line feed.</summary>
    WritingLineEnds LineEnds { get; }

    /// <summary>
    /// Why <paramref name="source"/>, read from a file this format was asked to open, is not a document of it — a file named as one that is
    /// something else — or null where it is one. A page shows nothing of a file it refuses, rather than its text drawn as a document. Asked of
    /// the document as read, so a long one is read only as far as telling takes.
    /// </summary>
    string? ReasonNotOpened(ContentDocument source) => null;
}

/// <summary>The views a document can be shown in.</summary>
[Flags]
public enum WritingViews
{
    /// <summary>As it is drawn, and written in as it is drawn.</summary>
    Rendered = 1,

    /// <summary>As it is written, its characters and nothing they draw.</summary>
    Source = 2,

    /// <summary>Both, side by side, held at one place in the document.</summary>
    Split = 4,
}

/// <summary>What the assistant counts through a document in, and so what it reads, finds and edits by.</summary>
public enum WritingUnit
{
    /// <summary>Lines of its source — a document whose source is what its writer types.</summary>
    SourceLines,

    /// <summary>The paragraphs it draws — a document whose source is formatting nobody reads.</summary>
    Paragraphs,
}

/// <summary>What a <see cref="WritingUnit"/> is called, in the words the assistant is told a document's units in.</summary>
public static class WritingUnitNames
{
    /// <summary>One of <paramref name="unit"/>: <c>line</c>, or <c>paragraph</c>.</summary>
    public static string Named(this WritingUnit unit) => unit == WritingUnit.Paragraphs ? "paragraph" : "line";
}

/// <summary>How a document holds the ends of its lines while it is open.</summary>
public enum WritingLineEnds
{
    /// <summary>As the file writes them — a return and a line feed, or a line feed — every character of the file as it is.</summary>
    AsWritten,

    /// <summary>
    /// Each as one line feed, which is how the language reads a line's end; written back as the file wrote them, so a file saved ends its
    /// lines as it did when it was opened.
    /// </summary>
    LineFeeds,
}

/// <summary>A type a document can be saved as: what the picker calls it, and the extensions it is written with, the usual one first.</summary>
public sealed record WritingFileType(string Name, string Extension);
