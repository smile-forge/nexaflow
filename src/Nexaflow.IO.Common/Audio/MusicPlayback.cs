using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nexaflow.IO.Common.Audio;

/// <summary>
/// A song played to the default speakers on a thread of its own, from the first note again when it ends, paused and resumed with
/// whatever it plays beside — a slideshow. Windows' audio engine brings its 48 kHz stereo to the speakers' own rate and channels.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class MusicPlayback : IDisposable
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly Thread _thread;
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _paused, _disposed;

    /// <exception cref="COMException">The song cannot be read, or there are no speakers to play it to.</exception>
    public MusicPlayback(string path)
    {
        _path = path;
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "music playback" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
        _opened.Task.GetAwaiter().GetResult();
    }

    public bool IsPaused { get { lock (_gate) return _paused; } }

    public void Pause()  { lock (_gate) _paused = true; }

    public void Resume() { lock (_gate) _paused = false; }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        _thread.Join();
    }

    private void Run()
    {
        MusicReader? song = null;
        IAudioClient2? client = null;
        IAudioRenderClient? render = null;
        try
        {
            song = new MusicReader(_path);
            client = WasapiStreams.Open(WasapiStreams.DefaultEndpoint(WasapiStreams.RenderFlow, WasapiStreams.ConsoleRole),
                                        communications: false, MusicReader.SampleRate, bufferMs: 200, channels: MusicReader.Channels);
            WasapiStreams.Check(client.GetBufferSize(out uint bufferFrames));
            render = WasapiStreams.Render(client);
            _opened.TrySetResult();

            var pcm = new short[bufferFrames * MusicReader.Channels];
            var frames = new float[pcm.Length];
            bool started = false;
            while (true)
            {
                Thread.Sleep(20);
                bool paused;
                lock (_gate)
                {
                    if (_disposed) break;
                    paused = _paused;
                }
                if (paused)
                {
                    if (started) { WasapiStreams.Check(client.Stop()); started = false; }
                    continue;
                }

                WasapiStreams.Check(client.GetCurrentPadding(out uint padding));
                int room = (int)(bufferFrames - padding);
                if (room <= 0) continue;
                int read = song.Read(pcm.AsSpan(0, room * MusicReader.Channels));
                if (song.Ended && read < room * MusicReader.Channels)
                {
                    song.Restart();
                    read += song.Read(pcm.AsSpan(read, room * MusicReader.Channels - read));
                }
                int filled = read / MusicReader.Channels;
                if (filled == 0) continue;
                for (int i = 0; i < filled * MusicReader.Channels; i++) frames[i] = pcm[i] / 32768f;
                WasapiStreams.Check(render.GetBuffer((uint)filled, out IntPtr data));
                Marshal.Copy(frames, 0, data, filled * MusicReader.Channels);
                WasapiStreams.Check(render.ReleaseBuffer((uint)filled, 0));
                if (!started) { WasapiStreams.Check(client.Start()); started = true; }
            }
            client.Stop();
        }
        catch (Exception failure)
        {
            _opened.TrySetException(failure);
        }
        finally
        {
            if (render is not null) Marshal.ReleaseComObject(render);
            if (client is not null) Marshal.ReleaseComObject(client);
            song?.Dispose();
        }
    }
}
