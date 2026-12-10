using System.Collections.Concurrent;
using System.Runtime.Versioning;

using Nexaflow.IO.Common.Shell;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// The shell's name for a kind of file — "Text Document", "File folder" — as Explorer's Type column shows it. Read from the
/// registry once per extension and kept, so a background enumerator can name every row it builds.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ShellFileTypes : IFileTypeNames
{
    private readonly ConcurrentDictionary<(string Extension, bool IsFolder), string> _names = new();

    public string NameFor(string extension, bool isFolder) =>
        _names.GetOrAdd((isFolder ? string.Empty : extension.ToLowerInvariant(), isFolder), static key =>
        {
            string name = ShellInterop.TypeName(key.Extension, key.IsFolder);
            return name.Length > 0 ? name : key.Extension.TrimStart('.').ToUpperInvariant();
        });
}
