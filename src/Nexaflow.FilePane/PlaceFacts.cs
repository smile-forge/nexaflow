using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Nexaflow.FilePane;

/// <summary>Whether a place home lists has answered: listed at once as reading, then ready, stopped — there, but not running until it is
/// opened, which starts it — or not there.</summary>
public enum PlaceStatus { Reading, Ready, Unavailable, Stopped }

/// <summary>The picture a place home lists is drawn with.</summary>
public enum PlaceIcon { Disk, SolidState, Network, Removable, Optical, Cloud, Linux, Phone, Folder }

/// <summary>
/// What a place home lists turned out to be — a drive, a distro, a phone: listed at once as reading, each settled as its owner
/// hears back from it, so a slow or unplugged one keeps nobody waiting.
/// </summary>
public sealed class PlaceFacts : INotifyPropertyChanged
{
    private PlaceStatus _status = PlaceStatus.Reading;
    private PlaceIcon _icon;
    private long _usedBytes;
    private long _totalBytes;
    private string _fileSystem = string.Empty;
    private string _kindLabel = string.Empty;
    private bool _hasChildren;

    private string? _note;

    public PlaceStatus Status { get => _status; set => Set(ref _status, value); }

    /// <summary>It can be gone into: ready, or stopped — which going into starts.</summary>
    public bool CanGoInto => _status is PlaceStatus.Ready or PlaceStatus.Stopped;

    public PlaceIcon Icon { get => _icon; set => Set(ref _icon, value); }

    /// <summary>Bytes in use on it.</summary>
    public long UsedBytes { get => _usedBytes; set => Set(ref _usedBytes, value); }

    /// <summary>What it holds in all.</summary>
    public long TotalBytes { get => _totalBytes; set => Set(ref _totalBytes, value); }

    /// <summary>Its format — "NTFS", "ext4", "MTP".</summary>
    public string FileSystem { get => _fileSystem; set => Set(ref _fileSystem, value); }

    /// <summary>What kind of place it is, in words — "Local Disk", "Linux", "Phone".</summary>
    public string KindLabel { get => _kindLabel; set => Set(ref _kindLabel, value); }

    /// <summary>It holds folders: its node in the tree gets an expander once it is ready.</summary>
    public bool HasChildren { get => _hasChildren; set => Set(ref _hasChildren, value); }

    /// <summary>What hovering it says — why it cannot be reached, or that opening it starts it — or null for nothing.</summary>
    public string? Note { get => _note; set => Set(ref _note, value); }

    /// <summary>Takes on a newer reading of the same place.</summary>
    public void TakeOn(PlaceFacts fresh)
    {
        Status      = fresh._status;
        Icon        = fresh._icon;
        UsedBytes   = fresh._usedBytes;
        TotalBytes  = fresh._totalBytes;
        FileSystem  = fresh._fileSystem;
        KindLabel   = fresh._kindLabel;
        HasChildren = fresh._hasChildren;
        Note        = fresh._note;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
