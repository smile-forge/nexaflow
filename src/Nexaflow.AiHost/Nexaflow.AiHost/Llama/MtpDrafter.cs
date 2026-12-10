using Nexaflow.AiHost.Contracts;

namespace Nexaflow.AiHost.Llama;

/// <summary>
/// A model's drafting head (MTP) beside one of its contexts: it guesses the next few tokens of each reply that context writes, and the
/// model checks them in its next read (<see cref="SequenceRead.Checks"/>), keeping every guess its own sampler chooses — so every token is
/// still the reply's own choice, only several come of one read. A guess not kept is let go whole, recurrent state and all. The head reads each token with the main model's hidden state at the token
/// before it; its own context mirrors the main one's sequences: every read of the main context is read into it after
/// (<see cref="CatchUp"/>), and what is forgotten, shared, moved or cut back there is here too. A medium read through the projector is
/// not read into it: the head guesses around the medium's positions from the text on either side, with the main model's state at its
/// end (<see cref="AfterMedium"/>).
/// </summary>
internal sealed unsafe class MtpDrafter : IDisposable
{
    /// <summary>How many tokens it guesses for each reply a round. Measured on Qwen 4 35B-A3B wholly on an RTX PRO 6000, its Q4_0 head
    /// guessing 1, 2, 3 and 4 tokens a round writes 230, 251, 253 and 230 tokens/s against 181 without it — three kept 53% of the time.</summary>
    public const int Drafts = 3;

    private IntPtr _context;
    private readonly IntPtr _memory;
    private readonly LlamaBatch _batch;
    private readonly int _width, _vocabulary;

    /// <summary>Each sequence's state for the token it reads next: the main model's hidden state at the last token it read.</summary>
    private readonly float[][] _states;

    /// <summary>Each sequence's main-model states at the tokens its last round read — the token it chose and the guesses kept — and how
    /// many: what a reply that stops part-way through its kept guesses goes back to (<see cref="Rewind"/>).</summary>
    private readonly float[][] _round;
    private readonly int[] _roundRows;

    /// <param name="head">The drafting head, its multi-token prediction layers loaded (<see cref="LlamaFiles.DrafterOf"/>), on the main
    /// model's device.</param>
    /// <param name="main">The context whose replies it guesses for: its own is as long, holds as many sequences and reads as much a step.</param>
    /// <exception cref="HostRequestException">llama.cpp would not make its context.</exception>
    public MtpDrafter(LlamaModel head, LlamaModel model, LlamaContext main)
    {
        var parameters = LlamaNative.ContextDefaults();
        parameters.Context = (uint)main.Tokens;
        parameters.Batch = parameters.MicroBatch = (uint)main.Batch;
        parameters.MaxSequences = (uint)main.Sequences;
        parameters.KvUnified = (byte)(main.PerConversation ? 0 : 1);
        parameters.ContextType = LlamaNative.DraftingContext;
        parameters.Threads = parameters.BatchThreads = LlamaContext.CpuThreads;
        parameters.FlashAttention = LlamaNative.FlashAttention.Auto;
        _context = LlamaNative.ContextInit(head.Handle, parameters);
        if (_context == IntPtr.Zero)
            throw new HostRequestException(HostErrorKind.Runtime, "llama.cpp could not make the drafting head's context; see the host's log.");
        try
        {
            LlamaNative.KeepDraftingStates(_context, true, masked: true);
            _memory = LlamaNative.ContextMemory(_context);
            _batch = new LlamaBatch(_context);
        }
        catch
        {
            LlamaNative.ContextFree(_context);
            throw;
        }
        _width = LlamaNative.ModelOutputWidth(model.Handle);
        _vocabulary = head.VocabSize;
        _states = [.. Enumerable.Range(0, main.Sequences).Select(_ => new float[_width])];
        _round = [.. Enumerable.Range(0, main.Sequences).Select(_ => new float[(Drafts + 1) * _width])];
        _roundRows = new int[main.Sequences];
    }

    /// <summary>
    /// Reads into the head's context what the main context's last read — <paramref name="reads"/>, in its batch's order — kept: each
    /// read's tokens, a round's checked guesses only as far as <paramref name="kept"/> says, each with the main model's state at the token
    /// before it. Its sequences' cells from where each read began are first let go: the guesses the head wrote there.
    /// </summary>
    /// <param name="main">The main context, its states from that read still there.</param>
    public void CatchUp(IntPtr main, SequenceRead[] reads, int[] kept)
    {
        _batch.Clear();
        int at = 0, added = 0;
        for (int r = 0; r < reads.Length; at += reads[r].Tokens.Length, r++)
        {
            var read = reads[r];
            var tokens = read.Tokens.Span;
            int count = tokens.Length - read.Checks + (read.Checks > 0 ? kept[r] : 0);
            LlamaNative.MemoryRemove(_memory, read.Sequence, read.Position, -1);
            fixed (float* pending = _states[read.Sequence])
                for (int i = 0; i < count; i++)
                    _batch.AddWithState(read.Sequence, tokens[i], read.Position + i, i == 0 ? pending : State(main, at + i - 1), _width);
            added += count;
            Copy(State(main, at + count - 1), _states[read.Sequence]);
            _roundRows[read.Sequence] = read.Checks > 0 ? count : 0;
            if (read.Checks > 0)
                for (int i = 0; i < count; i++)
                    new ReadOnlySpan<float>(State(main, at + i), _width).CopyTo(_round[read.Sequence].AsSpan(i * _width, _width));
        }
        if (added > 0) LlamaContext.Check(_batch.Read());
    }

