

namespace Nexaflow.IO.Common.Listing;

/// <summary>A real folder's rows, read straight from the file system as the OS lists them — with what only the OS knows of
/// each, such as a synced file's cloud state, in the same one pass.</summary>
public interface IDirectoryLister
{
    /// <summary>
    /// The entries of <paramref name="directory"/>, lazily. Opening it throws as <see cref="DirectoryInfo"/> would — not
    /// found, access denied — and a failure part way through ends the listing with what was read.
    /// </summary>
    IEnumerable<ListedEntry> Enumerate(string directory);
}
