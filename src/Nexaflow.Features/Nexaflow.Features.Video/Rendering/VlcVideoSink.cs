using System.Runtime.InteropServices;
using VlcMediaPlayer = LibVLCSharp.MediaPlayer;

namespace Nexaflow.Features.Video.Rendering;

/// <summary>
/// Takes libVLC's decoded frames through its video callbacks rather than giving it a native window, so the picture is something the
/// page paints itself — overlays, click handling, fullscreen and two views of one player behave like any other control.
/// <para>
/// libVLC decodes into one of two native buffers off the UI thread, swapped when a frame is displayed; <see cref="CopyLatest"/>
/// copies the last displayed one out for a surface, on the surface's own thread. Every frame displayed moves a count on, which is
/// how each reader knows whether there is anything new to copy.
/// </para>
/// </summary>
internal sealed class VlcVideoSink : IVideoFrames, IDisposable
{
    // Delegates are held in fields so the GC can't collect them while libvlc holds the native pointers.
    private readonly VlcMediaPlayer.LibVLCVideoFormatCb _formatCb;
    private readonly VlcMediaPlayer.LibVLCVideoCleanupCb _cleanupCb;
    private readonly VlcMediaPlayer.LibVLCVideoLockCb _lockCb;
    private readonly VlcMediaPlayer.LibVLCVideoUnlockCb _unlockCb;
    private readonly VlcMediaPlayer.LibVLCVideoDisplayCb _displayCb;

    private readonly object _sync = new();
    private IntPtr _bufWrite, _bufRead;
    private int _width, _height, _stride, _size;
    private long _displayed;
    private bool _disposed;
    private bool _hasOutput;

    // Signalled when libvlc has torn down the video output (Cleanup ran) — the point after which no decode thread touches the
    // buffers again. Runs continuations off the signalling (native) thread.
    private readonly TaskCompletionSource _outputStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public VlcVideoSink(VlcMediaPlayer mp)
    {
        _formatCb  = Format;
        _cleanupCb = Cleanup;
        _lockCb    = Lock;
        _unlockCb  = Unlock;
        _displayCb = Display;

        mp.SetVideoFormatCallbacks(_formatCb, _cleanupCb);
        mp.SetVideoCallbacks(_lockCb, _unlockCb, _displayCb);
    }

    public event Action? FrameArrived;

    public int Width  { get { lock (_sync) return _width; } }
    public int Height { get { lock (_sync) return _height; } }

    /// <summary>True once libvlc has allocated output buffers (a video output exists) and not yet torn it down. The owner uses this
    /// to decide whether teardown must wait for <see cref="OutputStopped"/>.</summary>
    public bool HasOutput { get { lock (_sync) return _hasOutput; } }

    /// <summary>Completes when libvlc's video output has been destroyed (its <see cref="Cleanup"/> callback ran) — no decode thread
    /// will write into the buffers again — or on <see cref="Dispose"/> when no output ever existed. The owner MUST await this before
    /// releasing the player and this sink; libvlc 4's <c>Stop()</c> is asynchronous, so freeing the buffers and delegates without
    /// this barrier races the decode thread and corrupts the heap.</summary>
    public Task OutputStopped => _outputStopped.Task;

    // ── libvlc callbacks (on decode threads) ────────────────────────────────

    private uint Format(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        int w = (int)width, h = (int)height;
        int stride = w * 4;

        // BGRA: the byte order the surface's bitmap is in.
        Marshal.Copy([(byte)'B', (byte)'G', (byte)'R', (byte)'A'], 0, chroma, 4);

        lock (_sync)
        {
            FreeBuffers();
            if (_disposed) return 0;
            _width    = w;
            _height   = h;
            _stride   = stride;
            _size     = stride * h;
            _bufWrite = Marshal.AllocHGlobal(_size);
            _bufRead  = Marshal.AllocHGlobal(_size);
            _hasOutput = true;
        }

        pitches = (uint)stride;
        lines   = (uint)h;
        return 1;   // one plane
    }

    private void Cleanup(ref IntPtr opaque)
    {
        lock (_sync) { FreeBuffers(); _hasOutput = false; }
        _outputStopped.TrySetResult();   // vout gone → the owner may now safely release the player and this sink
    }

    private IntPtr Lock(IntPtr opaque, IntPtr planes)
    {
        lock (_sync)
        {
            Marshal.WriteIntPtr(planes, 0, _bufWrite);
            return _bufWrite;
        }
    }

    private void Unlock(IntPtr opaque, IntPtr picture, IntPtr planes) { }

    private void Display(IntPtr opaque, IntPtr picture)
    {
        lock (_sync)
        {
            (_bufWrite, _bufRead) = (_bufRead, _bufWrite);   // the just-filled buffer becomes readable
            _displayed++;
        }
        FrameArrived?.Invoke();
    }

    // ── A surface's thread: copy the latest frame out ───────────────────────

    public unsafe bool CopyLatest(IntPtr destination, int destinationStride, int width, int height, ref long seen)
    {
        lock (_sync)
        {
            if (_displayed == seen || _bufRead == IntPtr.Zero || width != _width || height != _height) return false;

            byte* src = (byte*)_bufRead;
            byte* dst = (byte*)destination;
            if (destinationStride == _stride)
            {
                Buffer.MemoryCopy(src, dst, (long)destinationStride * _height, _size);
            }
            else
            {
                int row = Math.Min(_stride, destinationStride);
                for (int y = 0; y < _height; y++)
                    Buffer.MemoryCopy(src + (long)y * _stride, dst + (long)y * destinationStride, destinationStride, row);
            }

            seen = _displayed;
            return true;
        }
    }

    private void FreeBuffers()
    {
        if (_bufWrite != IntPtr.Zero) Marshal.FreeHGlobal(_bufWrite);
        if (_bufRead  != IntPtr.Zero) Marshal.FreeHGlobal(_bufRead);
        _bufWrite = _bufRead = IntPtr.Zero;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            FreeBuffers();   // safe: the owner disposes this only after OutputStopped, so Cleanup already freed
            _hasOutput = false;
        }
        FrameArrived = null;
        _outputStopped.TrySetResult();   // unblock a waiter even if no output was ever created
    }
}