    /// <summary>A medium was read into <paramref name="sequence"/> of the main context: the token after it reads with the main model's
    /// state at the medium's end.</summary>
    public void AfterMedium(IntPtr main, int sequence)
    {
        if (LlamaNative.DraftingState(main, -1) is var state && state is not null) Copy(state, _states[sequence]);
        _roundRows[sequence] = 0;
    }

    /// <summary>
    /// The next <see cref="Drafts"/> tokens of each of <paramref name="replies"/> — the token each chose, not yet read, at the position it
    /// is read at — the head's likeliest, each read with the head's own state at the guess before it; in the same order.
    /// </summary>
    public int[][] Draft(IReadOnlyList<(int Sequence, int Token, int Position)> replies)
    {
        var drafts = new int[replies.Count][];
        var outputs = new int[replies.Count];
        _batch.Clear();
        for (int j = 0; j < replies.Count; j++)
        {
            drafts[j] = new int[Drafts];
            fixed (float* state = _states[replies[j].Sequence])
                outputs[j] = _batch.AddWithState(replies[j].Sequence, replies[j].Token, replies[j].Position, state, _width, BatchOutput.Scores);
        }
        for (int step = 0; step < Drafts; step++)
        {
            LlamaContext.Check(_batch.Read());
            // The head's state at each guess, read before the batch it goes into is made: llama.cpp keeps it until the next read.
            var states = new IntPtr[replies.Count];
            for (int j = 0; j < replies.Count; j++)
            {
                drafts[j][step] = LlamaScores.Likeliest(new ReadOnlySpan<float>(LlamaNative.Logits(_context, outputs[j]), _vocabulary));
                states[j] = (IntPtr)State(_context, outputs[j]);
            }
            if (step + 1 == Drafts) break;
            _batch.Clear();
            for (int j = 0; j < replies.Count; j++)
                outputs[j] = _batch.AddWithState(replies[j].Sequence, drafts[j][step], replies[j].Position + step + 1, (float*)states[j], _width, BatchOutput.Scores);
        }
        return drafts;
    }

    /// <summary>A reply stopped <paramref name="unread"/> tokens short of what its last round kept: those are let go, and the token it
    /// stopped on reads next with the main model's state at the last token still read.</summary>
    public void Rewind(int sequence, int unread)
    {
        int rows = _roundRows[sequence] - unread;
        if (rows > 0) _round[sequence].AsSpan((rows - 1) * _width, _width).CopyTo(_states[sequence]);
        _roundRows[sequence] = Math.Max(0, rows);
    }

    /// <summary>As <see cref="LlamaContext.Forget"/>: all of a sequence, its state with it, when <paramref name="from"/> is -1.</summary>
    public void Forget(int sequence, int from, int to)
    {
        LlamaNative.MemoryRemove(_memory, sequence, from, to);
        if (from < 0) Array.Clear(_states[sequence]);
    }

    /// <summary>As <see cref="LlamaContext.Share"/>: <paramref name="to"/> reads on from where <paramref name="from"/> is now.</summary>
    public void Share(int from, int to, int tokens)
    {
        LlamaNative.MemoryShare(_memory, from, to, 0, tokens);
        _states[from].CopyTo(_states[to], 0);
    }

    /// <summary>As <see cref="LlamaContext.Move"/>.</summary>
    public void Move(int from, int to)
    {
        LlamaNative.MemoryShare(_memory, from, to, -1, -1);
        LlamaNative.MemoryRemove(_memory, from, -1, -1);
        _states[from].CopyTo(_states[to], 0);
        Array.Clear(_states[from]);
    }

    /// <summary>As <see cref="LlamaContext.CutBack"/>: the state at the cut is not known, so the token read next there reads with none.</summary>
    public void CutBack(int sequence, int from)
    {
        LlamaNative.MemoryRemove(_memory, sequence, from, -1);
        Array.Clear(_states[sequence]);
        _roundRows[sequence] = 0;
    }

    private float* State(IntPtr context, int index)
        => LlamaNative.DraftingState(context, index) is var state && state is not null ? state
           : throw new HostRequestException(HostErrorKind.Runtime, "llama.cpp kept no hidden state for the drafting head; see the host's log.");

    private void Copy(float* from, float[] to) => new ReadOnlySpan<float>(from, _width).CopyTo(to);

    public void Dispose()
    {
        if (_context == IntPtr.Zero) return;
        _batch.Dispose();
        LlamaNative.ContextFree(_context);
        _context = IntPtr.Zero;
    }
}
