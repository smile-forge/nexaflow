using System.Text;

using Nexaflow.Markdown.Export;
using Nexaflow.Markdown.Rtf;

namespace Nexaflow.IO.Documents;

/// <summary>
/// A document written out as an RTF file: the RTF the engine's own writer spells for it (<see cref="RtfWriter"/>), which is ASCII
/// whatever it says.
/// </summary>
public sealed class RtfDocumentWriter(RtfWriting? writing = null) : IDocumentWriter
{
    private readonly RtfWriter _writer = new(writing);

    /// <inheritdoc/>
    public void Write(ExportDocument document, Stream into)
    {
        var bytes = Encoding.ASCII.GetBytes(this.Written(document));
        into.Write(bytes, 0, bytes.Length);
    }

    /// <summary><paramref name="document"/> as RTF.</summary>
    public string Written(ExportDocument document) => _writer.Written(document);
}
