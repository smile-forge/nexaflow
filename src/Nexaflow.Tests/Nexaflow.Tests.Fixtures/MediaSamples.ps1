<#
.SYNOPSIS
  Regenerates AudioFormatSamples.cs and VideoFormatSamples.cs: a short clip of every audio and video format the file map opens beyond WAV and MP4, encoded by
  ffmpeg — the tool real files of these kinds come from — and embedded as base64, because the fixtures library takes no dependencies
  and every machine's corpus must be the same bytes.

.DESCRIPTION
  Each clip is encoded bit-exact (no encoder version, date or metadata written), so running this again with the same ffmpeg writes
  the same file. Each is read back with ffprobe before it is kept: a clip that does not hold the stream it was made for stops the run.
  Audio: a quarter second of a 440 Hz tone, mono, 22.05 kHz. Video: six frames of ffmpeg's test pattern, 64×48 at 24 frames a second (a rate every one of these formats takes).

.PARAMETER Folder
  Where to write AudioFormatSamples.cs and VideoFormatSamples.cs; beside this script by default.
#>
param([string]$Folder = $PSScriptRoot)

$ErrorActionPreference = 'Stop'
foreach ($tool in 'ffmpeg', 'ffprobe') { if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool is not on PATH" } }

$work = Join-Path ([IO.Path]::GetTempPath()) "nexaflow-media-samples-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
New-Item -ItemType Directory $work | Out-Null

$quiet = @('-hide_banner', '-loglevel', 'error', '-y')
$exact = @('-fflags', '+bitexact', '-flags:v', '+bitexact', '-flags:a', '+bitexact', '-map_metadata', '-1')
$tone = @('-f', 'lavfi', '-i', 'sine=frequency=440:sample_rate=22050:duration=0.25')
$pattern = @('-f', 'lavfi', '-i', 'testsrc=size=64x48:rate=24:duration=0.25')
$h264 = @('-c:v', 'libx264', '-profile:v', 'baseline', '-pix_fmt', 'yuv420p', '-threads', '1')

# name, the stream it must hold, its input, then the output's own options
$clips = @(
    @('tone.aac',   'audio', $tone, @('-c:a', 'aac', '-ac', '1', '-f', 'adts')),
    @('tone.flac',  'audio', $tone, @('-c:a', 'flac', '-ac', '1')),
    @('tone.m4a',   'audio', $tone, @('-c:a', 'aac', '-ac', '1')),
    @('tone.mp3',   'audio', $tone, @('-c:a', 'libmp3lame', '-ac', '1', '-b:a', '32k', '-id3v2_version', '0', '-write_xing', '0')),
    @('tone.ogg',   'audio', $tone, @('-c:a', 'libvorbis', '-ac', '1')),
    @('tone.opus',  'audio', $tone, @('-c:a', 'libopus', '-ac', '1', '-ar', '48000')),
    @('tone.wma',   'audio', $tone, @('-c:a', 'wmav2', '-ac', '1')),
    @('pattern.3gp',  'video', $pattern, $h264 + @('-f', '3gp')),
    @('pattern.avi',  'video', $pattern, $h264),
    @('pattern.flv',  'video', $pattern, $h264),
    @('pattern.m2ts', 'video', $pattern, $h264 + @('-f', 'mpegts', '-mpegts_m2ts_mode', '1')),
    @('pattern.m4v',  'video', $pattern, $h264 + @('-f', 'mp4')),
    @('pattern.mkv',  'video', $pattern, $h264),
    @('pattern.mov',  'video', $pattern, $h264),
    @('pattern.mpeg', 'video', $pattern, @('-c:v', 'mpeg1video', '-f', 'mpeg')),
    @('pattern.mpg',  'video', $pattern, @('-c:v', 'mpeg2video', '-f', 'vob')),
    @('pattern.ogv',  'video', $pattern, @('-c:v', 'libtheora')),
    @('pattern.webm', 'video', $pattern, @('-c:v', 'libvpx', '-b:v', '64k', '-threads', '1')),
    @('pattern.wmv',  'video', $pattern, @('-c:v', 'wmv2', '-f', 'asf'))
)

$entries = foreach ($clip in $clips) {
    $name, $kind, $input, $output = $clip
    $file = Join-Path $work $name
    & ffmpeg @quiet @input @output @exact $file
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg could not write $name" }
    $held = & ffprobe -v error -show_entries stream=codec_type -of csv=p=0 $file | ForEach-Object { ($_ -split ',')[0] }
    if ($held -notcontains $kind) { throw "$name holds no $kind stream (it holds: $held)" }
    [pscustomobject]@{ Name = $name; Kind = $kind; Base64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($file)) }
}
Remove-Item -Recurse -Force $work

$version = ((& ffmpeg -hide_banner -version)[0] -split ' ')[2]
$field = { param($n) ($n -replace '[^A-Za-z0-9]', '_') }

# One set per player, so each set's clips open in the one viewer that plays them.
$sets = @(
    @('AudioFormatSamples', 'audio-formats', 'audio', 'a quarter second of a 440 Hz tone, mono at 22.05 kHz'),
    @('VideoFormatSamples', 'video-formats', 'video', "six frames of ffmpeg's test pattern at 64×48, 24 a second")
)
foreach ($set in $sets) {
    $class, $subdirectory, $kind, $what = $set
    $mine = $entries | Where-Object Kind -eq $kind
    $cs = [Text.StringBuilder]::new("namespace Nexaflow.Tests.Fixtures;`n")
    [void]$cs.Append(@"

/// <summary>
/// A short clip of every $kind format the file map opens beyond the base set, encoded by ffmpeg $version — what real files of these
/// kinds are made with — so the player is tested against real encoders' output: $what. Embedded as base64 because this library takes
/// no dependencies; <c>MediaSamples.ps1</c> beside this file regenerates it, bit-exact, so the same ffmpeg writes the same bytes.
/// </summary>
internal sealed class $class : ISampleSet
{
    public string SubDirectory => "$subdirectory";

    public IReadOnlyList<SampleFile> Files { get; } =
    [

"@)
    foreach ($e in $mine) { [void]$cs.Append("        SampleFile.Raw(""$($e.Name)"", Convert.FromBase64String($(& $field $e.Name))),`n") }
    [void]$cs.Append("    ];`n")
    foreach ($e in $mine) {
        [void]$cs.Append("`n    private const string $(& $field $e.Name) =`n")
        $chunks = [regex]::Matches($e.Base64, '.{1,120}') | ForEach-Object { "        ""$($_.Value)""" }
        [void]$cs.Append(($chunks -join " +`n") + ";`n")
    }
    [void]$cs.Append("}`n")
    $out = Join-Path $Folder "$class.cs"
    [IO.File]::WriteAllText($out, $cs.ToString(), [Text.UTF8Encoding]::new($false))
    "wrote $out — $($mine.Count) clips"
}
