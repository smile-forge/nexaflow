using Nexaflow.Features.Video.Interop;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Video;

/// <summary>
/// The engine the videos share is made for the first, kept across one after another, and let go a while after the last closes — not
/// kept for the life of the app, nor made again for every video.
/// </summary>
[TestClass]
[CoversNode("video-surface")]
public class IdleSharedTests
{
    private sealed class Engine : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private static readonly TimeSpan Idle = TimeSpan.FromMilliseconds(150);

    [TestMethod]
    public void TwoAtOnce_ShareOne_MadeOnce()
    {
        var made = 0;
        var shared = new IdleShared<Engine>(() => { made++; return new Engine(); }, Idle);

        using var first = shared.Acquire();
        using var second = shared.Acquire();

        Assert.AreSame(first.Value, second.Value);
        Assert.AreEqual(1, made);
    }

    [TestMethod]
    public async Task TheLastLetGo_ReleasesItAfterTheIdle_NotBefore()
    {
        var shared = new IdleShared<Engine>(() => new Engine(), Idle);
        var lease = shared.Acquire();
        var engine = lease.Value;

        lease.Dispose();
        Assert.IsFalse(engine.Disposed, "not at once: the next video may be a moment away");

        await Until(() => engine.Disposed, "released once idle");
        Assert.IsFalse(shared.IsMade);
    }

    [TestMethod]
    public async Task OneTakenUpWithinTheIdle_KeepsTheSameOne()
    {
        var made = 0;
        var shared = new IdleShared<Engine>(() => { made++; return new Engine(); }, Idle);
        var engine = shared.Acquire().Value;
        shared.Acquire().Dispose();   // a lease taken and let go: the idle starts

        using var next = shared.Acquire();   // the next video, straight after
        await Task.Delay(Idle * 3);

        Assert.AreSame(engine, next.Value);
        Assert.IsFalse(engine.Disposed, "a release timed before the next lease no longer stands");
        Assert.AreEqual(1, made);
    }

    [TestMethod]
    public async Task AfterARelease_TheNextLease_MakesItAgain()
    {
        var made = 0;
        var shared = new IdleShared<Engine>(() => { made++; return new Engine(); }, Idle);
        var first = shared.Acquire();
        var engine = first.Value;
        first.Dispose();
        await Until(() => engine.Disposed, "released once idle");

        using var again = shared.Acquire();

        Assert.AreNotSame(engine, again.Value);
        Assert.AreEqual(2, made);
    }

    [TestMethod]
    public async Task ALeaseLetGoTwice_LetsGoOnce()
    {
        var shared = new IdleShared<Engine>(() => new Engine(), Idle);
        using var held = shared.Acquire();
        var other = shared.Acquire();

        other.Dispose();
        other.Dispose();
        await Task.Delay(Idle * 3);

        Assert.IsFalse(held.Value.Disposed, "the lease still held keeps it");
    }

    private static async Task Until(Func<bool> done, string because)
    {
        for (var waited = 0; waited < 100 && !done(); waited++) await Task.Delay(20);
        Assert.IsTrue(done(), because);
    }
}
