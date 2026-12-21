using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using Nexaflow.Services.Initiatives.Hosting.Ipc;
using System.Text;
using System.Threading.Tasks;
using System.Diagnostics.CodeAnalysis;
using System.Collections.Concurrent;

namespace Nexaflow.Services.Initiatives.Cli.Daemon;

/// <summary>
/// How every <c>nfi</c> invocation actually runs: hand the command to the resident process for this tree,
/// starting one first if nothing answers.
/// <para>
/// The caller is not told any of this. There is no flag to opt out, no note about a daemon starting, and no
/// verb to manage one — a command prints what it always printed and exits with what it always exited with.
/// The only visible difference is that the second one is fast.
/// </para>
/// </summary>
internal static class DaemonClient
{
    /// <summary>Long enough for a process to start and open a pipe on a loaded machine; short enough that a
    /// genuine failure is reported rather than waited through.</summary>
    private static readonly TimeSpan StartupBudget = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long the daemon has to say it heard us. This is not a limit on the work — the acknowledgement is sent
    /// before any of that begins — so it can be short: a process that has taken a connection and not answered in
    /// ten seconds is not busy, it is stuck, and every second waited past that is a second spent hiding it.
    /// </summary>
    private static readonly TimeSpan AckBudget = TimeSpan.FromSeconds(10);

    /// <summary>How long the daemon has to answer what it is doing. That touches nothing but a dictionary, so this is
    /// generous by an order of magnitude and still decisive.</summary>
    private static readonly TimeSpan ReportBudget = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How many beats in a row may pass with nothing heard before the wait is given up. The daemon speaks every
    /// <see cref="CallerLine.Beat"/> from a thread that waits for nothing, so one missed is a loaded machine and this many
    /// is a process that has stopped. Counted in beats waited rather than time elapsed, so a machine that slept, or one too
    /// busy to run this end, is not read as silence from the other.
    /// </summary>
    internal const int SilentBeats = 30;

    /// <summary>How long a command may take before the wait is worth mentioning. Nearly every one answers in
    /// under a second, and a progress report for those would be noise rather than information.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>Runs <paramref name="args"/> on the daemon and reproduces its output here.</summary>
    internal static int Run(string[] args, string productRoot, string? codeRoot)
    {
        var request = DaemonRequest.Command(DaemonRequest.NewTicket(), args, codeRoot,
                                            Directory.GetCurrentDirectory(), ReadStdinIfWanted(args),
                                            CallerShell());

        var pipe  = DaemonProtocol.PipeName(productRoot, DaemonProtocol.BuildStamp());
        var reply = Send(pipe, request, connectMs: 200)
                 ?? StartThenSend(pipe, productRoot, request);

        Console.Out.Write(reply.Out);
        Console.Error.Write(reply.Error);
        return reply.ExitCode;
    }

    /// <summary>Runs <paramref name="args"/> on the daemon and hands back its answer instead of printing it — for a verb
    /// that asks the resident process one question and then does its own work with the answer.</summary>
    internal static DaemonResponse Capture(string[] args, string productRoot, string? codeRoot, string? stdin = null)
    {
        var request = DaemonRequest.Command(DaemonRequest.NewTicket(), args, codeRoot, Directory.GetCurrentDirectory(), stdin,
                                            CallerShell());
        var pipe    = DaemonProtocol.PipeName(productRoot, DaemonProtocol.BuildStamp());
        return Send(pipe, request, connectMs: 200) ?? StartThenSend(pipe, productRoot, request);
    }

