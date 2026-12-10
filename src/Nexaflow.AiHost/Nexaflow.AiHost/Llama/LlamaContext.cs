using Nexaflow.AiHost.Contracts;
using Nexaflow.AiHost.Catalog;

namespace Nexaflow.AiHost.Llama;

/// <summary>
/// One KV cache for a model's open conversations, each a sequence of its own in one unified cache: the cache is
/// allocated once, as long as the model's context, and conversations share it. A read appends tokens to each of several
/// sequences at their next positions, all in one llama.cpp call; the token after a sequence's last is chosen, where asked, by
/// its reader's sampler — the likeliest, when it gives none — from the logits the read left, so a read and the samples after it
/// happen together, before another read can replace them. Every call takes the context's lock: llama.cpp serves one caller at a
/// time.
/// </summary>
internal sealed unsafe class LlamaContext : IDisposable
{
    /// <summary>Tokens read per call where the model's spec gives no more room.</summary>
    public const int DefaultBatch = ModelSpec.DefaultBatch;

    private readonly object _gate = new();
    private readonly IntPtr _memory;
    private IntPtr _context;
    private readonly int _vocabulary;
    private readonly LlamaBatch _batch;

    /// <summary>The threads a context's CPU work runs on: one a core, half the logical processors where each core runs two.</summary>
    internal static int CpuThreads => Math.Max(1, Environment.ProcessorCount / 2);

    /// <param name="batch">The tokens read per call, every sequence's together.</param>
    /// <param name="cache">How the cache holds each token. Held in 8 bits, flash attention reads it: llama.cpp reads quantized
    /// values no other way.</param>
    /// <param name="perConversation">Whether each sequence has a slice of the cache of its own — a step reading each token against its
    /// own sequence's cells alone — rather than all of them sharing one, every token read against every cell in use.</param>
    /// <param name="drafts">How many guessed tokens a read of its may check (<see cref="SequenceRead.Checks"/>): it keeps a snapshot of each
    /// sequence's recurrent state for each, so the guesses not kept can be let go, and the hidden state a drafting head reads at every token;
    /// 0 where nothing is guessed.</param>
    /// <param name="expertCacheBytes">What the GPU holds of a model's experts kept in this machine's memory, the most recently read;
    /// 0 for none.</param>
    public LlamaContext(LlamaModel model, int contextTokens, int sequences, int batch = DefaultBatch, ContextCache cache = ContextCache.F16,
                        bool perConversation = false, long expertCacheBytes = 0, int drafts = 0)
    {
        var parameters = LlamaNative.ContextDefaults();
        parameters.Context = (uint)contextTokens;
        parameters.Batch = (uint)batch;
        parameters.MicroBatch = (uint)batch;
        parameters.MaxSequences = (uint)sequences;
        parameters.KvUnified = (byte)(perConversation ? 0 : 1);
        parameters.MoeCacheSize = (nuint)expertCacheBytes;
        parameters.RecurrentSnapshots = (uint)drafts;
        // What runs on the CPU — a cut model's layers there, a mixture's experts kept in this machine's memory, a model on the CPU — runs on
        // as many threads as the machine has cores, as onnxruntime's CPU sessions do; llama.cpp's own default is four.
        parameters.Threads = parameters.BatchThreads = CpuThreads;
        // Sliding-window layers keep their window alone — a large Gemma 4 holds half the memory. A conversation cut back is
        // given its window again from where it was saved (SavePartial), so nothing older than the window is read again.
        parameters.SwaFull = 0;
        parameters.FlashAttention = cache == ContextCache.Q8 ? LlamaNative.FlashAttention.Enabled : LlamaNative.FlashAttention.Auto;
        if (cache == ContextCache.Q8) parameters.KeyType = parameters.ValueType = (int)LlamaNative.GgmlType.Q8_0;
        _context = LlamaNative.ContextInit(model.Handle, parameters);
        if (_context == IntPtr.Zero)
            throw new HostRequestException(HostErrorKind.Runtime, $"llama.cpp could not make a context of {contextTokens} tokens; see the host's log.");
        if (drafts > 0) LlamaNative.KeepDraftingStates(_context, true, masked: false);
        _memory = LlamaNative.ContextMemory(_context);
        _vocabulary = model.VocabSize;
        try { _batch = new LlamaBatch(_context); }
        catch
        {
            LlamaNative.ContextFree(_context);
            throw;
        }
        Tokens = (int)LlamaNative.ContextSize(_context);
        Sequences = sequences;
        Batch = batch;
        PerConversation = perConversation;
        HoldsPartialState = model.HoldsPartialState;
    }

