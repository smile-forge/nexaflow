namespace Nexaflow.Icons;

/// <summary>What a row asks to be drawn as.</summary>
/// <param name="Path">The row's path. For a <paramref name="NameOnly"/> row, anything ending in its name — only the extension is read.</param>
/// <param name="NameOnly">The row is not on disk (an entry inside an archive or a disk image), so only the kind of file it is counts.</param>
/// <param name="Stamp">The row's last-write time in ticks, so a file that changed is asked about again.</param>
public readonly record struct FileIconQuery(string Path, bool IsFolder, bool NameOnly, long Stamp, ShellIconSize Size);
