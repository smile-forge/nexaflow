using Nexaflow.IO.Common;

namespace Nexaflow.IO.Documents.Writing;

/// <summary>
/// For a format whose file types hold the same document written two ways — OpenDocument's package, its parts and pictures files of their own,
/// and its flat file, all of it one XML document — the text a document is read as written as the other file type reads it, for Save as between them.
/// </summary>
public interface IWritingRespelling
{
    /// <summary>Whether a document read from a file like <paramref name="from"/> is written as it reads to a file like <paramref name="to"/>.</summary>
    bool Alike(string from, string to);

    /// <summary>
    /// <paramref name="text"/>, read from a file like <paramref name="from"/> whose files are in <paramref name="folder"/>, as a file like
    /// <paramref name="to"/> reads it: the files it shows written into it, or written out of it into <paramref name="into"/>, where a file like
    /// <paramref name="to"/> keeps them beside its text.
    /// </summary>
    Task<string> RespellAsync(IVirtualFileSystem vfs, string text, string from, string? folder, string to, string into, CancellationToken ct);
}