    /// <summary>The tokens the cache holds, all sequences together.</summary>
    public int Tokens { get; }

    public int Sequences { get; }

    /// <summary>The tokens one call reads, every sequence's together.</summary>
    public int Batch { get; }

    /// <summary>
    /// Whether each sequence has a slice of the cache of its own. llama.cpp then reads a step's sequences together only where their
    /// numbers follow one another in the step, each with as many tokens as the others: a step that breaks that is read in several.
    /// </summary>
    public bool PerConversation { get; }

    /// <summary>Whether a sequence is cut back only to where its partial state was saved — see <see cref="LlamaModel.HoldsPartialState"/>.</summary>
    public bool HoldsPartialState { get; }

    /// <summary>Reads each of <paramref name="reads"/> into its sequence, all in one call — <see cref="Batch"/> tokens at most — and
    /// chooses, for each that asks, the token after its last by its sampler, into <paramref name="chosen"/> in the same order;
    /// -1 for one that does not ask. A read ending with guesses to check (<see cref="SequenceRead.Checks"/>) chooses at each in turn, keeping
    /// each guess it would have chosen — how many, into <paramref name="kept"/> — and choosing at the first it would not, or past the last;
    /// the guesses it did not keep are let go. What every read kept is then read into the drafting head's context (<see cref="Drafter"/>).</summary>
    /// <remarks>
    /// Each choice is made over the whole vocabulary — a quarter of a million scores for a Gemma — and on the CPU, so a step's
    /// choices, made one after another, would take longer than the step itself once several replies are written together, the
    /// GPU waiting on them. They are made side by side instead: each reply has its own sampler and its own row of scores, and
    /// what llama.cpp settles the first time scores are read — the order of its outputs — is settled before any is chosen.
    /// </remarks>
    public void Read(SequenceRead[] reads, int[] chosen, int[]? kept = null)
    {
        int count = 0;
        foreach (var read in reads) count += read.Tokens.Length;
        if (reads.Length == 0 || count > Batch) throw new ArgumentOutOfRangeException(nameof(reads), count, $"1 to {Batch} tokens per read.");
        var keeps = kept ?? new int[reads.Length];
        lock (_gate)
        {
            _batch.Clear();
            var last = new int[reads.Length];
            int at = 0, asking = 0;
            for (int r = 0; r < reads.Length; r++)
            {
                var tokens = reads[r].Tokens.Span;
                int scored = tokens.Length - 1 - reads[r].Checks;
                for (int i = 0; i < tokens.Length; i++, at++)
                    _batch.Add(reads[r].Sequence, tokens[i], reads[r].Position + i,
                               reads[r].Sample && i >= scored ? BatchOutput.Scores : BatchOutput.None);
                last[r] = at - 1;
                if (reads[r].Sample) asking++;
            }
            Check(_batch.Read());

            if (asking > 1)
            {
                LlamaNative.Logits(Handle, last[Array.FindIndex(reads, read => read.Sample)]);   // its outputs put in order, once
                Parallel.For(0, reads.Length, r => chosen[r] = Choose(reads[r], last[r], out keeps[r]));
            }
            else
            for (int r = 0; r < reads.Length; r++) chosen[r] = Choose(reads[r], last[r], out keeps[r]);

            for (int r = 0; r < reads.Length; r++)
                if (reads[r].Checks > keeps[r]
                    && !LlamaNative.MemoryRemove(_memory, reads[r].Sequence, reads[r].Position + reads[r].Tokens.Length - reads[r].Checks + keeps[r], -1))
                    throw new HostRequestException(HostErrorKind.Runtime, "llama.cpp would not let go of the guesses a reply did not keep; see the host's log.");
            Drafter?.CatchUp(Handle, reads, keeps);
        }
    }

