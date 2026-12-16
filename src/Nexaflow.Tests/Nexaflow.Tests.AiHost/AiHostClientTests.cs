using Nexaflow.AiHost.Client;
using Nexaflow.AiHost.Contracts;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.AiHost;

/// <summary>
/// The client's side of the host's life: starting it on demand, the handshake, requests and their end, and the
/// watchdogs that replace a host that dies or stops answering.
/// </summary>
[TestClass]
[CoversNode("ai-host")]
public class AiHostClientTests
{
    /// <summary>Watchdog limits short enough for a test to cross.</summary>
    private static readonly AiHostTimings Fast = new(
        HeartbeatInterval: TimeSpan.FromMilliseconds(50),
        HeartbeatTimeout:  TimeSpan.FromMilliseconds(500),
        CancelGrace:       TimeSpan.FromMilliseconds(500),
        CrashLimit:        3,
        CrashWindow:       TimeSpan.FromSeconds(2),
        ExitWait:          TimeSpan.FromSeconds(5));

    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(30);

    private static async Task<List<HostReply>> Describe(AiHostClient client, TimeSpan? stall = null, CancellationToken ct = default)
    {
        var replies = new List<HostReply>();
        await foreach (var reply in client.SendAsync(id => new DescribeHost(id), stall ?? Generous, ct))
            replies.Add(reply);
        return replies;
    }

    [TestMethod]
    public async Task TheHostStartsOnTheFirstRequest_AndServesTheNext()
    {
        var host = new FakeHost();
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);
        Assert.IsFalse(client.IsRunning, "nothing is started before it is needed");

        var first  = await Describe(client);
        var second = await Describe(client);

