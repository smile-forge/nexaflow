using System;
using System.IO;
using System.Threading;
using Nexaflow.Services.Initiatives.Hosting.Ipc;

namespace Nexaflow.Services.Initiatives.Cli.Daemon;

/// <summary>
/// The connection a command's caller is waiting on: says every <see cref="Beat"/> that the command is still in hand, and
/// carries the answer when there is one.
/// <para>
/// Said on the connection that already exists, so hearing it depends on nothing else: not on another connection being
/// taken, nor on the process still taking any — one told to stop closes its pipe and goes on finishing what it has. And
/// said from a thread of its own: builds and compilations run in this process and can hold every pool thread for as long
/// as they last, which is exactly when a caller most needs to hear that the process is alive.
/// </para>
/// <para>
/// It is also how a caller's leaving is noticed. Speaking to one that has gone fails, so work nobody will read the answer
/// to is stopped within a beat rather than run to its end.
/// </para>
/// </summary>
internal sealed class CallerLine : IDisposable
{
    /// <summary>How often a waiting caller hears that its command is still in hand.</summary>
    internal static readonly TimeSpan Beat = TimeSpan.FromSeconds(1);

    private readonly Stream _connection;
    private readonly Func<DaemonWorkStatus> _status;
    private readonly Action _left;
    private readonly ManualResetEventSlim _ended = new();
    private readonly Lock _speaking = new();
    private bool _answered;

    /// <summary>Starts speaking. <paramref name="left"/> runs once, on this line's thread, if the caller goes first.</summary>
    public CallerLine(Stream connection, Func<DaemonWorkStatus> status, Action left)
    {
        _connection = connection;
        _status     = status;
        _left       = left;
        new Thread(KeepSpeaking) { IsBackground = true, Name = "nfi caller line" }.Start();
    }

    /// <summary>Sends the answer, after which nothing more is said.</summary>
    public void Answer(DaemonResponse response)
    {
        lock (_speaking)
        {
            _answered = true;
            DaemonProtocol.Write(_connection, new DaemonReply(null, response));
        }
    }

    public void Dispose() => _ended.Set();

    private void KeepSpeaking()
    {
        while (!_ended.Wait(Beat))
        {
            try
            {
                lock (_speaking)
                {
                    if (_answered) return;
                    DaemonProtocol.Write(_connection, new DaemonReply(_status(), null));
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
            {
                if (!_ended.IsSet) _left();
                return;
            }
        }
    }
}