    /// <summary>The token <paramref name="read"/> chooses after it — at each guess it checks in turn, keeping the guesses it would have chosen
    /// (<paramref name="kept"/>) — or -1 where it asks for none.</summary>
    private int Choose(SequenceRead read, int last, out int kept)
    {
        kept = 0;
        if (!read.Sample) return -1;
        if (read.Checks == 0) return Sample(read.Sampler, last);
        int first = last - read.Checks;
        kept = Checked(read.Tokens.Span[^read.Checks..], i => Sample(read.Sampler, first + i), out int chosen);
        return chosen;
    }

    /// <summary>Checks <paramref name="guesses"/> in order, choosing at each as <paramref name="chooseAt"/> chooses there: each guess the choice
    /// matches is kept; at the first it does not, or past the last, the choice is the token chosen. How many were kept. Every token handed on is
    /// chosen once, by the reply's own sampler, from the scores reading the tokens before it gives — the same as without guesses but for the
    /// rounding of reading several tokens at once, which can tip a near tie the other way, as llama.cpp's own drafting does.</summary>
    internal static int Checked(ReadOnlySpan<int> guesses, Func<int, int> chooseAt, out int chosen)
    {
        for (int i = 0; ; i++)
        {
            int token = chooseAt(i);
            if (i == guesses.Length || token != guesses[i])
            {
                chosen = token;
                return i;
            }
        }
    }

    /// <summary>Lets go of a sequence's cells from <paramref name="from"/> on: the last <paramref name="unread"/> tokens its last round kept,
    /// read past where its reply stopped — which llama.cpp takes back for as many as its recurrent snapshots hold.</summary>
    public void Unread(int sequence, int from, int unread)
    {
        lock (_gate)
        {
            if (!LlamaNative.MemoryRemove(_memory, sequence, from, -1))
                throw new HostRequestException(HostErrorKind.Runtime, "llama.cpp would not let go of what a reply read past where it stopped; see the host's log.");
            Drafter?.Rewind(sequence, unread);
        }
    }

    /// <summary>The scores the last read left at its <paramref name="index"/>-th output, copied: one read's beside another's.</summary>
    internal float[] ScoresAt(int index)
    {
        lock (_gate) return new ReadOnlySpan<float>(LlamaNative.Logits(Handle, index), _vocabulary).ToArray();
    }

    /// <summary>The drafting head guessing for its replies — mirroring its sequences — where its model has one and it is the model's own
    /// lane; null where its replies are written a token a step.</summary>
    public MtpDrafter? Drafter { get; set; }

    /// <summary>Runs <paramref name="read"/> — a read llama.cpp's own helpers make, such as an image's — under the
    /// context's lock, then samples the next token when asked. Where it read into <paramref name="sequence"/>, the drafting head reads the
    /// token after it with the state the read left.</summary>
    public int? Read(Func<IntPtr, int> read, bool sample, LlamaSampler? sampler = null, int? sequence = null)
    {
        lock (_gate)
        {
            Check(read(Handle));
            if (sequence is { } into) Drafter?.AfterMedium(Handle, into);
            return sample ? Sample(sampler) : null;
        }
    }

    /// <summary>Drops a sequence's tokens at positions from <paramref name="from"/> up to <paramref name="to"/> — all of
    /// them by default.</summary>
    public void Forget(int sequence, int from = -1, int to = -1)
    {
        lock (_gate)
            if (_context != IntPtr.Zero)
            {
                LlamaNative.MemoryRemove(_memory, sequence, from, to);
                Drafter?.Forget(sequence, from, to);
            }
    }

