using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Audio.Models;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Audio.ViewModels;

/// <summary>
/// The editable ID3 / metadata panel for the current track. Holds the fields, tracks a dirty flag, and
/// delegates the actual write back to the parent via <see cref="_saveAsync"/> (the parent must release
/// the playback engine first so TagLib can open the file for writing).
/// </summary>
public partial class TagEditorViewModel : ObservableObject
{
    private readonly IShellServices _shell;

    /// <summary>The runtime's file system a picked picture is read through.</summary>
    private readonly IVirtualFileSystem _vfs;
    private readonly Func<TrackTags, byte[]?, bool, Task<bool>> _saveAsync;

    private byte[]? _newArt;
    private bool _replaceArt;
    private bool _loading;

    /// <param name="canSave">Whether the track's tags may be written: TagLib rewrites the file with Windows' own calls, which
    /// only a file of this PC may be changed by — a location's file shows its tags, not to change.</param>
    public TagEditorViewModel(TrackTags tags, IShellServices shell, IVirtualFileSystem vfs,
                              Func<TrackTags, byte[]?, bool, Task<bool>> saveAsync, bool canSave = true)
    {
        _shell = shell;
        _vfs = vfs;
        _saveAsync = saveAsync;
        CanSave = canSave;
        Load(tags);
    }

    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _artist = string.Empty;
    [ObservableProperty] private string _album = string.Empty;
    [ObservableProperty] private string _genre = string.Empty;
    [ObservableProperty] private string _comment = string.Empty;
    [ObservableProperty] private string _year = string.Empty;
    [ObservableProperty] private string _track = string.Empty;

    /// <summary>The cover as it will be saved — the file's own, a picked picture, or null once removed — as encoded bytes the
    /// view decodes to show.</summary>
    [ObservableProperty] private byte[]? _artPreview;

    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private bool _isSaving;

    /// <summary>Whether the tags may be changed here; where not, they are shown to read.</summary>
    public bool CanSave { get; }

    /// <summary>The fields are for reading only, as on a location's file.</summary>
    public bool IsReadOnly => !CanSave;

    private void Load(TrackTags tags)
    {
        _loading = true;
        Title = tags.Title;
        Artist = tags.Artist;
        Album = tags.Album;
        Genre = tags.Genre;
        Comment = tags.Comment;
        Year = tags.Year > 0 ? tags.Year.ToString(CultureInfo.InvariantCulture) : string.Empty;
        Track = tags.Track > 0 ? tags.Track.ToString(CultureInfo.InvariantCulture) : string.Empty;
        ArtPreview = tags.AlbumArt is { Length: > 0 } art ? art : null;
        _newArt = null;
        _replaceArt = false;
        IsDirty = false;
        _loading = false;
    }

    [RelayCommand]
    private async Task PickArtAsync()
    {
        var path = await _shell.PickOpenFileAsync([".jpg", ".jpeg", ".png", ".bmp"]);
        if (!string.IsNullOrEmpty(path)) await UseArtFromAsync(path);
        }

        /// <summary>Makes the picture at <paramref name="path"/> the cover, as picking it does; false, with the page's error, when it cannot be read.</summary>
        public async Task<bool> UseArtFromAsync(string path)
        {
            try
            {
                _newArt = await _vfs.ReadAllBytesAsync(path);
                _replaceArt = true;
                ArtPreview = _newArt;
                IsDirty = true;
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                _shell.ShowError(Str.Get("Audio.Error.ReadImageFailed"));
                return false;
            }
        }

    [RelayCommand]
    private void RemoveArt()
    {
        _newArt = null;
        _replaceArt = true;
        ArtPreview = null;
        IsDirty = true;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!CanSave) return;   // shown to read, as a location's track is: nothing reaches the file
        IsSaving = true;
        var tags = BuildTags();
        bool ok = await _saveAsync(tags, _newArt, _replaceArt);
        IsSaving = false;
        if (ok)
        {
            IsDirty = false;
            _replaceArt = false;
            _newArt = null;
        }
    }

    private TrackTags BuildTags() => new()
    {
        Title = Title?.Trim() ?? string.Empty,
        Artist = Artist?.Trim() ?? string.Empty,
        Album = Album?.Trim() ?? string.Empty,
        Genre = Genre?.Trim() ?? string.Empty,
        Comment = Comment ?? string.Empty,
        Year = ParseUint(Year),
        Track = ParseUint(Track),
    };

    private static uint ParseUint(string? s) =>
        uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    // ── Dirty tracking ──────────────────────────────────────────────────────
    partial void OnTitleChanged(string value) => Touch();
    partial void OnArtistChanged(string value) => Touch();
    partial void OnAlbumChanged(string value) => Touch();
    partial void OnGenreChanged(string value) => Touch();
    partial void OnCommentChanged(string value) => Touch();
    partial void OnYearChanged(string value) => Touch();
    partial void OnTrackChanged(string value) => Touch();

    private void Touch()
    {
        if (!_loading) IsDirty = true;
    }
}
