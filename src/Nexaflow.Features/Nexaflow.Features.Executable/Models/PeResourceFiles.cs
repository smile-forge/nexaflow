using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nexaflow.IO.Pe;

namespace Nexaflow.Features.Executable.Models;

/// <summary>
/// A resource written out as a file of its own: its bytes as something that opens — an icon group reassembled into a real
/// <c>.ico</c> rather than the directory bytes no image viewer reads — under a name and an extension that say what it is.
/// </summary>
internal static class PeResourceFiles
{
    /// <summary>
    /// The RT_* type a leaf sits under. The tree is built type → name → language, so a leaf's type is whichever root holds it —
    /// there is no type id on the leaf itself to read.
    /// </summary>
    public static string TypeOf(IEnumerable<InspectorNode> types, InspectorNode leaf)
        => types.FirstOrDefault(type => type.Descend().Contains(leaf))?.Label ?? "resource";

    /// <summary>What the resource's bytes are as a file: an icon group reassembled with its images, anything else as it is kept.</summary>
    public static byte[] BytesOf(PeImage image, PeResourceNode resource, string type)
        => IsIconGroup(type) ? PeIcons.Build(image, resource) ?? [] : image.ReadResource(resource);

    /// <summary>The extension a resource of <paramref name="type"/> opens as.</summary>
    public static string ExtensionFor(string type)
    {
        if (type.Contains("MANIFEST",  StringComparison.OrdinalIgnoreCase)) return ".manifest";
        if (type.Contains("HTML",      StringComparison.OrdinalIgnoreCase)) return ".html";
        if (type.Contains("BITMAP",    StringComparison.OrdinalIgnoreCase)) return ".bmp";
        if (type.Contains("ICON",      StringComparison.OrdinalIgnoreCase)) return ".ico";
        if (type.Contains("CURSOR",    StringComparison.OrdinalIgnoreCase)) return ".cur";
        if (type.Contains("TYPELIB",   StringComparison.OrdinalIgnoreCase)) return ".tlb";
        return ".bin";
    }

    /// <summary>The name one resource is offered to be saved as: the binary's, then the resource's.</summary>
    public static string SuggestedName(string binaryName, InspectorNode leaf, string type)
        => $"{Path.GetFileNameWithoutExtension(binaryName)}_{Sanitise(leaf.Label)}{ExtensionFor(type)}";

    /// <summary>The name a resource is written under when every one is extracted into a folder: its type, then its own name.</summary>
    public static string FolderName(InspectorNode leaf, string type)
        => Sanitise($"{type}_{leaf.Label}") + ExtensionFor(type);

    private static bool IsIconGroup(string type) => type.Contains("GROUP_ICON", StringComparison.OrdinalIgnoreCase);

    private static string Sanitise(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return cleaned.Length == 0 ? "resource" : cleaned;
    }
}