    /// <summary>What sequence <paramref name="sequence"/> holds as of now beyond its cells — a recurrent layer's state, a sliding
    /// window's cells — which a conversation cut back to here is given again (<see cref="CutBack"/>).</summary>
    public byte[] SavePartial(int sequence)
    {
        lock (_gate)
        {
            nuint size = LlamaNative.StateSize(Handle, sequence, LlamaNative.StatePartialOnly);
            var state = new byte[(int)size];
            fixed (byte* bytes = state)
                if (LlamaNative.StateGet(Handle, bytes, size, sequence, LlamaNative.StatePartialOnly) != size)
                    throw new HostRequestException(HostErrorKind.Runtime, "llama.cpp did not give a sequence's state; see the host's log.");
            return state;
        }
    }

    /// <summary>Cuts sequence <paramref name="sequence"/> back to what it held before position <paramref name="from"/>: given
    /// <paramref name="partial"/> again first — what <see cref="SavePartial"/> saved at that position — where it holds partial state.
    /// False where llama.cpp would not, and the sequence is no longer what it was nor what was asked: it is to be forgotten.</summary>
    public bool CutBack(int sequence, int from, byte[]? partial)
    {
        lock (_gate)
        {
            if (partial is not null)
                fixed (byte* bytes = partial)
                    if (LlamaNative.StateSet(Handle, bytes, (nuint)partial.Length, sequence, LlamaNative.StatePartialOnly) != (nuint)partial.Length)
                        return false;
            if (!LlamaNative.MemoryRemove(_memory, sequence, from, -1)) return false;
            Drafter?.CutBack(sequence, from);
            return true;
        }
    }

    /// <summary>Has sequence <paramref name="to"/> hold the first <paramref name="tokens"/> of what <paramref name="from"/> has read, as
    /// it holds them: the same cells, which the two then share.</summary>
    public void Share(int from, int to, int tokens)
    {
        lock (_gate)
            {
                LlamaNative.MemoryShare(_memory, from, to, 0, tokens);
                Drafter?.Share(from, to, tokens);
            }
    }

    /// <summary>Moves what sequence <paramref name="from"/> holds to <paramref name="to"/>, which holds nothing — where each sequence has
    /// a slice of its own, its slice is copied as the next read begins, before anything is read into either.</summary>
    public void Move(int from, int to)
    {
        lock (_gate)
        {
            LlamaNative.MemoryShare(_memory, from, to, -1, -1);
            LlamaNative.MemoryRemove(_memory, from, -1, -1);
            Drafter?.Move(from, to);
        }
    }

    /// <summary>The next token, from the scores the last read left for its <paramref name="index"/>-th output — -1 the last:
    /// by the reader's sampler, or the likeliest.</summary>
    private int Sample(LlamaSampler? sampler, int index = -1)
        => sampler?.Sample(Handle, index, _vocabulary)
           ?? LlamaScores.Likeliest(new ReadOnlySpan<float>(LlamaNative.Logits(Handle, index), _vocabulary));

    private IntPtr Handle => _context != IntPtr.Zero ? _context : throw new ObjectDisposedException(nameof(LlamaContext));

    internal static void Check(int result)
    {
        switch (result)
        {
            case 0:
                return;
            case 1:
                throw new HostRequestException(HostErrorKind.Refused, "The model's context has no room left for what was read.");
            case 2:
                throw new HostRequestException(HostErrorKind.Cancelled, "The read was stopped.");
            default:
                throw new HostRequestException(HostErrorKind.Runtime, $"llama.cpp failed to read ({result}); see the host's log.");
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_context == IntPtr.Zero) return;
            Drafter?.Dispose();
            Drafter = null;
            _batch.Dispose();
            LlamaNative.ContextFree(_context);

            _context = IntPtr.Zero;
        }
    }
}

/// <summary>Tokens to read into a sequence from a position — one sequence's share of a <see cref="LlamaContext.Read(SequenceRead[], int[], int[])"/>
/// — and whether the token after its last is chosen, by what sampler: null for the likeliest. The last <paramref name="Checks"/> of the
/// tokens are guesses (<see cref="MtpDrafter"/>): each is kept only where the sampler, choosing at the token before it, chooses it.</summary>
internal readonly record struct SequenceRead(int Sequence, int Position, ReadOnlyMemory<int> Tokens, bool Sample, LlamaSampler? Sampler, int Checks = 0);
