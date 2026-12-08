# Sound fixtures

Two seconds of a 440 Hz sine at an eighth of full scale, in each format `SoundFiles` reads with a decoder of its own or
leans on Windows for: Ogg Vorbis and Ogg Opus (decoded by NVorbis and Concentus) and MP3 (Media Foundation). Made once
with FFmpeg's own sine source and checked in, because nothing in .NET writes Vorbis, and kept small:

```powershell
ffmpeg -f lavfi -i "sine=frequency=440:sample_rate=44100:duration=2" -ac 2 -c:a libvorbis -q:a 4 -map_metadata -1 -fflags +bitexact tone-440hz-44100-stereo.ogg
ffmpeg -f lavfi -i "sine=frequency=440:sample_rate=48000:duration=2" -ac 1 -c:a libopus -b:a 64k -map_metadata -1 -fflags +bitexact tone-440hz-mono.opus
ffmpeg -f lavfi -i "sine=frequency=440:sample_rate=44100:duration=2" -ac 2 -c:a libmp3lame -b:a 128k -map_metadata -1 -fflags +bitexact tone-440hz-44100-stereo.mp3
```

The Opus file is mono on purpose: Opus is decoded to stereo whatever the stream holds.
