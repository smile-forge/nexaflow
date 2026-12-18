using Nexaflow.Features.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.Model;

/// <summary>How the file browser lists a folder, remembered for every browser tab: set from the strip above the actions, or
/// in Options.</summary>
public sealed class FileBrowsingConfig : IFeatureConfig
{
    public string ConfigName   => "filebrowsing";
    public string FriendlyName => Str.Get("WindowsFileSystem.Config.Browsing");

    /// <summary>Whether hidden and system files are listed, in the list and the tree. Off, they are left out and counted under
    /// the list.</summary>
    [ConfigDisplayName("WindowsFileSystem.Config.Browsing.ShowHiddenFiles")]
    public bool ShowHiddenFiles { get; set; }

    /// <summary>Whether the list is arranged by Smart: what the reader is likely to want first, under headings that suit the kind of
    /// place, files named alike stacked. Off, it lists folders first, by the column chosen.</summary>
    [ConfigDisplayName("WindowsFileSystem.Config.Browsing.Smart")]
    public bool Smart { get; set; } = true;

    /// <summary>When the reader last opened each file and went into each folder, the newest <see cref="Services.BrowsingHistory.MostRemembered"/>
    /// kept — what Smart counts a row as touched by. Not an Options setting: written as the reader browses.</summary>
    public Dictionary<string, DateTime> Touched { get; set; } = [];

    /// <summary>How many times the reader opened each type of file, by extension — a type they open is one Smart keeps in view.
    /// Not an Options setting: written as the reader browses.</summary>
    public Dictionary<string, int> OpenedTypes { get; set; } = [];
}