    /// <summary>This shell's values for the variables the daemon has to judge by the caller's environment
    /// rather than its own — see <see cref="RequestScope.ShellVariables"/>.</summary>
    private static Dictionary<string, string> CallerShell()
    {
        var shell = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in RequestScope.ShellVariables)
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value) shell[name] = value;
        return shell;
    }

    /// <summary>
    /// Says what the resident process for this tree is doing, and where to watch it.
    /// <para>
    /// This is the one command that is <i>about</i> the daemon rather than merely served by it, and it exists
    /// because the alternative was inferring the answer. When a command seems stuck, the questions are: is
    /// anything there, what is it working on, and how long has it been at it. Each of those is a fact the daemon
    /// already holds, and none of them was reachable. The status query cannot queue — it reads a dictionary —
    /// so this answers even while every worker is busy, which is exactly when it is asked.
    /// </para>
    /// </summary>
    internal static int Report(string productRoot, bool stop)
    {
        var pipe = DaemonProtocol.PipeName(productRoot, DaemonProtocol.BuildStamp());

        Console.WriteLine($"root  {productRoot}");
        Console.WriteLine($"pipe  {pipe}");
        Console.WriteLine($"log   {DaemonLog.PathFor(pipe)}");

        if (stop)
        {
            var bye = Send(pipe, new DaemonRequest { Stop = true, Ticket = DaemonRequest.NewTicket() },
                           connectMs: 500);
            Console.WriteLine(bye is null ? "state nothing was running" : "state asked to stop");
            return 0;
        }

        if (Working(pipe, out var connected) is not { } work)
        {
            Console.WriteLine(connected
                ? $"state running, but it did not say what it is doing within {ReportBudget.TotalSeconds:F0}s"
                : "state nothing is taking commands — the next one will start a process");
            return 0;
        }

        Console.WriteLine($"state answering, {work.Length} command(s) on the books");
        foreach (var one in work)
            Console.WriteLine($"      {one.Ticket}  {one.State,-8}  {Age(one)}  {one.Command}"
                            + (one.Behind is { } behind ? $"   (behind {behind})" : ""));

        return 0;
    }

    private static string Age(DaemonWorkStatus work) => work.State switch
    {
        WorkState.Queued => $"waiting {work.WaitedSeconds,6:F1}s",
        _                => $"running {work.RanSeconds,6:F1}s",
    };

    /// <summary>Everything the daemon has on the books, or null when it did not say — <paramref name="connected"/> tells one
    /// that took the connection and stayed silent from nothing being there.</summary>
    private static DaemonWorkStatus[]? Working(string pipe, out bool connected)
    {
        connected = false;
        try
        {
            using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.None);
            client.Connect(500);
            connected = true;

            return Within(() =>
            {
                DaemonProtocol.Write(client, new DaemonRequest { Ask = DaemonAsk.Working });
                return DaemonProtocol.Read<DaemonWorkList>(client);
            }, ReportBudget)?.Work;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException
                                    or ObjectDisposedException)
        {
            return null;
        }
    }

    /// <summary>
    /// One attempt: connect, say the thing, hear that it was heard, then wait as long as the work takes.
    /// <para>
    /// The stages deliberately do not share a timeout, because they fail for unrelated reasons and want
    /// unrelated answers. Failing to connect means there is no daemon, and is answered by starting one. Being
    /// connected to and then not acknowledged means a daemon that is there and not taking work —
    /// starting another cannot fix that, and it has to be said rather than waited through. And past the
    /// acknowledgement there is no deadline at all, because how long a command ought to take is not something
    /// this end can know — only a limit on silence, <paramref name="silentBeats"/> (see <see cref="Await"/>).
    /// </para>
    /// </summary>
    internal static DaemonResponse? Send(string pipe, DaemonRequest request, int connectMs, int silentBeats = SilentBeats)
    {
        NamedPipeClientStream client;
        try
        {
            client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.None);
            client.Connect(connectMs);
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var acknowledged = false;
        try
        {
            // Bounded like the acknowledgement: a request bigger than the pipe's buffer — a large --stdin payload —
            // blocks here until the other end reads it, and a process that has stopped reading would hold this
            // write, and the caller, forever.
            if (Within(() => { DaemonProtocol.Write(client, request); return (object?)true; }, AckBudget) is null)
                Fail($"nfi's resident process took the connection but did not read '{Describe(request)}' within "
               + $"{AckBudget.TotalSeconds:F0}s, so the command was not run. 'nfi daemon' says whether it is answering now.");

            var ack = Within(() => DaemonProtocol.Read<DaemonAck>(client), AckBudget);
            if (ack is null)
                Fail($"nfi's resident process took the connection but did not acknowledge "
                   + $"'{Describe(request)}' within {AckBudget.TotalSeconds:F0}s, so nothing says whether it was taken — "
                   + "check before repeating anything that changes files. 'nfi daemon' says whether it is answering now.");

            if (!ack.Accepted)
                Fail($"nfi's resident process declined the command: {ack.Reason ?? "no reason given"}.");

            acknowledged = true;
            return Await(client, request, silentBeats);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // Torn down before the command was taken. On the first attempt of the day this races an idling daemon
            // closing its pipe, and the caller's next move — start one and ask again — is the right one.
            //
            // Torn down AFTER it was taken is a different thing: the command may have run, and sending it again
            // ran it twice. An edit applied twice, a snaplink added twice. So that is said, not retried.
            if (!acknowledged) return null;
            Fail($"nfi's resident process hung up while running '{Describe(request)}' (ticket {request.Ticket}) "
               + "without answering. It was not sent again, because it may already have run — check before "
               + "repeating anything that changes files.");
            return null;
        }
        finally { client.Dispose(); }
    }

    /// <summary>
    /// Waits for the answer, for as long as the daemon goes on saying the work is in hand.
    /// <para>
    /// Nothing here limits how long the work may take, and nothing should: a graph build takes as long as it
    /// takes, and a client that gave up on one would be wrong in precisely the cases that matter. What is
    /// limited is silence. The daemon says where the work has got to on every beat, on this same connection
    /// (<see cref="CallerLine"/>), so hearing it needs no second connection to be taken by a process that may be
    /// busy, or have stopped taking any while it finishes. Giving up closes the connection and so stops the work,
    /// which is why it takes <paramref name="silentBeats"/> beats missed in a row and never one.
    /// </para>
    /// </summary>
    private static DaemonResponse Await(Stream client, DaemonRequest request, int silentBeats)
    {
        var heard   = new BlockingCollection<DaemonReply>();
        var reading = OnItsOwnThread(() => { Listen(client, heard); return true; });
        var since   = DateTime.UtcNow;
        var said    = false;
        var silent  = 0;

        while (!heard.IsCompleted)
        {
            if (!heard.TryTake(out var reply, CallerLine.Beat))
            {
                if (!heard.IsAddingCompleted && ++silent >= silentBeats) Fail(Silence(request, silent));
                continue;
            }

            silent = 0;
            if (reply.Answer is { } answer)
            {
                if (said) Erase();
                return answer;
            }
            if (reply.Working is { } working) said |= Mention(working, DateTime.UtcNow - since);
        }

        reading.GetAwaiter().GetResult();   // the pipe's own failure, as itself, when that is what ended it
        throw new DaemonUnavailableException(
            $"nfi's resident process hung up while running '{Describe(request)}' without answering.");
    }

    /// <summary>Passes on what the daemon says until it has answered or hung up.</summary>
    private static void Listen(Stream client, BlockingCollection<DaemonReply> heard)
    {
        try
        {
            while (DaemonProtocol.Read<DaemonReply>(client) is { } reply)
            {
                heard.Add(reply);
                if (reply.Answer is not null) return;
            }
        }
        finally { heard.CompleteAdding(); }
    }

    /// <summary>
    /// Says what is being waited for, once it has gone on long enough to be worth saying.
    /// <para>
    /// Only to a real console, and rewritten in place rather than accumulated: this is for the person watching
    /// an unexpectedly long command, and it must not reach a caller that is capturing output, for whom an extra
    /// line on stderr is a change in what the command returned. Which is also why it is not printed at once —
    /// nearly every command answers in under a second, and a progress report for those would be noise.
    /// </para>
    /// </summary>
    private static bool Mention(DaemonWorkStatus status, TimeSpan waited)
    {
        if (waited < Patience || Console.IsErrorRedirected) return false;

        var doing = status.State == WorkState.Queued && status.Behind is { } behind
            ? $"queued behind {behind}"
            : "running";

        Console.Error.Write($"\rnfi: {doing} — {status.Command} ({waited.TotalSeconds:F0}s)".PadRight(Width));
        return true;
    }

    /// <summary>Takes the progress line back off the console, so what the command actually printed is all that
    /// is left behind.</summary>
    private static void Erase()
    {
        Console.Error.Write("\r".PadRight(Width) + "\r");
    }

    /// <summary>Wide enough to overwrite the previous progress line, and narrow enough not to wrap.</summary>
    private static int Width => Math.Max(40, Console.IsErrorRedirected ? 80 : Console.WindowWidth - 1);

    /// <summary>What to say when the daemon has gone silent: what was seen, and nothing about why. The process is shared
    /// by every session on this machine, so ending it is never this end's advice to give.</summary>
    private static string Silence(DaemonRequest request, int beats) =>
        $"nfi's resident process said nothing about '{Describe(request)}' (ticket {request.Ticket}) for "
      + $"{beats * CallerLine.Beat.TotalSeconds:F0}s, where it reports every {CallerLine.Beat.TotalSeconds:F0}s, and the "
      + "connection to it is still open. This command has stopped waiting; it may have run, so check before repeating "
      + "anything that changes files. 'nfi daemon' says whether the process is answering now, and where its log is.";

    /// <summary>
    /// A read with a deadline. Pipe streams do not honour <see cref="Stream.ReadTimeout"/>, and a connection
    /// whose read timed out is being abandoned anyway, so the read is simply left behind — with its eventual
    /// failure observed, so that giving up on a connection is not also an unhandled exception somewhere.
    /// </summary>
    private static T? Within<T>(Func<T?> read, TimeSpan budget) where T : class
    {
        var task = OnItsOwnThread(read);
        try
        {
            if (task.Wait(budget)) return task.Result;
        }
        catch (AggregateException e) when (e.InnerException is { } inner)
        {
            // The pipe's own failure, as itself: wrapped, it slipped past every handler written for an IOException
            // and ended the client with a stack trace instead of the message that handler would have given.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
        }

        _ = task.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default);
        return null;
    }

    /// <summary>Blocking work off this thread, and not on the pool: a read left behind there is a pool thread gone.</summary>
    private static Task<T> OnItsOwnThread<T>(Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>The command line, short enough to sit in a message someone has to read.</summary>
    private static string Describe(DaemonRequest request)
    {
        var line = string.Join(' ', request.Args);
        return line.Length <= 80 ? line : line[..77] + "...";
    }

    /// <summary>
    /// Starts a daemon and keeps trying until it answers. A failure here is fatal by design: falling back to
    /// running in-process would mean the command silently costing a cold start every time, which is the state
    /// this exists to end — and it would hide whatever is stopping the daemon from starting.
    /// </summary>
    private static DaemonResponse StartThenSend(string pipe, string productRoot, DaemonRequest request)
    {
        var exe = Environment.ProcessPath;
        if (exe is not { Length: > 0 })
            Fail("nfi cannot locate its own executable, so it cannot start its resident process.");

        return StartThenSend(pipe, request, () => DaemonServer.StartDetached(DaemonServer.SpawnInfo(exe!, pipe, productRoot)));
    }

    /// <summary>
    /// Starts a process and keeps offering it the request until one answers. How a process is started is handed in,
    /// so the race this has to survive — a start that finds another already holds the pipe and leaves — can be staged
    /// without starting a real one.
    /// </summary>
    internal static DaemonResponse StartThenSend(string pipe, DaemonRequest request, Func<Process?> start)
    {
        var said = new StringBuilder();

        Process? Launch()
        {
            var process = start();
            if (process is null) return null;

            // Drain both streams, or a child that prints anything blocks on a full pipe buffer and stops
            // answering with nothing to show for it. Kept only so a death can be explained.
            process.OutputDataReceived += (_, e) => Keep(said, e.Data);
            process.ErrorDataReceived  += (_, e) => Keep(said, e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return process;
        }

        Process? spawned = null;
        try { spawned = Launch(); }
        catch (Exception ex)
        {
            Fail($"nfi could not start its resident process ({ex.GetType().Name}: {ex.Message}).");
        }

        var deadline  = DateTime.UtcNow + StartupBudget;
        var spawnedAt = DateTime.UtcNow;
        while (DateTime.UtcNow < deadline)
        {
            if (Send(pipe, request, connectMs: 250) is { } reply) return reply;

            // Exit 0 is not a death: it is the process finding another already holds this pipe's lock — a client
            // racing this one to start it, or one on its way out after a restart. Neither is a reason to fail. The
            // first answers shortly; the second leaves, so every couple of seconds it is worth starting one again.
            if (spawned is { HasExited: true, ExitCode: 0 })
            {
                if (DateTime.UtcNow - spawnedAt > TimeSpan.FromSeconds(2))
                {
                    try { spawned = Launch(); }
                    catch (Exception) { /* the next pass tries again, or the deadline says why not */ }
                    spawnedAt = DateTime.UtcNow;
                }
                Thread.Sleep(100);
                continue;
            }

            // It died rather than declined: say what it said, which is the only place the reason exists.
            if (spawned is { HasExited: true })
                Fail($"nfi's resident process exited immediately (exit {spawned.ExitCode})"
                   + (said.Length == 0 ? "" : ": " + said.ToString().Trim())
                   + ". Run the same command again once that is resolved.");

            Thread.Sleep(100);
        }

        Fail($"nfi's resident process did not answer within {StartupBudget.TotalSeconds:F0}s on pipe {pipe}.");
        return null!;   // Fail throws
    }

    private static void Keep(StringBuilder said, string? line)
    {
        if (line is null or "") return;
        lock (said) if (said.Length < 2000) said.AppendLine(line);
    }

    [DoesNotReturn]
    private static void Fail(string message) => throw new DaemonUnavailableException(message);

    /// <summary>
    /// Standard input, but only for a command that asked for it. The daemon has no console, so whatever is
    /// piped in has to be read here and carried — and reading it unconditionally would hang every command
    /// run from a terminal with nothing to pipe.
    /// </summary>
    private static string? ReadStdinIfWanted(string[] args)
    {
        if (!args.Any(a => a is "--stdin" or "--find-stdin")) return null;

        // A terminal is not a pipe: reading one to its end waits for a Ctrl+Z nobody knows to type, before the
        // command has even been sent — which is a hang with nothing anywhere to say what it is waiting for.
        if (!Console.IsInputRedirected)
            Fail("--stdin and --find-stdin read what is piped in, and nothing is — this is a terminal. Pipe the "
               + "text in, or pass it with --text / --file instead.");

        using var reader = new StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false));
        return reader.ReadToEnd();
    }
}

/// <summary>The daemon could not be reached and could not be started. Fatal: there is no in-process fallback,
/// on purpose, because one would turn a broken daemon into a permanent silent slowdown.</summary>
internal sealed class DaemonUnavailableException(string message) : Exception(message);
