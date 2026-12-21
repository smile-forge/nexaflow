namespace Nexaflow.Markdown.Docx;

/// <summary>
/// What a document's font table part (<c>w:fonts</c>) says of each face its runs name: another name the face goes by
/// (<c>w:altName</c>) and the kind of face it is (<c>w:family</c> — roman, swiss, modern, script, decorative or auto), which is what
/// Word goes by to stand another face in for it where no face on the machine answers to its name.
/// </summary>
internal sealed class DocxFontTable
{
    public static DocxFontTable None { get; } = new(new Dictionary<string, DocxFontEntry>(StringComparer.OrdinalIgnoreCase));

    private readonly Dictionary<string, DocxFontEntry> _fonts;

    private DocxFontTable(Dictionary<string, DocxFontEntry> fonts) => _fonts = fonts;

    /// <summary>What the table says of the face named <paramref name="name"/>, or null where it does not list it.</summary>
    public DocxFontEntry? Listed(string name) => _fonts.GetValueOrDefault(name);

    /// <summary>What <paramref name="fonts"/> (<c>w:fonts</c>) lists — nothing where the document has no font table.</summary>
    public static DocxFontTable Of(DocxElement? fonts)
    {
        if (fonts is null) return None;

        var listed = new Dictionary<string, DocxFontEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var font in fonts.Elements(DocxSpaces.W, "font"))
            if (font.Attribute(DocxSpaces.W, "name") is { Length: > 0 } name)
                listed.TryAdd(name, new DocxFontEntry(DocxValues.Val(font.Child(DocxSpaces.W, "altName")), DocxValues.Val(font.Child(DocxSpaces.W, "family"))));

        return new DocxFontTable(listed);
    }
}

/// <summary>One face a font table lists: another name it goes by, and the kind of face it is.</summary>
internal sealed record DocxFontEntry(string? AltName, string? Family);
