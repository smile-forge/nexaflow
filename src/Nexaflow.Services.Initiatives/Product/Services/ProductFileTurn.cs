using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Nexaflow.Services.Initiatives.Product.Services;

/// <summary>
/// A turn at one product file, held while it is read or written: whoever else is at the file waits. A file being written can be read by
/// nobody and one being read can be written by nobody, and a product's are kept by several at once — each page over it, the graph
/// following the tree, <c>nfi</c> beside the app — so without turns a save fails because a page happened to be reading. Named for the
/// file, so it holds between processes.
/// </summary>
internal sealed class ProductFileTurn : IDisposable
{
    /// <summary>
    /// How long a turn is waited for. One lasts as long as a file takes to read or write, so past this whoever holds it is stopped
    /// rather than busy, and the file is gone to without it — the system then says what stands in the way.
    /// </summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(10);

    private readonly Mutex? _held;

    private ProductFileTurn(Mutex? held) => _held = held;

    /// <summary>Waits for a turn at the file at <paramref name="path"/>. Let go on the thread that took it.</summary>
    public static ProductFileTurn At(string path)
    {
        Mutex turn;
        try { turn = new Mutex(initiallyOwned: false, NameOf(path)); }
        catch (UnauthorizedAccessException) { return new(null); }   // held by a process run as administrator, which this one may not wait on

        try
        {
            if (turn.WaitOne(Longest)) return new(turn);
        }
        catch (AbandonedMutexException) { return new(turn); }   // its holder ended without letting go: the turn is this one's

        turn.Dispose();
        return new(null);
    }

    /// <summary>One name for a file however its path is written; a digest, since a name may hold no separator.</summary>
    private static string NameOf(string path)
    {
        var whole = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows()) whole = whole.ToUpperInvariant();

        return "Nexaflow.Product." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(whole)));
    }

    public void Dispose()
    {
        if (_held is null) return;
        _held.ReleaseMutex();
        _held.Dispose();
    }
}
