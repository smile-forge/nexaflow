using System.IO;

using Nexaflow.Syntax;

namespace Nexaflow.Features.Code.Model;

/// <summary>
/// The code map of a file, apart from how it is shown: its structure read from what is written (<see cref="CodeStructureExtractor"/>) and drawn
/// as the markdown the map panel shows (<see cref="CodeIntelligenceMarkdown"/>) — dependency links, a class diagram whose member rows link to
/// their declarations, the free functions — and a member's address resolved back to the line it is declared on, as the file now stands.
/// </summary>
public sealed class CodeMap
{
    private readonly CodeStructureExtractor _extractor = new();

    /// <summary>
    /// The map of <paramref name="text"/>, the file at <paramref name="filePath"/> written in <paramref name="grammar"/>, as markdown — or null
    /// where it declares nothing to map. One tree-sitter parse: cheap enough to draw again whenever writing pauses.
    /// </summary>
    public string? Draw(string grammar, string text, string filePath)
    {
        var outline = _extractor.Extract(grammar, text, Path.GetDirectoryName(filePath));
        return outline.HasContent ? CodeIntelligenceMarkdown.Build(filePath, outline) : null;
    }

    /// <summary>
    /// The line (from one) the member <paramref name="astPath"/> addresses is declared on in <paramref name="text"/> — re-found by name where it
    /// has moved — or null where the file no longer declares it.
    /// </summary>
    public int? LineOf(string grammar, string text, string astPath, string filePath) =>
        _extractor.ResolveLine(grammar, text, astPath, Path.GetDirectoryName(filePath));
}

/// <summary>
/// Where a link in the code map leads: a file, and — for a member row — the member in it, by its address (an AST path, which stays right as
/// the file is written above it). Written in the map as <c>file:///&lt;path&gt;#ast=&lt;escaped path&gt;</c>.
/// </summary>
public readonly record struct CodeMapLink(string FilePath, string? AstPath)
{
    private const string MemberKey = "#ast=";

    /// <summary>The link <paramref name="url"/> names, or null where it is not one of the map's — anything but a <c>file:</c> URL.</summary>
    public static CodeMapLink? Parse(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.IsFile) return null;

        var ast = uri.Fragment.StartsWith(MemberKey, StringComparison.Ordinal) ? Uri.UnescapeDataString(uri.Fragment[MemberKey.Length..]) : null;
        return new CodeMapLink(uri.LocalPath, ast);
    }

    /// <summary>Whether the link leads into <paramref name="path"/>, however either is spelled; false where either names no path at all.</summary>
    public bool LeadsInto(string path)
    {
        try
        {
            return string.Equals(Path.GetFullPath(FilePath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
