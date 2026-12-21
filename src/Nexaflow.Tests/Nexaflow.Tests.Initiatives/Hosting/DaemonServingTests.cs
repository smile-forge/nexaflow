using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Services.Initiatives.Cli;
using Nexaflow.Services.Initiatives.Cli.Daemon;
using Nexaflow.Services.Initiatives.Hosting;
using Nexaflow.Services.Initiatives.Hosting.Ipc;
using Nexaflow.Services.Initiatives.Product.Services;
using Nexaflow.Tests.Fixtures;
using System.Diagnostics;

namespace Nexaflow.Tests.Initiatives.Hosting;

/// <summary>
/// The resident process serving real connections, in this process, on a pipe of its own.
/// <para>
/// Each test here is one of the ways a call to <c>nfi</c> once hung, or would have: work queued by a caller that
/// had already gone, a stop that crashed the process mid-flight, input read from a console the process does not
/// have, and a command sent a second time after it had been taken. None of them shows up in a test of the parts
/// on their own — they live in how the parts meet a pipe.
/// </para>
/// <para>
/// Not parallel: the server's ledger and locks are the process's, shared by every test that serves.
/// </para>
/// </summary>
[TestClass]
[CoversNode("initiatives-daemon")]
[CoversNode("nfi-daemon-client")]
[DoNotParallelize]
public class DaemonServingTests
{
    private string _root = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _root = Product();
    }

    [TestCleanup]
    public void Teardown() { try { Directory.Delete(_root, recursive: true); } catch { } }

    private static string Product()
    {
        var root = TestTemp.CreateSubdirectory("nexa-daemon-").FullName;
        new ProductStore(root).Initialize("P");
        return root;
    }

    private (Task Serving, string Pipe, InitiativesHost Host) Serve()
    {
        var pipe = "nfi-test-" + Guid.NewGuid().ToString("N")[..12];
        var host = new InitiativesHost(_root);
        return (Task.Run(() => DaemonServer.Serve(pipe, host)), pipe, host);
    }

    private static NamedPipeClientStream Connect(string pipe)
    {
        var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.None);
        client.Connect(5_000);
        return client;
    }

    /// <summary>The command's answer, past whatever is said while it is in hand. Null when the connection ends first.</summary>
    private static DaemonResponse? Answer(Stream client)
    {
        while (DaemonProtocol.Read<DaemonReply>(client) is { } reply)
            if (reply.Answer is { } answer) return answer;
        return null;
    }

    /// <summary>A command sent as <c>nfi</c> sends one, on a thread of its own so that it owes the pool nothing.</summary>
    private static Task<DaemonResponse?> Send(string pipe, string[] args, string tree, int silentBeats) =>
        Task.Factory.StartNew(
            () => DaemonClient.Send(pipe, DaemonRequest.Command(DaemonRequest.NewTicket(), args, tree, tree, null), 1_000, silentBeats),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static void Stop(string pipe)
    {
        using var client = Connect(pipe);
        DaemonProtocol.Write(client, new DaemonRequest { Stop = true, Ticket = DaemonRequest.NewTicket() });
        DaemonProtocol.Read<DaemonAck>(client);
        Answer(client);
    }

    private static void Until(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail($"timed out waiting for {what}");
            Thread.Sleep(20);
        }
    }

    /// <summary>
    /// <c>nfi daemon stop</c> cancelled the accept loop's wait, which threw out of a method with no handler for
    /// it: the process died instead of stopping — no drain, no flush, and every other tree's command in flight
    /// went with it.
    /// </summary>
    [TestMethod]
    public void DaemonStop_ShutsDownCleanly()
    {
        var (serving, pipe, host) = Serve();
        try
        {
            Stop(pipe);

            Assert.IsTrue(serving.Wait(TimeSpan.FromSeconds(45)), "the accept loop should return once told to stop");
            Assert.IsFalse(serving.IsFaulted, serving.Exception?.ToString());
        }
        finally { host.Dispose(); }
    }

    /// <summary>
    /// A caller killed by a harness timeout left its command queued, the retry queued behind it, and every
    /// command on the tree looked hung until all of them had run for nobody. A command whose caller has gone is
    /// dropped before it takes its turn.
    /// </summary>
    [TestMethod]
    public void QueuedRequestIsDroppedWhenItsClientDisconnects()
    {
        var (serving, pipe, host) = Serve();
        var tree = Path.Combine(_root, "a-tree-somebody-is-busy-in");
        var turn = DaemonServer.Turns.GetOrAdd(tree, _ => new DaemonServer.Turn());

        turn.Semaphore.Wait();                               // another command holds the tree
        try
        {
            var ticket = DaemonRequest.NewTicket();
            using (var client = Connect(pipe))
            {
                DaemonProtocol.Write(client, DaemonRequest.Command(ticket, ["validate", _root], tree, _root, null));
                Assert.IsNotNull(DaemonProtocol.Read<DaemonAck>(client), "taken, and said so");
                Until(() => DaemonServer.Ledger.StatusOf(ticket).State == WorkState.Queued, "the command to queue");
            }                                      // …and its caller goes

            Until(() => DaemonServer.Ledger.StatusOf(ticket).State == WorkState.Finished,
                  "the queued command to be dropped while the tree is still held");
            Assert.AreEqual(0, DaemonServer.Ledger.StatusOf(ticket).RanSeconds, "it never got its turn");
        }
        finally
        {
            turn.Semaphore.Release();
            Stop(pipe);
            serving.Wait(TimeSpan.FromSeconds(45));
            host.Dispose();
        }
    }

    /// <summary>
    /// The queue this process used to be: a dozen agents in one worktree, every question behind every other and behind any
    /// edit, until commands spent more time waiting than running. A command that only reads takes no turn — what it reads is
    /// a version no writer changes — so one sent while a writer holds its tree is answered anyway.
    /// </summary>
    [TestMethod]
    public void ARead_IsAnsweredWhileAWriterHoldsItsTree()
    {
        var (serving, pipe, host) = Serve();
        var tree = Path.Combine(_root, "a-tree-somebody-is-editing");
        var turn = DaemonServer.Turns.GetOrAdd(tree, _ => new DaemonServer.Turn());

        turn.Semaphore.Wait();                               // a writer holds the tree
        try
        {
            using var client = Connect(pipe);
            DaemonProtocol.Write(client, DaemonRequest.Command(DaemonRequest.NewTicket(), ["find", "anything", _root], tree, _root, null));
            Assert.IsNotNull(DaemonProtocol.Read<DaemonAck>(client), "taken, and said so");

            var answer = Task.Run(() => Answer(client));
            Assert.IsTrue(answer.Wait(TimeSpan.FromSeconds(30)), "a read waits for no writer");
            Assert.IsNotNull(answer.Result);
        }
        finally
        {
            turn.Semaphore.Release();
            Stop(pipe);
            serving.Wait(TimeSpan.FromSeconds(45));
            host.Dispose();
        }
    }

    /// <summary>
    /// The product tree is one file every worktree writes, so a writer of it from one tree waits for a writer of it from
    /// another — which turns kept per working tree let through side by side, each one's save landing over the other's.
    /// </summary>
    [TestMethod]
    public void AProductTreeWriter_WaitsForOneFromAnotherTree()
    {
        var (serving, pipe, host) = Serve();
        var tree = Path.Combine(_root, "a-tree-with-nothing-of-its-own-going-on");
        var turn = DaemonServer.Turns.GetOrAdd(DaemonServer.ProductTurn, _ => new DaemonServer.Turn());
        var held = true;

        turn.Semaphore.Wait();                               // another tree's command is writing the product tree
        try
        {
            var ticket = DaemonRequest.NewTicket();
            using var client = Connect(pipe);
            DaemonProtocol.Write(client, DaemonRequest.Command(ticket, ["set-status", "nothing", "done", _root], tree, _root, null));
            Assert.IsNotNull(DaemonProtocol.Read<DaemonAck>(client), "taken, and said so");
            Until(() => DaemonServer.Ledger.StatusOf(ticket).State == WorkState.Queued, "the write to queue behind the other");

            turn.Semaphore.Release();
            held = false;
            Assert.IsNotNull(Answer(client), "and to run once it has finished");
        }
        finally
        {
            if (held) turn.Semaphore.Release();
            Stop(pipe);
            serving.Wait(TimeSpan.FromSeconds(45));
            host.Dispose();
        }
    }

    [TestMethod]
    public void AStuckCommand_IsLeftBehind_AndWhatWaitsOnItsTreeRuns()
    {
        var (serving, pipe, host) = Serve();
        var tree  = Path.Combine(_root, "a-tree-with-a-stuck-command");
        var stuck = DaemonServer.Turns.GetOrAdd(tree, _ => new DaemonServer.Turn());

        stuck.Semaphore.Wait();                        // a command that will never let go
        try
        {
            var before = host.Workspace(tree);
            var ticket = DaemonRequest.NewTicket();
            using var client = Connect(pipe);
            DaemonProtocol.Write(client, DaemonRequest.Command(ticket, ["validate", _root], tree, _root, null));
            Assert.IsNotNull(DaemonProtocol.Read<DaemonAck>(client), "taken, and said so");
            Until(() => DaemonServer.Ledger.StatusOf(ticket).State == WorkState.Queued, "the command to queue behind it");

            DaemonServer.Abandon(tree, host);

            var answer = Task.Run(() => Answer(client));
            Assert.IsTrue(answer.Wait(TimeSpan.FromSeconds(30)), "the waiting command takes the tree's new turn and answers");
            Assert.IsNotNull(answer.Result);
            Assert.AreNotSame(before, host.Workspace(tree), "the graph is loaded afresh rather than shared with the stuck command");
        }
        finally
        {
            stuck.Semaphore.Release();
            Stop(pipe);
            serving.Wait(TimeSpan.FromSeconds(45));
            host.Dispose();
        }
    }

    [TestMethod]
    public void Stop_GivesUpThePipeAtOnce_AndStillAnswersWhatItTook()
    {
        var pipe    = "nfi-test-" + Guid.NewGuid().ToString("N")[..12];
        var host    = new InitiativesHost(_root);
        var givenUp = new ManualResetEventSlim();
        var serving = Task.Run(() => DaemonServer.Serve(pipe, host, givenUp.Set));

        var tree = Path.Combine(_root, "a-tree-somebody-is-busy-in");
        var turn = DaemonServer.Turns.GetOrAdd(tree, _ => new DaemonServer.Turn());
        var held = true;

        turn.Semaphore.Wait();                         // the command ahead, still running when the stop comes
        try
        {
            var ticket = DaemonRequest.NewTicket();
            using var client = Connect(pipe);
            DaemonProtocol.Write(client, DaemonRequest.Command(ticket, ["validate", _root], tree, _root, null));
            Assert.IsNotNull(DaemonProtocol.Read<DaemonAck>(client), "taken, and said so");
            Until(() => DaemonServer.Ledger.StatusOf(ticket).State == WorkState.Queued, "the command to queue");

            Stop(pipe);
            Assert.IsTrue(givenUp.Wait(TimeSpan.FromSeconds(15)), "the pipe is given up while work is still in hand");
            Assert.IsFalse(serving.IsCompleted, "and the process stays to finish that work");

            turn.Semaphore.Release();
            held = false;
            Assert.IsNotNull(Answer(client), "what was taken before the stop is answered");
            Assert.IsTrue(serving.Wait(TimeSpan.FromSeconds(45)), "and then the process goes");
        }
        finally
        {
            if (held) turn.Semaphore.Release();
            host.Dispose();
        }
    }

    /// <summary>
    /// Standard input belongs to the request. It was a static set per command, so two trees served at once
    /// could clear each other's — and a command left with none read the daemon's own standard input, a handle
    /// nobody inherited, and blocked there holding its tree's lock.
    /// </summary>
    [TestMethod]
    public void StdinDoesNotCrossBetweenConcurrentTrees()
    {
        var other = Product();
        try
        {
            Task<int> Create(string root, string? stdin) => Task.Run(() =>
            {
                using var scope = RequestScope.Begin(new StringWriter(), new StringWriter(),
                                                     new RequestContext(root) { Stdin = stdin });
                return Program.Execute(["graph", "edit", "create", "piped.md", "--stdin", root]);
            });

            var mine   = Create(_root, "written from the first tree");
            var theirs = Create(other, "written from the second tree");
            Assert.IsTrue(Task.WaitAll([mine, theirs], TimeSpan.FromSeconds(30)), "neither may block on a console");

            StringAssert.Contains(File.ReadAllText(Path.Combine(_root, "piped.md")), "first tree");
            StringAssert.Contains(File.ReadAllText(Path.Combine(other, "piped.md")), "second tree");

            var nothingPiped = Create(Product(), stdin: null);
            Assert.IsTrue(nothingPiped.Wait(TimeSpan.FromSeconds(30)),
                          "a request with nothing piped reads nothing - it must not wait on this process's input");
        }
        finally { try { Directory.Delete(other, recursive: true); } catch { } }
    }

    /// <summary>
    /// Once a command has been acknowledged it may have run, so a connection lost after that is reported, never
    /// retried: the retry path started a daemon and sent it again, and an edit applied twice is not a hang but is
    /// worse.
    /// </summary>
    [TestMethod]
    public void ErrorAfterAck_IsNotResent()
    {
        var pipe     = DaemonProtocol.PipeName(_root, DaemonProtocol.BuildStamp());
        var received = 0;

        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var fake = Task.Run(async () =>
        {
            while (!cancel.IsCancellationRequested)
            {
                using var server = new NamedPipeServerStream(pipe, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                try { await server.WaitForConnectionAsync(cancel.Token); }
                catch (OperationCanceledException) { return; }

                if (DaemonProtocol.Read<DaemonRequest>(server) is not { Ask: DaemonAsk.Command } request) continue;
                Interlocked.Increment(ref received);
                DaemonProtocol.Write(server, new DaemonAck(request.Ticket, true, null));
                server.Disconnect();                // taken, then gone without an answer
            }
        });

        Assert.ThrowsExactly<DaemonUnavailableException>(() => DaemonClient.Run(["validate"], _root, null));
        Thread.Sleep(500);                          // room for a retry to arrive, if one were coming
        Assert.AreEqual(1, Volatile.Read(ref received), "sent once, and not again after it was taken");

        cancel.Cancel();
        fake.Wait(TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Two callers racing to start the process produce one that serves and one that finds the pipe's lock held and
    /// exits 0. The loser's caller read that exit as a death and failed, while the winner was a moment from answering.
    /// </summary>
    [TestMethod]
    public void LosingTheStartupRace_StillConnects()
    {
        var pipe = "nfi-test-" + Guid.NewGuid().ToString("N")[..12];
        var host = new InitiativesHost(_root);

        // What a start that lost the race looks like from outside: a process that leaves at once, cleanly.
        static Process? Loser() => Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0")
        {
            UseShellExecute        = false,
            CreateNoWindow         = true,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
        });

        // …and the winner, which answers a little later.
        var serving = Task.Run(() =>
        {
            Thread.Sleep(1500);
            DaemonServer.Serve(pipe, host);
        });

        try
        {
            var request = DaemonRequest.Command(DaemonRequest.NewTicket(), [], _root, _root, null);
            var reply   = DaemonClient.StartThenSend(pipe, request, Loser);

            Assert.AreEqual(0, reply.ExitCode, reply.Error);
        }
        finally
        {
            Stop(pipe);
            serving.Wait(TimeSpan.FromSeconds(45));
            host.Dispose();
        }
    }

    /// <summary>
    /// Builds and compilations run in this process and can hold every pool thread it has. Callers were then neither taken nor
    /// answered, called the process wedged, and hung up - which cancelled the build they were waiting for. Nothing between a
    /// caller and its answer may need the pool.
    /// </summary>
    [TestMethod]
    public void WithEveryPoolThreadBusy_CallersAreStillTakenAndToldTheirWorkIsInHand()
    {
        var (serving, pipe, host) = Serve();
        var tree = Path.Combine(_root, "a-tree-somebody-is-busy-in");
        var turn = DaemonServer.Turns.GetOrAdd(tree, _ => new DaemonServer.Turn());
        turn.Semaphore.Wait();                               // keeps the command in hand for as long as the test likes

        using var busy = new ManualResetEventSlim();
        ThreadPool.GetMaxThreads(out var most, out var io);
        ThreadPool.GetMinThreads(out var least, out _);
        try
        {
            using (Connect(pipe)) { }                        // serving, before the pool is taken away
            ThreadPool.SetMaxThreads(least, io);
            for (var i = 0; i < least * 2; i++) ThreadPool.QueueUserWorkItem(_ => busy.Wait());

            var waiting = Send(pipe, ["validate", _root], tree, silentBeats: 3);
            Assert.IsFalse(waiting.Wait(TimeSpan.FromSeconds(6)), "twice the silence it allows, and still told it is in hand");

            var another = Send(pipe, [], _root, silentBeats: 3);
            Assert.IsTrue(another.Wait(TimeSpan.FromSeconds(5)), "another caller is taken and answered meanwhile");
            Assert.AreEqual(0, another.Result?.ExitCode);

            busy.Set();
            turn.Semaphore.Release();
            Assert.IsTrue(waiting.Wait(TimeSpan.FromSeconds(30)), "and the command runs to its answer");
            Assert.IsNotNull(waiting.Result);
        }
        finally
        {
            if (!busy.IsSet) { busy.Set(); turn.Semaphore.Release(); }
            ThreadPool.SetMaxThreads(most, io);
            Stop(pipe);
            serving.Wait(TimeSpan.FromSeconds(45));
            host.Dispose();
        }
    }

    /// <summary>
    /// A process told to stop finishes what it took, but it gave up its pipe first - and a caller that could no longer ask
    /// after its command took that for a hang and cancelled it.
    /// </summary>
    [TestMethod]
    public void AProcessToldToStop_KeepsTheCallersOfWhatItIsFinishing()
    {
        var (serving, pipe, host) = Serve();
        var tree = Path.Combine(_root, "a-tree-somebody-is-busy-in");
        var turn = DaemonServer.Turns.GetOrAdd(tree, _ => new DaemonServer.Turn());
        var held = true;
        turn.Semaphore.Wait();
        try
        {
            var waiting = Send(pipe, ["validate", _root], tree, silentBeats: 3);
            Until(() => DaemonServer.Ledger.All() is { Length: > 0 } all && Array.Exists(all, one => one.State == WorkState.Queued),
                  "the command to queue");
            Stop(pipe);
            Assert.IsFalse(waiting.Wait(TimeSpan.FromSeconds(6)), "still waiting, with the pipe gone for twice the silence it allows");

            turn.Semaphore.Release();
            held = false;
            Assert.IsTrue(waiting.Wait(TimeSpan.FromSeconds(30)), "and answered once its turn came");
            Assert.IsNotNull(waiting.Result);
            Assert.IsTrue(serving.Wait(TimeSpan.FromSeconds(45)), "after which the process goes");
        }
        finally
        {
            if (held) turn.Semaphore.Release();
            host.Dispose();
        }
    }

    /// <summary>Late is not silent: beats that come slower than they should, for longer than silence is allowed, are a live
    /// process on a loaded machine.</summary>
    [TestMethod]
    public void AServerSlowToSpeak_IsWaitedForUntilItAnswers()
    {
        var sent = StandIn(server =>
        {
            for (var i = 0; i < 3; i++)
            {
                Thread.Sleep(CallerLine.Beat * 2.5);
                DaemonProtocol.Write(server, new DaemonReply(new DaemonWorkStatus("t", WorkState.Running, "validate", 0, i, null), null));
            }
            DaemonProtocol.Write(server, new DaemonReply(null, new DaemonResponse(0, "done", "")));
            if (OperatingSystem.IsWindows()) server.WaitForPipeDrain();
        }, silentBeats: 5);

        Assert.IsTrue(sent.Wait(TimeSpan.FromSeconds(30)));
        Assert.AreEqual("done", sent.Result?.Out);
    }

    /// <summary>A process that took a command and stopped is reported, in bounded time, as what was seen: silence. Not as a
    /// diagnosis, and never with the advice to end a process other sessions are using.</summary>
    [TestMethod]
    public void AServerThatFallsSilent_IsReportedAsSilent()
    {
        using var over = new ManualResetEventSlim();
        var clock = Stopwatch.StartNew();
        var sent  = StandIn(_ => over.Wait(TimeSpan.FromSeconds(30)), silentBeats: 3);
        try
        {
            var thrown = Assert.ThrowsExactly<AggregateException>(() => sent.Wait(TimeSpan.FromSeconds(20)));
            Assert.IsInstanceOfType<DaemonUnavailableException>(thrown.InnerException);
            Assert.IsTrue(clock.Elapsed < TimeSpan.FromSeconds(10), $"three beats of silence, not {clock.Elapsed.TotalSeconds:F1}s");

            var said = thrown.InnerException!.Message;
            StringAssert.Contains(said, "said nothing about 'validate'");
            StringAssert.Contains(said, "for 3s");
            Assert.IsFalse(said.Contains("wedged") || said.Contains("End that process"), said);
        }
        finally { over.Set(); }
    }

    /// <summary>Sends <c>validate</c> to a stand-in for the process that takes it, acknowledges it, and then does as it is told.</summary>
    private static Task<DaemonResponse?> StandIn(Action<NamedPipeServerStream> then, int silentBeats)
    {
        var pipe   = "nfi-test-" + Guid.NewGuid().ToString("N")[..12];
        var server = new NamedPipeServerStream(pipe, PipeDirection.InOut);
        new Thread(() =>
        {
            using (server)
            {
                server.WaitForConnection();
                var request = DaemonProtocol.Read<DaemonRequest>(server)!;
                DaemonProtocol.Write(server, new DaemonAck(request.Ticket, true, null));
                then(server);
            }
        }) { IsBackground = true }.Start();

        return Send(pipe, ["validate"], Path.GetTempPath(), silentBeats);
    }
}
