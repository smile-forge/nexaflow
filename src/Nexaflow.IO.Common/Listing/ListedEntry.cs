using Nexaflow.IO.Common.Cloud;

namespace Nexaflow.IO.Common.Listing;

/// <summary>One entry of a directory, as its listing gave it — with the cloud sync state the listing carries for free.</summary>
public readonly record struct ListedEntry(string Name, FileAttributes Attributes, long Size, DateTime LastWriteTime, CloudFileState CloudState)
{
    public bool IsDirectory => (Attributes & FileAttributes.Directory) != 0;
}