        Assert.AreEqual(1, host.Starts);
        Assert.IsTrue(client.IsRunning);
        Assert.AreEqual("fake", ((HostDescription)first.Single()).RuntimeVersion);
        Assert.AreEqual(1, second.Count);
    }

    [TestMethod]
    public async Task AHostIdleWithNothingHeld_IsClosed_AndTheNextRequestStartsAnother()
    {
        var host = new FakeHost();
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);
        int exits = 0;
        client.HostExited += (_, _) => Interlocked.Increment(ref exits);
        client.RetireWhenIdle(TimeSpan.FromMilliseconds(100), holding: () => false);

        await Describe(client);
        var first = host.Last!;
        await first.Exited.WaitAsync(Generous);

        Assert.IsFalse(first.WasKilled, "closed, not killed");
        Assert.IsFalse(client.IsRunning);
        Assert.AreEqual(0, exits, "a host closed for standing idle is no crash");
        await Describe(client);
        Assert.AreEqual(2, host.Starts);
    }

    [TestMethod]
    public async Task AHostHoldingModels_IsNeverClosedForStandingIdle()
    {
        var host = new FakeHost();
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);
        client.RetireWhenIdle(TimeSpan.FromMilliseconds(100), holding: () => true);

        await Describe(client);
        await Task.Delay(500);

        Assert.IsTrue(client.IsRunning);
        Assert.AreEqual(1, host.Starts);
    }

    [TestMethod]
    public async Task TheApp_SaysHelloWithTheTokenItStartedTheHostWith_AndItsName()
    {
        var host = new FakeHost();
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast, app: "a test app");

        await Describe(client);

        var (hello, token) = host.Greeted!.Value;
        Assert.AreEqual((token, AiHostProtocol.Version, "a test app"), (hello.Token, hello.ProtocolVersion, hello.App));
    }

    [TestMethod]
    public async Task AnAnswerFromAProcessTheAppDidNotStart_IsRefused()
    {
        var host = new FakeHost { WelcomesAs = 9999 };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);

        var ex = await Assert.ThrowsExactlyAsync<AiHostException>(() => Describe(client));

        Assert.AreEqual(AiHostFailure.Unavailable, ex.Failure);
        Assert.IsTrue(host.Last!.WasKilled, "a host that cannot prove itself is not left running");
    }

    [TestMethod]
    public async Task AHostThatTurnsTheAppAway_IsUnavailable_SayingWhy()
    {
        var host = new FakeHost { RefusesWith = "it speaks another protocol" };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);

        var ex = await Assert.ThrowsExactlyAsync<AiHostException>(() => Describe(client));

        Assert.AreEqual(AiHostFailure.Unavailable, ex.Failure);
        StringAssert.Contains(ex.Message, "it speaks another protocol");
    }

    [TestMethod]
    public async Task OnASystemWithNoWayToRunAHost_TheClientIsUnreachable_AndStartsNone()
    {
        var host = new FakeHost();
        await using var client = new AiHostClient(null, host, Fast);

        Assert.AreEqual(AiHostClient.NoSystem, client.Unreachable, "said before any request, as a stopped service is");
        var ex = await Assert.ThrowsExactlyAsync<AiHostException>(() => Describe(client));

        Assert.AreEqual(AiHostFailure.Unavailable, ex.Failure);
        Assert.AreEqual(AiHostClient.NoSystem, ex.Message);
        Assert.AreEqual(0, host.Starts, "nothing is started where nothing could tie it to the app");
    }

    [TestMethod]
    public async Task ARequestTheHostFails_ThrowsWithItsKind()
    {
        var host = new FakeHost { Serve = (r, c) => c.SendAsync(new Failed(r.RequestId, HostErrorKind.Refused, "over budget")) };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);

        var ex = await Assert.ThrowsExactlyAsync<AiHostException>(() => Describe(client));

        Assert.AreEqual((AiHostFailure.Request, HostErrorKind.Refused, "over budget"), (ex.Failure, ex.Kind, ex.Message));
        Assert.IsTrue(client.IsRunning, "a failed request leaves the host serving");
    }

    [TestMethod]
    public async Task AHostThatStopsAnsweringItsHeartbeat_IsKilled_AndTheNextRequestStartsAnother()
    {
        var host = new FakeHost { AnswerPings = false, Serve = FakeHost.Silent };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);
        var exited = new TaskCompletionSource<AiHostExitedEventArgs>();
        client.HostExited += (_, e) => exited.TrySetResult(e);

        var ex = await Assert.ThrowsExactlyAsync<AiHostException>(() => Describe(client));

        Assert.AreEqual(AiHostFailure.Lost, ex.Failure);
        StringAssert.Contains((await exited.Task.WaitAsync(Generous)).Reason, "stopped answering");
        Assert.IsTrue(host.Last!.WasKilled);

        host.AnswerPings = true;
        host.Serve = FakeHost.Describe;
        await Describe(client);
        Assert.AreEqual(2, host.Starts);
    }

    [TestMethod]
    public async Task TheAppStallingItself_IsNotTakenForAHungHost()
    {
        var clock = new SteppingClock();
        var host = new FakeHost { Serve = FakeHost.Describe };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast, clock);
        await Describe(client);

        // The app wakes from a pause far longer than the host is allowed to be silent: by its clock every answer it has is old.
        clock.Step(Fast.HeartbeatTimeout * 10);
        await Task.Delay(Fast.HeartbeatInterval * 6);

        await Describe(client);
        Assert.AreEqual(1, host.Starts, "the host it had is still the one serving");
        Assert.IsFalse(host.Last!.WasKilled);
    }

    /// <summary>The system's time, put forward at will — as a process sees it on waking from a pause.</summary>
    private sealed class SteppingClock : TimeProvider
    {
        private long _ahead;

        public void Step(TimeSpan by) => Interlocked.Add(ref _ahead, (long)(by.TotalSeconds * TimestampFrequency));

        public override long GetTimestamp() => base.GetTimestamp() + Interlocked.Read(ref _ahead);
    }

    [TestMethod]
    public async Task ARequestSilentPastItsStallLimit_KillsTheHost()
    {
        var host = new FakeHost { Serve = FakeHost.Silent };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);

        var ex = await Assert.ThrowsExactlyAsync<AiHostException>(() => Describe(client, TimeSpan.FromMilliseconds(300)));

        Assert.AreEqual(AiHostFailure.Lost, ex.Failure);
        Assert.IsTrue(host.Last!.WasKilled, "pings alone do not prove a request is moving");
    }

    [TestMethod]
    public async Task CancellingARequest_StopsItInTheHost_WhichKeepsServing()
    {
        var host = new FakeHost { Serve = FakeHost.Silent };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);
        using var cts = new CancellationTokenSource();

        var describing = Describe(client, ct: cts.Token);
        await host.RequestArrived.WaitAsync(Generous);
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => describing);

        Assert.AreEqual(1, host.CancelsReceived.Count);
        Assert.IsTrue(client.IsRunning);
        Assert.IsFalse(host.Last!.WasKilled);
    }

    [TestMethod]
    public async Task LeavingARequestEarly_StopsItInTheHost()
    {
        var host = new FakeHost
        {
            Serve = (r, c) => c.SendAsync(new Progress(r.RequestId, "loading", 1, 10)),   // and never ends
        };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);

        await foreach (var _ in client.SendAsync(id => new DescribeHost(id), Generous))
            break;

        Assert.AreEqual(1, host.CancelsReceived.Count);
    }

    [TestMethod]
    public async Task ACancelTheHostIgnores_KillsItAfterTheGrace()
    {
        var host = new FakeHost { Serve = FakeHost.Silent, HonourCancel = false };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);
        using var cts = new CancellationTokenSource();

        var describing = Describe(client, ct: cts.Token);
        await host.RequestArrived.WaitAsync(Generous);
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => describing);

        Assert.IsTrue(host.Last!.WasKilled, "a host that will not stop is hung");
        Assert.IsFalse(client.IsRunning);
    }

    [TestMethod]
    public async Task AHostThatKeepsCrashing_IsNotRestartedUntilTheWindowPasses()
    {
        var host = new FakeHost { CrashAfterHandshake = true, Serve = FakeHost.Silent };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);
        int exits = 0;
        client.HostExited += (_, _) => Interlocked.Increment(ref exits);

        for (int i = 1; i <= Fast.CrashLimit; i++)
        {
            await Assert.ThrowsExactlyAsync<AiHostException>(() => Describe(client));
            while (Volatile.Read(ref exits) < i) await Task.Delay(10);   // the exit is seen on the client's own time
        }
        var refused = await Assert.ThrowsExactlyAsync<AiHostException>(() => Describe(client));

        Assert.AreEqual(AiHostFailure.Unavailable, refused.Failure);
        Assert.AreEqual(Fast.CrashLimit, host.Starts, "no host is started while it keeps crashing");

        await Task.Delay(Fast.CrashWindow + TimeSpan.FromMilliseconds(200));
        host.CrashAfterHandshake = false;
        host.Serve = FakeHost.Describe;
        await Describe(client);
        Assert.AreEqual(Fast.CrashLimit + 1, host.Starts);
    }

    [TestMethod]
    public async Task AHostThatDiesNatively_EndsWithItsExitCodeAndLastWords_ThoughItsPipeWentFirst()
    {
        const int FastFail = unchecked((int)0xC0000409);
        string[] lastWords = ["CUDA error: an illegal memory access was encountered", "ggml aborted: ggml-cuda.cu:88: CUDA error"];
        var host = new FakeHost { FaultOnRequest = (FastFail, lastWords) };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);
        var exited = new TaskCompletionSource<AiHostExitedEventArgs>();
        client.HostExited += (_, e) => exited.TrySetResult(e);

        var ex = await Assert.ThrowsExactlyAsync<AiHostException>(() => Describe(client));
        var end = await exited.Task.WaitAsync(Generous);

        Assert.AreEqual(AiHostFailure.Lost, ex.Failure);
        Assert.AreEqual(FastFail, end.ExitCode, "the pipe closed first, and the end waited for the exit that knows why");
        CollectionAssert.AreEqual(lastWords, end.LastErrors.ToArray());
        Assert.AreEqual(4242, end.ProcessId);
        StringAssert.Contains(end.Reason, "0xC0000409 (STATUS_STACK_BUFFER_OVERRUN");
        StringAssert.Contains(ex.Message, "ggml aborted", "the request's failure carries the host's last line");
    }

    [TestMethod]
    public void AnExitCode_IsWrittenInHex_AndACommonFaultIsNamed()
    {
        StringAssert.StartsWith(AiHostExitCode.Describe(unchecked((int)0xC0000005)), "0xC0000005 (STATUS_ACCESS_VIOLATION");
        Assert.AreEqual("0xC0000123", AiHostExitCode.Describe(unchecked((int)0xC0000123)), "a status with no name is still hex");
        Assert.AreEqual("1", AiHostExitCode.Describe(1), "a code the host chose stays as it chose it");
    }

    [TestMethod]
    public async Task ANewEnvironment_ReplacesTheHost_OnceItHasFinishedWhatItWasDoing()
    {
        var release = new TaskCompletionSource();
        var host = new FakeHost
        {
            Serve = async (r, c) => { await release.Task; await FakeHost.Describe(r, c); },
        };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);
        var pack = AiHostEnvironment.OnCuda;

        var running = Describe(client);                    // in flight on the CPU host
        await host.RequestArrived.WaitAsync(Generous);     // in the host's hands, not only connected
        client.Environment = pack;
        var next = Describe(client);                       // waits for the CPU host to finish

        await Task.Delay(200);
        Assert.AreEqual(1, host.Starts, "a host is not replaced under a request it is serving");
        host.Serve = FakeHost.Describe;
        release.SetResult();
        await running;
        await next;

        Assert.AreEqual(2, host.Starts);
        CollectionAssert.AreEqual(new[] { AiHostEnvironment.Cpu, pack }, host.Environments.ToArray());
    }

    [TestMethod]
    public async Task AHostLostWithARequestStillOpen_IsReplacedOnTheNextRequest_NotWaitedOn()
    {
        var host = new FakeHost { Serve = FakeHost.Silent };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);
        // Kept open, as a hold is until its owner lets it go.
        await using var held = await client.OpenStreamAsync(id => new DescribeHost(id), Generous);
        await host.RequestArrived.WaitAsync(Generous);

        host.Last!.Exit(1);
        while (client.IsRunning) await Task.Delay(10);   // its loss seen
        host.Serve = FakeHost.Describe;
        await Describe(client).WaitAsync(Generous);

        Assert.AreEqual(2, host.Starts, "the lost host was replaced, its open request no reason to wait");
    }

    [TestMethod]
    public async Task AStream_TakesInputWhileItRuns_AndReadsWhatTheHostMakesOfIt()
    {
        var host = new FakeHost
        {
            Serve   = FakeHost.Silent,
            Receive = (input, channel) => input switch
            {
                AudioInput audio => channel.SendAsync(new Progress(audio.RequestId, "heard", audio.Pcm.Length, 0)),
                InputEnd end     => channel.SendAsync(new Completed(end.RequestId)),
                _                => Task.CompletedTask,
            },
        };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);

        await using var stream = await client.OpenStreamAsync(id => new DescribeHost(id), Generous);
        await stream.WriteAsync(new AudioInput(stream.RequestId, [1, 2, 3]));
        await stream.WriteAsync(new InputEnd(stream.RequestId));
        var replies = new List<HostReply>();
        await foreach (var reply in stream.ReadAsync()) replies.Add(reply);

        Assert.AreEqual(new Progress(stream.RequestId, "heard", 3, 0), replies.Single());
        CollectionAssert.AreEqual(new[] { typeof(AudioInput), typeof(InputEnd) }, host.InputsReceived.Select(i => i.GetType()).ToArray());
    }

    [TestMethod]
    public async Task InputForAnotherRequest_IsRefused()
    {
        var host = new FakeHost { Serve = FakeHost.Silent };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);
        await using var stream = await client.OpenStreamAsync(id => new DescribeHost(id), Generous);

        await Assert.ThrowsExactlyAsync<ArgumentException>(() => stream.WriteAsync(new InputEnd(stream.RequestId + 1)));
    }

    [TestMethod]
    public async Task WritingToAStreamWhoseHostHasGone_IsALostHost()
    {
        var host = new FakeHost { Serve = FakeHost.Silent };
        await using var client = new AiHostClient(MachineSystem.Instance, host, Fast);
        await using var stream = await client.OpenStreamAsync(id => new DescribeHost(id), Generous);

        host.Last!.Kill();
        var ex = await Assert.ThrowsExactlyAsync<AiHostException>(async () =>
        {
            // The exit is noticed on the client's own loop; until then a write may still reach the closing pipe.
            for (var deadline = DateTime.UtcNow.AddSeconds(5); DateTime.UtcNow < deadline; await Task.Delay(20))
                await stream.WriteAsync(new AudioInput(stream.RequestId, [1]));
        });

        Assert.AreEqual(AiHostFailure.Lost, ex.Failure);
    }
}
