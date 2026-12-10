using Nexaflow.AiHost.Contracts;

namespace Nexaflow.AiHost.Llama;

/// <summary>
/// The tokens one call to llama.cpp reads into its context — <c>llama_batch_ext</c>, made for that context and holding as many
/// tokens as the context reads at once. Each token is added with its sequence, its position and what the read keeps of it;
/// a fill begins by emptying the batch (<see cref="Clear"/>) and ends with the whole batch read (<see cref="Read"/>). Its context's
/// lock guards it, and it is disposed before that context is freed.
/// </summary>
internal sealed unsafe class LlamaBatch : IDisposable
{
    private readonly IntPtr _context;
    private IntPtr _batch;

    /// <exception cref="HostRequestException">llama.cpp would not make the batch.</exception>
    public LlamaBatch(IntPtr context)
    {
        _context = context;
        _batch = LlamaNative.BatchInit(context);
        if (_batch == IntPtr.Zero)
            throw new HostRequestException(HostErrorKind.Runtime, "llama.cpp could not make a batch for its context; see the host's log.");
    }

    /// <summary>Empties the batch for the next fill.</summary>
    public void Clear() => LlamaNative.BatchClear(Handle);

    /// <summary>Adds <paramref name="token"/> to <paramref name="sequence"/> at <paramref name="position"/>, keeping
    /// <paramref name="output"/> of it once read; its index in the batch, by which that output is found.</summary>
    /// <exception cref="HostRequestException">llama.cpp would not take the token: the batch is full, or the token or the sequence
    /// is not one the context has.</exception>
    public int Add(int sequence, int token, int position, BatchOutput output = BatchOutput.None)
    {
        int index = LlamaNative.BatchAdd(Handle, sequence, token);
        if (index < 0)
            throw new HostRequestException(HostErrorKind.Runtime, index switch
            {
                -1 => "llama.cpp's batch is full.",
                -2 => $"llama.cpp has no token {token}.",
                _ => $"llama.cpp's context has no sequence {sequence}.",
            });
        LlamaNative.BatchSetPosition(Handle, index, &position);
        switch (output)
        {
            case BatchOutput.Scores:
                LlamaNative.BatchSetOutputScores(Handle, index, true);
                break;
            case BatchOutput.HiddenState:
                LlamaNative.BatchSetOutputHiddenState(Handle, index, true);
                break;
        }
        return index;
    }

    /// <summary>Reads the batch into its context: llama.cpp's answer — 0 read, 1 no room left, 2 stopped, any other failed
    /// (<see cref="LlamaContext.Check"/>).</summary>
    public int Read() => LlamaNative.Process(_context, LlamaNative.ProcessType.Decode, Handle);

    private IntPtr Handle => _batch != IntPtr.Zero ? _batch : throw new ObjectDisposedException(nameof(LlamaBatch));

    public void Dispose()
    {
        if (_batch == IntPtr.Zero) return;
        LlamaNative.BatchFree(_batch);
        _batch = IntPtr.Zero;
    }

    /// <summary>As <see cref="Add"/>, the token read with <paramref name="state"/> — <paramref name="width"/> floats, copied — the main model's
    /// hidden state before it, as a drafting head reads each token.</summary>
    public int AddWithState(int sequence, int token, int position, float* state, int width, BatchOutput output = BatchOutput.None)
    {
        int index = Add(sequence, token, position, output);
        LlamaNative.BatchSetState(Handle, index, new LlamaNative.Embedding { Data = state, Rows = 1, Width = (nuint)width });
        return index;
    }
}

/// <summary>What a read keeps of a token it reads into a <see cref="LlamaBatch"/>.</summary>
internal enum BatchOutput
{
    /// <summary>Nothing: the token is read for what follows it.</summary>
    None,

    /// <summary>Its scores over the vocabulary, the next token chosen from them.</summary>
    Scores,

    /// <summary>Its last hidden state, in a context that keeps them.</summary>
    HiddenState,
}
