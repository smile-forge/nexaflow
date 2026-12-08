using LibVLCSharp;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using VlcMedia = LibVLCSharp.Media;

namespace Nexaflow.Features.Video.Models;

/// <summary>What the parsed media says, read once: the info panel's sections, the picture's own size, and whether it carries text
/// tracks.</summary>
public sealed record MediaDescription(MediaInfo Info, uint VideoWidth, uint VideoHeight, bool HasSubtitles);

/// <summary>
/// Reads a parsed libVLC media's tracks into the sectioned label/value <see cref="MediaInfo"/> the info panel shows and the
/// assistant's media report states in English — File, then each Video, Audio and Subtitles track — with the one-line summary
/// the assistant's context carries.
/// </summary>
internal static class MediaInfoReader
{
    /// <param name="media">The media, already parsed.</param>
    /// <param name="fileName">The file's name as the user sees it.</param>
    /// <param name="container">The container, as its extension names it ("MP4").</param>
    /// <param name="size">The file's size in bytes, when it could be had.</param>
    public static MediaDescription Read(VlcMedia media, string fileName, string container, long? size)
    {
        var sections = new List<MediaInfoSection>();
        var durLabel = DurationFormatter.FormatMediaTime(TimeSpan.FromMilliseconds(Math.Max(0, media.Duration)));

        var file = new MediaInfoSection { Header = Str.Get("Video.Info.Section.File"), ReportHeader = "File" };
        file.Rows.Add(new(Str.Get("Video.Info.Field.Name"), fileName) { ReportLabel = "Name" });
        file.Rows.Add(new(Str.Get("Video.Info.Field.Container"), container) { ReportLabel = "Container" });
        if (size is { } bytes) file.Rows.Add(new(Str.Get("Video.Info.Field.Size"), SizeFormatter.FormatBytes(bytes)) { ReportLabel = "Size" });
        file.Rows.Add(new(Str.Get("Video.Info.Field.Duration"), durLabel) { ReportLabel = "Duration" });
        sections.Add(file);

        string videoSummary = "", audioSummary = "";
        uint videoWidth = 0, videoHeight = 0;

        AddTracks(media, TrackType.Video, sections, (sec, tr) =>
        {
            var v = tr.Data.Video;
            if (videoWidth == 0) { videoWidth = v.Width; videoHeight = v.Height; }
            var codec = CodecName(media, TrackType.Video, tr);
            sec.Rows.Add(new(Str.Get("Video.Info.Field.Codec"), codec) { ReportLabel = "Codec" });
            sec.Rows.Add(new(Str.Get("Video.Info.Field.Resolution"), $"{v.Width} × {v.Height}") { ReportLabel = "Resolution" });
            if (v.FrameRateDen > 0)
                sec.Rows.Add(new(Str.Get("Video.Info.Field.FrameRate"), $"{v.FrameRateNum / (double)v.FrameRateDen:0.##} fps")
                             { ReportLabel = "Frame rate" });
            if (tr.Bitrate > 0)
                sec.Rows.Add(new(Str.Get("Video.Info.Field.Bitrate"), $"{tr.Bitrate / 1000} kbps") { ReportLabel = "Bitrate" });
            if (videoSummary.Length == 0) videoSummary = $"{v.Width}×{v.Height} {codec}";
        });

        AddTracks(media, TrackType.Audio, sections, (sec, tr) =>
        {
            var a = tr.Data.Audio;
            var codec = CodecName(media, TrackType.Audio, tr);
            sec.Rows.Add(new(Str.Get("Video.Info.Field.Codec"), codec) { ReportLabel = "Codec" });
            sec.Rows.Add(new(Str.Get("Video.Info.Field.Channels"), ChannelLabel(a.Channels))
                         { ReportLabel = "Channels", ReportValue = ChannelReportLabel(a.Channels) });
            if (a.Rate > 0)
                sec.Rows.Add(new(Str.Get("Video.Info.Field.SampleRate"), $"{a.Rate / 1000.0:0.#} kHz") { ReportLabel = "Sample rate" });
            if (!string.IsNullOrWhiteSpace(tr.Language))
                sec.Rows.Add(new(Str.Get("Video.Info.Field.Language"), tr.Language!) { ReportLabel = "Language" });
            if (audioSummary.Length == 0) audioSummary = $"{codec} {ChannelReportLabel(a.Channels)}";
        });

        int subtitleCount = 0;
        AddTracks(media, TrackType.Text, sections, (sec, tr) =>
        {
            subtitleCount++;
            var track = FirstNonEmpty(tr.Description, tr.Language, tr.Name) ?? tr.Id;
            sec.Rows.Add(track is null
                ? new(Str.Get("Video.Info.Field.Track"), Str.Get("Video.Info.UnnamedSubtitleTrack")) { ReportLabel = "Track", ReportValue = "subtitle" }
                : new MediaInfoRow(Str.Get("Video.Info.Field.Track"), track) { ReportLabel = "Track" });
            if (!string.IsNullOrWhiteSpace(tr.Language))
                sec.Rows.Add(new(Str.Get("Video.Info.Field.Language"), tr.Language!) { ReportLabel = "Language" });
        });

        var summary = string.Join(", ", new[] { videoSummary, durLabel, audioSummary }.Where(s => !string.IsNullOrEmpty(s)));
        var info = new MediaInfo { FileName = fileName, Sections = sections, Summary = summary };
        return new MediaDescription(info, videoWidth, videoHeight, subtitleCount > 0);
    }

    private static void AddTracks(VlcMedia media, TrackType type, List<MediaInfoSection> sections, Action<MediaInfoSection, MediaTrack> fill)
    {
        MediaTrackList? list = null;
        try
        {
            list = media.TrackList(type);
            if (list is null) return;
            int n = 0;
            foreach (var tr in Tracks(list))
            {
                int? number = list.Count > 1 ? ++n : null;
                var sec = new MediaInfoSection
                {
                    Header       = TrackSectionHeader(type, number),
                    ReportHeader = TrackSectionReportHeader(type, number),
                };
                try { fill(sec, tr); } catch { /* a track libVLC half-describes contributes what it does say */ }
                if (sec.Rows.Count > 0) sections.Add(sec);
            }
        }
        catch { /* no list of this kind: no section */ }
        finally { (list as IDisposable)?.Dispose(); }
    }

    /// <summary>The tracks of <paramref name="list"/>, by index: LibVLCSharp 4's own enumerator over a track list ends before its
    /// first track, so a <c>foreach</c> over the list sees none.</summary>
    internal static IEnumerable<MediaTrack> Tracks(MediaTrackList list)
    {
        for (uint i = 0; i < list.Count; i++)
            if (list[i] is { } track) yield return track;
    }

    /// <summary>A track section's title as the info panel shows it — "Audio", or "Audio #2" among several.</summary>
    private static string TrackSectionHeader(TrackType type, int? number) => (type, number) switch
    {
        (TrackType.Video, { } n) => Str.Format("Video.Info.Section.VideoNumberedFormat", n),
        (TrackType.Video, null)  => Str.Get("Video.Info.Section.Video"),
        (TrackType.Audio, { } n) => Str.Format("Video.Info.Section.AudioNumberedFormat", n),
        (TrackType.Audio, null)  => Str.Get("Video.Info.Section.Audio"),
        (_, { } n)               => Str.Format("Video.Info.Section.SubtitlesNumberedFormat", n),
        _                        => Str.Get("Video.Info.Section.Subtitles"),
    };

    /// <summary>A track section's title in the English media-info report for the assistant.</summary>
    private static string TrackSectionReportHeader(TrackType type, int? number)
    {
        var kind = type switch { TrackType.Video => "Video", TrackType.Audio => "Audio", _ => "Subtitles" };
        return number is { } n ? $"{kind} #{n}" : kind;
    }

    private static string CodecName(VlcMedia media, TrackType type, MediaTrack tr)
    {
        try
        {
            var desc = media.CodecDescription(type, tr.Codec);
            if (!string.IsNullOrWhiteSpace(desc)) return desc!;
        }
        catch { /* no description: the four-character code below */ }
        return FourCc(tr.Codec);
    }

    internal static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    internal static string FourCc(uint codec)
    {
        Span<char> c =
        [
            (char)(codec        & 0xFF),
            (char)((codec >> 8)  & 0xFF),
            (char)((codec >> 16) & 0xFF),
            (char)((codec >> 24) & 0xFF),
        ];
        var s = new string(c).Trim('\0', ' ');
        return string.IsNullOrWhiteSpace(s) ? codec.ToString() : s.ToUpperInvariant();
    }

    /// <summary>The channel layout as the info panel shows it.</summary>
    internal static string ChannelLabel(uint channels) => channels switch
    {
        0 => "—",
        1 => Str.Get("Video.Info.Channels.Mono"),
        2 => Str.Get("Video.Info.Channels.Stereo"),
        6 => "5.1",
        8 => "7.1",
        _ => Str.Format("Video.Info.Channels.CountFormat", channels),
    };

    /// <summary>The channel layout in English, for the summary and the report the assistant reads.</summary>
    internal static string ChannelReportLabel(uint channels) => channels switch
    {
        0 => "—",
        1 => "Mono",
        2 => "Stereo",
        6 => "5.1",
        8 => "7.1",
        _ => $"{channels} ch",
    };
}
